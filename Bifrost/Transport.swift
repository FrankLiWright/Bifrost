import Foundation
import Network

/// TCP server the Windows companion connects to (default port 7878).
///
/// The transport is plain TCP so the exact same packets travel over Wi-Fi or
/// over USB (usbmuxd port forwarding). Tuned for minimum latency:
///   - TCP_NODELAY on every connection (Nagle would delay 38-byte frames)
///   - high-priority send queue
///   - local endpoint reuse so quick restarts never fail with
///     "address already in use"
///   - automatic retry on failure
final class PencilTransport {
    static let defaultPort: NWEndpoint.Port = 7878

    private var listener: NWListener?
    private var connections: [NWConnection] = []
    private let queue = DispatchQueue(label: "Bifrost.transport", qos: .userInteractive)

    private(set) var isRunning = false
    private(set) var connectedClients = 0
    private var retryCount = 0
    private var wantsRunning = false

    var onStatusChange: ((String) -> Void)?
    /// Reported when the Windows receiver announces its screen size.
    var onHello: ((Float, Float) -> Void)?

    func start(port: NWEndpoint.Port = PencilTransport.defaultPort) {
        guard listener == nil else { return }
        wantsRunning = true
        retryCount = 0
        startListener(port: port)
    }

    private func startListener(port: NWEndpoint.Port) {
        do {
            let tcpOptions = NWProtocolTCP.Options()
            tcpOptions.noDelay = true // kill Nagle latency for 38-byte frames

            let parameters = NWParameters(tls: nil, tcp: tcpOptions)
            parameters.allowLocalEndpointReuse = true // instant restarts

            let listener = try NWListener(using: parameters, on: port)
            listener.service = NWListener.Service(name: "Bifröst",
                                                  type: "_bifrost._tcp")
            listener.stateUpdateHandler = { [weak self] state in
                guard let self else { return }
                switch state {
                case .ready:
                    self.isRunning = true
                    self.retryCount = 0
                    self.onStatusChange?("监听 \(port.rawValue) 端口")
                case .failed(let error):
                    self.isRunning = false
                    self.listener?.cancel()
                    self.listener = nil
                    self.handleListenerFailure(error, port: port)
                default:
                    break
                }
            }
            listener.newConnectionHandler = { [weak self] connection in
                self?.accept(connection)
            }
            listener.start(queue: queue)
            self.listener = listener
        } catch {
            handleListenerFailure(error, port: port)
        }
    }

    private func handleListenerFailure(_ error: Error, port: NWEndpoint.Port) {
        guard wantsRunning else {
            onStatusChange?("已停止")
            return
        }
        let nsError = error as NSError

        // Automatic retry covers transient "address already in use".
        if retryCount < 3 {
            retryCount += 1
            onStatusChange?("监听失败，正在重试（\(retryCount)/3）…")
            queue.asyncAfter(deadline: .now() + 1) { [weak self] in
                guard let self, self.wantsRunning, self.listener == nil else { return }
                self.startListener(port: port)
            }
            return
        }

        var hint = ""
        if nsError.domain == NSPOSIXErrorDomain && (nsError.code == 1 || nsError.code == 13) {
            hint = "（本地网络权限被拒：设置 → 隐私与安全性 → 本地网络 → 允许 Bifröst）"
        } else if nsError.domain == NSPOSIXErrorDomain && nsError.code == 48 {
            hint = "（端口被占用，请几秒后再点启动）"
        }
        onStatusChange?("监听失败: \(nsError.localizedDescription)\(hint)")
    }

    func stop() {
        wantsRunning = false
        queue.async {
            self.connections.forEach { $0.cancel() }
            self.connections.removeAll()
            self.listener?.cancel()
            self.listener = nil
            self.isRunning = false
            self.connectedClients = 0
            self.onStatusChange?("已停止")
        }
    }

    func send(_ samples: [PencilSample]) {
        guard !samples.isEmpty else { return }
        var payload = Data(capacity: samples.count * PencilSample.encodedSize)
        for sample in samples {
            payload.append(sample.encoded())
        }
        queue.async { [weak self] in
            guard let self, !self.connections.isEmpty else { return }
            for connection in self.connections {
                connection.send(content: payload,
                                completion: .contentProcessed { _ in })
            }
        }
    }

    /// Sends an express-key keystroke to every connected computer.
    func sendShortcut(modifiers: UInt16, keyCode: UInt16) {
        let payload = PencilSample.shortcut(modifiers: modifiers, keyCode: keyCode)
        queue.async { [weak self] in
            guard let self else { return }
            for connection in self.connections {
                connection.send(content: payload,
                                completion: .contentProcessed { _ in })
            }
        }
    }

    private func accept(_ connection: NWConnection) {
        connection.stateUpdateHandler = { [weak self] state in
            guard let self else { return }
            switch state {
            case .ready:
                self.connections.append(connection)
                self.connectedClients = self.connections.count
                self.onStatusChange?("电脑已连接（\(self.connectedClients) 台）")
                self.receiveHello(on: connection)
            case .failed, .cancelled:
                self.connections.removeAll { $0 === connection }
                self.connectedClients = self.connections.count
                self.onStatusChange?("连接已断开（剩余 \(self.connectedClients) 台）")
            default:
                break
            }
        }
        connection.start(queue: queue)
    }

    /// Listens for the receiver's 38-byte hello frame carrying screen size.
    private func receiveHello(on connection: NWConnection) {
        connection.receive(minimumIncompleteLength: PencilSample.encodedSize,
                           maximumLength: PencilSample.encodedSize) { [weak self] data, _, _, error in
            guard let self, let data, error == nil else { return }
            // Normalize indices: receive may hand back a slice with a
            // non-zero start index.
            let frame = Data(data)
            if let hello = PencilSample.parseHello(frame) {
                DispatchQueue.main.async {
                    self.onHello?(hello.width, hello.height)
                }
            }
        }
    }
}

enum NetworkInfo {
    /// The iPad's Wi-Fi IPv4 address (en0), e.g. "192.168.1.23".
    static var wifiAddress: String? {
        var address: String?
        var ifaddr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddr) == 0, let first = ifaddr else { return nil }
        defer { freeifaddrs(ifaddr) }

        for pointer in sequence(first: first, next: { $0.pointee.ifa_next }) {
            let interface = pointer.pointee
            guard interface.ifa_addr.pointee.sa_family == UInt8(AF_INET) else { continue }
            guard String(cString: interface.ifa_name) == "en0" else { continue }

            var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            getnameinfo(interface.ifa_addr, socklen_t(interface.ifa_addr.pointee.sa_len),
                        &hostname, socklen_t(hostname.count),
                        nil, 0, NI_NUMERICHOST)
            address = String(cString: hostname)
        }
        return address
    }
}
