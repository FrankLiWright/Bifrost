import SwiftUI

/// Main tablet interface. Minimal by design: a dark surface, a rail of
/// customizable express keys, and the active area mapped 1:1 to the
/// computer's screen — the interaction model of a real graphics tablet.
struct ContentView: View {
    @StateObject private var model = TabletModel()
    @State private var showTelemetry = true

    var body: some View {
        ZStack {
            Color(red: 0.055, green: 0.06, blue: 0.07)
                .ignoresSafeArea()

            HStack(spacing: 0) {
                KeyRailView(model: model, store: model.shortcuts)
                Divider()
                    .background(Color.white.opacity(0.08))
                activeArea
            }
        }
        .preferredColorScheme(.dark)
        .onAppear {
            // A drawing tablet must never dim or sleep mid-stroke.
            UIApplication.shared.isIdleTimerDisabled = true
            if !model.isRunning {
                model.toggleServer()
            }
        }
    }

    // MARK: - Active area

    private var activeArea: some View {
        GeometryReader { proxy in
            let aspect = model.activeAspectRatio ?? (16.0 / 10.0)
            let fitted = fitRect(aspect: aspect, in: proxy.size)

            ZStack {
                // Dimmed unused surface, like a tablet's bezel area.
                Color.clear

                PencilCanvasRepresentable(model: model)
                    .frame(width: fitted.width, height: fitted.height)
                    .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                            .strokeBorder(Color.white.opacity(0.14), lineWidth: 1)
                    )
                    .overlay(cornerMarks)
                    .position(x: fitted.midX, y: fitted.midY)
            }
            .overlay(alignment: .top) { statusPill.padding(.top, 10) }
            .overlay(alignment: .bottomLeading) { telemetryPill.padding(12) }
            .overlay(alignment: .bottomTrailing) { modePills.padding(12) }
        }
    }

    /// Corner ticks marking the active area, echoing tablet surface markings.
    private var cornerMarks: some View {
        GeometryReader { proxy in
            let len: CGFloat = 12
            let color = Color.white.opacity(0.35)
            Path { path in
                let w = proxy.size.width, h = proxy.size.height
                path.move(to: CGPoint(x: 4, y: 4 + len)); path.addLine(to: CGPoint(x: 4, y: 4)); path.addLine(to: CGPoint(x: 4 + len, y: 4))
                path.move(to: CGPoint(x: w - 4 - len, y: 4)); path.addLine(to: CGPoint(x: w - 4, y: 4)); path.addLine(to: CGPoint(x: w - 4, y: 4 + len))
                path.move(to: CGPoint(x: 4, y: h - 4 - len)); path.addLine(to: CGPoint(x: 4, y: h - 4)); path.addLine(to: CGPoint(x: 4 + len, y: h - 4))
                path.move(to: CGPoint(x: w - 4 - len, y: h - 4)); path.addLine(to: CGPoint(x: w - 4, y: h - 4)); path.addLine(to: CGPoint(x: w - 4, y: h - 4 - len))
            }
            .stroke(color, lineWidth: 1.5)
        }
        .allowsHitTesting(false)
    }

    private func fitRect(aspect: CGFloat, in size: CGSize) -> CGRect {
        guard size.width > 0, size.height > 0 else { return .zero }
        var width = size.width
        var height = width / aspect
        if height > size.height {
            height = size.height
            width = height * aspect
        }
        return CGRect(x: (size.width - width) / 2,
                      y: (size.height - height) / 2,
                      width: width, height: height)
    }

    // MARK: - Floating pills

    private var statusPill: some View {
        HStack(spacing: 10) {
            Circle()
                .fill(model.isRunning ? Color.green : Color.red.opacity(0.8))
                .frame(width: 7, height: 7)
            Text(model.statusText)
                .font(.system(size: 12))
                .foregroundColor(.white.opacity(0.75))
                .lineLimit(1)
            Text(model.addressText)
                .font(.system(size: 12, design: .monospaced))
                .foregroundColor(.white.opacity(0.45))
            if let screen = model.pcScreenSize {
                Text("屏幕 \(Int(screen.width))×\(Int(screen.height))")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundColor(.white.opacity(0.35))
            }
            Button(model.isRunning ? "停止" : "启动") {
                model.toggleServer()
            }
            .font(.system(size: 12, weight: .semibold))
            .buttonStyle(.borderedProminent)
            .controlSize(.small)
            Button {
                model.clearCanvas()
            } label: {
                Image(systemName: "trash")
                    .font(.system(size: 12))
            }
            .buttonStyle(.bordered)
            .controlSize(.small)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(.ultraThinMaterial, in: Capsule())
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.08), lineWidth: 1))
    }

    private var telemetryPill: some View {
        Group {
            if showTelemetry {
                HStack(spacing: 14) {
                    metric("压感", String(format: "%.2f", model.pressure))
                    metric("倾斜", String(format: "%.0f°", model.altitudeDegrees))
                    metric("方位", String(format: "%.0f°", model.azimuthDegrees))
                    metric("侧旋", String(format: "%.0f°", model.rollDegrees))
                    metric("悬停", String(format: "%.2f", model.hoverZ))
                    HStack(spacing: 4) {
                        Circle()
                            .fill(model.hoverActive ? Color.blue : Color.gray.opacity(0.4))
                            .frame(width: 6, height: 6)
                        Text(model.hoverSupported ? "悬停API✓" : "悬停")
                            .font(.system(size: 10))
                            .foregroundColor(model.hoverSupported ? .blue : .white.opacity(0.4))
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 7)
                .background(.ultraThinMaterial, in: Capsule())
                .overlay(Capsule().strokeBorder(Color.white.opacity(0.08), lineWidth: 1))
                .onTapGesture { withAnimation { showTelemetry = false } }
            } else {
                Button {
                    withAnimation { showTelemetry = true }
                } label: {
                    Image(systemName: "waveform.path.ecg")
                        .font(.system(size: 12))
                        .padding(8)
                        .background(.ultraThinMaterial, in: Circle())
                }
                .buttonStyle(.plain)
                .foregroundColor(.white.opacity(0.5))
            }
        }
    }

    private var modePills: some View {
        HStack(spacing: 8) {
            Toggle(isOn: $model.penOnly) {
                Text("笔模式")
                    .font(.system(size: 11))
            }
            .toggleStyle(.button)
            .controlSize(.small)

            Text("样本 \(model.sampleCount)")
                .font(.system(size: 10, design: .monospaced))
                .foregroundColor(.white.opacity(0.3))
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .background(.ultraThinMaterial, in: Capsule())
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.08), lineWidth: 1))
    }

    private func metric(_ title: String, _ value: String) -> some View {
        HStack(spacing: 3) {
            Text(title)
                .font(.system(size: 10))
                .foregroundColor(.white.opacity(0.4))
            Text(value)
                .font(.system(size: 11, design: .monospaced))
                .foregroundColor(.white.opacity(0.8))
        }
    }
}
