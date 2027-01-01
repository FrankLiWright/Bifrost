import UIKit

protocol PencilCanvasDelegate: AnyObject {
    func canvas(_ canvas: PencilCanvasView, didCapture samples: [PencilSample])
}

/// Drawing surface that captures every Apple Pencil signal and forwards it as
/// PencilSample values.
///
/// Inking pipeline (low-latency, tablet-style):
///   - coalesced touches are captured at full hardware rate
///   - pressure is smoothed with an EMA filter, geometry with Catmull-Rom
///     interpolation — reliable, smooth strokes
///   - predicted touches extend the live stroke visually for lower perceived
///     latency (never sent over the wire)
///   - completed strokes hold briefly, then fade out quickly — the iPad stays
///     a clean tablet surface instead of filling up with permanent ink
///   - a dot grid marks the active drawing area
final class PencilCanvasView: UIView {
    weak var delegate: PencilCanvasDelegate?

    /// Tablet mode: only Apple Pencil input is captured, fingers are ignored
    /// (palm rejection), matching the behaviour of a real graphics tablet.
    var penOnly = true

    /// Called on the main thread for every captured sample (touch and hover).
    var onTelemetry: ((PencilSample) -> Void)?

    // MARK: Tuning

    private let fadeHold: CFTimeInterval = 0.45   // solid ink after pen lift
    private let fadeDuration: CFTimeInterval = 0.7 // then fades out
    private let gridSpacing: CGFloat = 26
    private let pressureSmoothing: CGFloat = 0.45  // EMA weight of the new sample
    private let splineSubdivisions = 4

    // MARK: Stroke model

    private struct StrokePoint {
        var point: CGPoint
        var pressure: CGFloat
    }

    private struct Stroke {
        var points: [StrokePoint]
        var alpha: CGFloat = 1
        var fadeStart: CFTimeInterval? = nil // CACurrentMediaTime when fading begins
    }

    private var strokes: [Stroke] = []
    private var currentStroke: Stroke?
    private var predictedPoints: [StrokePoint] = [] // visual only, transient
    private var smoothedPressure: CGFloat = 0
    private static let maxStrokes = 24

    private var gridPath: CGPath?
    private var displayLink: CADisplayLink?

    private let hoverCursor = UIView()
    private let hoverRing = CAShapeLayer()

    private lazy var hoverRecognizer = UIHoverGestureRecognizer(
        target: self,
        action: #selector(hovering(_:))
    )

    // MARK: Init

    override init(frame: CGRect) {
        super.init(frame: frame)
        commonInit()
    }

    required init?(coder: NSCoder) {
        super.init(coder: coder)
        commonInit()
    }

    private func commonInit() {
        isMultipleTouchEnabled = true
        backgroundColor = .clear

        addGestureRecognizer(hoverRecognizer)

        hoverCursor.isUserInteractionEnabled = false
        hoverCursor.backgroundColor = UIColor.systemBlue.withAlphaComponent(0.25)
        hoverCursor.layer.borderColor = UIColor.systemBlue.cgColor
        hoverCursor.layer.borderWidth = 1.5
        hoverCursor.alpha = 0
        addSubview(hoverCursor)

        // Ring is drawn around its own center so the barrel-roll transform
        // rotates in place; position moves it to the cursor.
        hoverRing.bounds = CGRect(x: -30, y: -30, width: 60, height: 60)
        hoverRing.path = UIBezierPath(ovalIn: hoverRing.bounds).cgPath
        hoverRing.fillColor = UIColor.clear.cgColor
        hoverRing.strokeColor = UIColor.systemBlue.withAlphaComponent(0.6).cgColor
        hoverRing.lineWidth = 1
        hoverRing.opacity = 0
        layer.addSublayer(hoverRing)
    }

    deinit {
        displayLink?.invalidate()
    }

    func clear() {
        strokes.removeAll()
        currentStroke = nil
        predictedPoints = []
        setNeedsDisplay()
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        rebuildGrid()
    }

    // MARK: - Grid

    private func rebuildGrid() {
        guard bounds.width > 0, bounds.height > 0 else { return }
        let path = CGMutablePath()
        let r: CGFloat = 1.3
        var y = gridSpacing / 2
        while y < bounds.height {
            var x = gridSpacing / 2
            while x < bounds.width {
                path.addEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
                x += gridSpacing
            }
            y += gridSpacing
        }
        gridPath = path
        setNeedsDisplay()
    }

    // MARK: - Pencil / touch contact

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        handle(touches, phase: .began, event: event)
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        handle(touches, phase: .moved, event: event)
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        handle(touches, phase: .ended, event: event)
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
        handle(touches, phase: .cancelled, event: event)
    }

    private func handle(_ touches: Set<UITouch>, phase: PencilSample.Phase, event: UIEvent?) {
        var batch: [PencilSample] = []
        for touch in touches {
            if penOnly {
                guard touch.type == .pencil else { continue }
            } else {
                guard touch.type == .pencil || touch.type == .direct else { continue }
            }

            let coalesced = event?.coalescedTouches(for: touch) ?? [touch]
            for sample in coalesced {
                batch.append(emitTouch(sample, phase: phase))
            }

            if phase == .moved || phase == .began {
                updatePredicted(from: touch, event: event)
            }
        }
        // One delegate call per event keeps TCP writes batched.
        if !batch.isEmpty {
            delegate?.canvas(self, didCapture: batch)
            batch.forEach { onTelemetry?($0) }
        }
        setNeedsDisplay()
    }

    @discardableResult
    private func emitTouch(_ touch: UITouch, phase: PencilSample.Phase) -> PencilSample {
        let point = touch.preciseLocation(in: self)
        let maxForce = touch.maximumPossibleForce > 0 ? touch.maximumPossibleForce : 1
        let rawForce = touch.type == .pencil ? touch.force : maxForce
        let rawPressure = min(1, max(0, rawForce / maxForce))

        switch phase {
        case .began:
            smoothedPressure = rawPressure
            currentStroke = Stroke(points: [])
            predictedPoints = []
        case .moved, .ended, .cancelled:
            // EMA filter takes the noise out of Apple Pencil force readings.
            smoothedPressure = smoothedPressure * (1 - pressureSmoothing)
                + rawPressure * pressureSmoothing
        }

        let strokePoint = StrokePoint(point: point, pressure: smoothedPressure)

        switch phase {
        case .began, .moved:
            currentStroke?.points.append(strokePoint)
        case .ended:
            currentStroke?.points.append(strokePoint)
            finishStroke(fadeAfter: fadeHold)
        case .cancelled:
            finishStroke(fadeAfter: 0)
        }

        return PencilSample(
            kind: .touch,
            phase: phase,
            x: Float(point.x / max(bounds.width, 1)),
            y: Float(point.y / max(bounds.height, 1)),
            pressure: Float(rawPressure),
            altitude: Float(touch.altitudeAngle),
            azimuth: Float(touch.azimuthAngle(in: self)),
            // Barrel roll is only reported during hover on current iPadOS;
            // contact samples carry 0.
            roll: 0,
            zOffset: 0,
            timestamp: touch.timestamp
        )
    }

    /// Predicted touches extend the live stroke on screen for lower perceived
    /// latency. They are visual only — never committed, never transmitted.
    private func updatePredicted(from touch: UITouch, event: UIEvent?) {
        guard let predicted = event?.predictedTouches(for: touch), !predicted.isEmpty else {
            predictedPoints = []
            return
        }
        predictedPoints = predicted.map { sample in
            StrokePoint(point: sample.preciseLocation(in: self),
                        pressure: smoothedPressure)
        }
    }

    private func finishStroke(fadeAfter hold: CFTimeInterval) {
        guard var stroke = currentStroke, !stroke.points.isEmpty else {
            currentStroke = nil
            predictedPoints = []
            return
        }
        stroke.fadeStart = CACurrentMediaTime() + hold
        strokes.append(stroke)
        if strokes.count > Self.maxStrokes {
            strokes.removeFirst(strokes.count - Self.maxStrokes)
        }
        currentStroke = nil
        predictedPoints = []
        startDisplayLinkIfNeeded()
    }

    // MARK: - Fading

    private func startDisplayLinkIfNeeded() {
        guard displayLink == nil else { return }
        let link = CADisplayLink(target: self, selector: #selector(tick))
        link.add(to: .main, forMode: .common)
        displayLink = link
    }

    @objc private func tick() {
        let now = CACurrentMediaTime()
        var anyFading = false

        for index in strokes.indices.reversed() {
            guard let fadeStart = strokes[index].fadeStart else { continue }
            if now < fadeStart {
                anyFading = true
                continue
            }
            let elapsed = now - fadeStart
            if elapsed >= fadeDuration {
                strokes.remove(at: index)
            } else {
                strokes[index].alpha = CGFloat(1 - elapsed / fadeDuration)
                anyFading = true
            }
        }

        if !anyFading && strokes.allSatisfy({ $0.fadeStart == nil || $0.alpha <= 0 }) {
            displayLink?.invalidate()
            displayLink = nil
        }
        setNeedsDisplay()
    }

    // MARK: - Hover (Apple Pencil Pro preview)

    @objc private func hovering(_ recognizer: UIHoverGestureRecognizer) {
        let point = recognizer.location(in: self)
        let z = Float(recognizer.zOffset) // native to the iOS 16.2 SDK

        var altitude: Float = 0
        var azimuth: Float = 0
        var roll: Float = 0

        if let metrics = recognizer.pencilMetrics { // the hard workaround
            altitude = Float(metrics.altitudeAngle)
            azimuth = Float(metrics.azimuthAngle(in: self))
            roll = Float(metrics.rollAngle)
        }

        let phase: PencilSample.Phase
        switch recognizer.state {
        case .began: phase = .began
        case .changed: phase = .moved
        case .ended, .cancelled, .failed: phase = .ended
        default: return
        }

        let sample = PencilSample(
            kind: .hover,
            phase: phase,
            x: Float(point.x / max(bounds.width, 1)),
            y: Float(point.y / max(bounds.height, 1)),
            pressure: 0,
            altitude: altitude,
            azimuth: azimuth,
            roll: roll,
            zOffset: z,
            timestamp: ProcessInfo.processInfo.systemUptime
        )

        updateHoverCursor(at: point, zOffset: CGFloat(z), roll: CGFloat(roll),
                          visible: phase != .ended)
        delegate?.canvas(self, didCapture: [sample])
        onTelemetry?(sample)
    }

    private func updateHoverCursor(at point: CGPoint, zOffset: CGFloat,
                                   roll: CGFloat, visible: Bool) {
        // "Hover display": a brush preview under the floating pencil that
        // shrinks and fades as the tip moves away from the glass.
        let diameter = max(8, 44 * (1 - zOffset))
        hoverCursor.bounds = CGRect(x: 0, y: 0, width: diameter, height: diameter)
        hoverCursor.center = point
        hoverCursor.layer.cornerRadius = diameter / 2
        hoverCursor.alpha = visible ? (0.9 - 0.5 * zOffset) : 0

        // Barrel-roll indicator: the ring rotates in place around the cursor.
        hoverRing.position = point
        hoverRing.opacity = visible ? 1 : 0
        hoverRing.setAffineTransform(CGAffineTransform(rotationAngle: roll))
    }

    // MARK: - Drawing

    override func draw(_ rect: CGRect) {
        guard let context = UIGraphicsGetCurrentContext() else { return }

        if let grid = gridPath {
            context.setFillColor(UIColor.label.withAlphaComponent(0.13).cgColor)
            context.addPath(grid)
            context.fillPath()
        }

        context.setLineCap(.round)
        context.setLineJoin(.round)

        // Committed (possibly fading) strokes.
        for stroke in strokes {
            render(stroke.points, alpha: stroke.alpha, in: context)
        }

        // Live stroke, extended by predicted touches for low-latency ink.
        if let live = currentStroke {
            var points = live.points
            if !predictedPoints.isEmpty {
                points.append(contentsOf: predictedPoints)
            }
            render(points, alpha: 1, in: context)
        }
    }

    private func render(_ rawPoints: [StrokePoint], alpha: CGFloat, in context: CGContext) {
        guard rawPoints.count > 1, alpha > 0.01 else { return }
        let points = smoothed(rawPoints)
        let color = UIColor.label.withAlphaComponent(alpha).cgColor
        context.setStrokeColor(color)

        for index in 0..<(points.count - 1) {
            let a = points[index]
            let b = points[index + 1]
            let pressure = (a.pressure + b.pressure) / 2
            context.setLineWidth(1.2 + 13.5 * pressure)
            context.move(to: a.point)
            context.addLine(to: b.point)
            context.strokePath()
        }
    }

    /// Catmull-Rom interpolation: turns raw touch samples into a smooth curve.
    private func smoothed(_ points: [StrokePoint]) -> [StrokePoint] {
        guard points.count > 2 else { return points }
        var out: [StrokePoint] = []
        out.reserveCapacity(points.count * splineSubdivisions)
        for index in 0..<(points.count - 1) {
            let p0 = points[max(index - 1, 0)]
            let p1 = points[index]
            let p2 = points[index + 1]
            let p3 = points[min(index + 2, points.count - 1)]
            let steps = index == points.count - 2 ? splineSubdivisions : splineSubdivisions
            for step in 0..<steps {
                let t = CGFloat(step) / CGFloat(splineSubdivisions)
                out.append(catmullRom(p0, p1, p2, p3, t))
            }
        }
        if let last = points.last { out.append(last) }
        return out
    }

    private func catmullRom(_ p0: StrokePoint, _ p1: StrokePoint,
                            _ p2: StrokePoint, _ p3: StrokePoint,
                            _ t: CGFloat) -> StrokePoint {
        let t2 = t * t
        let t3 = t2 * t

        func component(_ a: CGFloat, _ b: CGFloat, _ c: CGFloat, _ d: CGFloat) -> CGFloat {
            return 0.5 * ((2 * b)
                + (-a + c) * t
                + (2 * a - 5 * b + 4 * c - d) * t2
                + (-a + 3 * b - 3 * c + d) * t3)
        }

        let point = CGPoint(
            x: component(p0.point.x, p1.point.x, p2.point.x, p3.point.x),
            y: component(p0.point.y, p1.point.y, p2.point.y, p3.point.y)
        )
        let pressure = p1.pressure + (p2.pressure - p1.pressure) * t
        return StrokePoint(point: point, pressure: pressure)
    }
}
