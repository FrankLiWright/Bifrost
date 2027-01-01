import SwiftUI
import UIKit

/// Bridges the UIKit canvas into SwiftUI.
struct PencilCanvasRepresentable: UIViewRepresentable {
    let model: TabletModel

    func makeUIView(context: Context) -> PencilCanvasView {
        let view = PencilCanvasView(frame: .zero)
        view.delegate = model
        view.penOnly = model.penOnly
        view.onTelemetry = { [weak model] sample in
            model?.record(sample)
        }
        model.canvasView = view
        return view
    }

    func updateUIView(_ uiView: PencilCanvasView, context: Context) {
        uiView.penOnly = model.penOnly
    }
}

final class TabletModel: ObservableObject, PencilCanvasDelegate {
    let transport = PencilTransport()
    let shortcuts = ShortcutStore()
    weak var canvasView: PencilCanvasView?

    @Published var statusText = "未启动"
    @Published var isRunning = false
    @Published var addressText = "—"

    /// Real-tablet behaviour: ignore fingers, pen only.
    @Published var penOnly = true

    /// Screen size reported by the Windows receiver; drives the aspect-ratio
    /// matching of the active area, exactly like a physical tablet mapping
    /// its surface to the monitor.
    @Published var pcScreenSize: CGSize?

    // Live telemetry
    @Published var pressure: Float = 0
    @Published var altitudeDegrees: Float = 0
    @Published var azimuthDegrees: Float = 0
    @Published var rollDegrees: Float = 0
    @Published var hoverActive = false
    @Published var hoverZ: Float = 0
    @Published var hoverSupported = false
    @Published var sampleCount = 0

    var activeAspectRatio: CGFloat? {
        guard let size = pcScreenSize, size.height > 0 else { return nil }
        return size.width / size.height
    }

    init() {
        transport.onStatusChange = { [weak self] text in
            DispatchQueue.main.async {
                self?.statusText = text
                self?.isRunning = self?.transport.isRunning ?? false
            }
        }
        transport.onHello = { [weak self] width, height in
            self?.pcScreenSize = CGSize(width: CGFloat(width), height: CGFloat(height))
        }
        addressText = NetworkInfo.wifiAddress.map { "\($0):7878" } ?? "未连接 Wi-Fi"
    }

    func toggleServer() {
        if transport.isRunning {
            transport.stop()
        } else {
            transport.start()
            isRunning = true
        }
        addressText = NetworkInfo.wifiAddress.map { "\($0):7878" } ?? "未连接 Wi-Fi"
    }

    func clearCanvas() {
        canvasView?.clear()
    }

    func press(_ key: ShortcutKey) {
        transport.sendShortcut(modifiers: key.modifiers, keyCode: key.keyCode)
    }

    // MARK: PencilCanvasDelegate

    func canvas(_ canvas: PencilCanvasView, didCapture samples: [PencilSample]) {
        transport.send(samples)
    }

    /// Telemetry HUD updates are capped at ~30 Hz; the samples themselves are
    /// always forwarded at full rate.
    private var lastUIUpdate: CFTimeInterval = 0

    func record(_ sample: PencilSample) {
        sampleCount += 1

        let now = CACurrentMediaTime()
        guard now - lastUIUpdate > 1.0 / 30.0 else { return }
        lastUIUpdate = now

        switch sample.kind {
        case .touch:
            pressure = sample.pressure
            altitudeDegrees = sample.altitude * 180 / .pi
            azimuthDegrees = sample.azimuth * 180 / .pi
            rollDegrees = sample.roll * 180 / .pi
        case .hover:
            hoverActive = sample.phase != .ended
            hoverZ = sample.zOffset
            altitudeDegrees = sample.altitude * 180 / .pi
            azimuthDegrees = sample.azimuth * 180 / .pi
            rollDegrees = sample.roll * 180 / .pi
            // A hover sample carrying non-zero attitude proves the runtime
            // workaround reached the post-16.2 API.
            if sample.altitude != 0 || sample.azimuth != 0 || sample.roll != 0 {
                hoverSupported = true
            }
        case .shortcut, .hello:
            break
        }
    }
}
