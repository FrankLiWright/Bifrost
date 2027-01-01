import Foundation

/// One digitizer sample captured from Apple Pencil (or hover).
/// Wire format is little-endian, fixed 38 bytes — keep in sync with
/// WindowsCompanion/BifrostReceiver/Program.cs.
///
/// Frame layout (38 bytes):
///   byte 0      kind: 1=touch, 2=hover, 3=shortcut(iPad→PC), 4=hello(PC→iPad)
///   byte 1      phase (touch/hover) or action (shortcut: 1=press)
///   bytes 2-29  seven Float32 values (layout depends on kind)
///   bytes 30-37 Float64 timestamp
struct PencilSample {
    enum Kind: UInt8 {
        case touch = 1
        case hover = 2
        case shortcut = 3
        case hello = 4
    }

    enum Phase: UInt8 {
        case began = 1
        case moved = 2
        case ended = 3
        case cancelled = 4
    }

    var kind: Kind
    var phase: Phase
    var x: Float          // 0...1, normalized across canvas width
    var y: Float          // 0...1, normalized across canvas height
    var pressure: Float   // 0...1
    var altitude: Float   // radians, 0 = flat on the screen, pi/2 = vertical
    var azimuth: Float    // radians
    var roll: Float       // radians, Apple Pencil Pro barrel roll (0 when unsupported)
    var zOffset: Float    // 0...1 hover height, 0 = touching the screen
    var timestamp: Double // seconds since device boot

    static let encodedSize = 38

    func encoded() -> Data {
        var data = Data(capacity: Self.encodedSize)
        data.append(kind.rawValue)
        data.append(phase.rawValue)
        for value in [x, y, pressure, altitude, azimuth, roll, zOffset] {
            var le = value.bitPattern.littleEndian
            withUnsafeBytes(of: &le) { data.append(contentsOf: $0) }
        }
        var ts = timestamp.bitPattern.littleEndian
        withUnsafeBytes(of: &ts) { data.append(contentsOf: $0) }
        return data
    }

    /// Shortcut frame: kind 3, action 1, modifier mask at bytes 2-3,
    /// Windows virtual-key code at bytes 4-5, rest zero.
    static func shortcut(modifiers: UInt16, keyCode: UInt16) -> Data {
        var data = Data(repeating: 0, count: encodedSize)
        data[0] = Kind.shortcut.rawValue
        data[1] = 1 // press
        withUnsafeBytes(of: modifiers.littleEndian) { data.replaceSubrange(2..<4, with: $0) }
        withUnsafeBytes(of: keyCode.littleEndian) { data.replaceSubrange(4..<6, with: $0) }
        return data
    }

    /// Hello frame sent by the Windows receiver on connect:
    /// kind 4, protocol version 1, screen width at bytes 2-5, height at 6-9.
    static func parseHello(_ data: Data) -> (width: Float, height: Float)? {
        guard data.count >= 10, data[0] == Kind.hello.rawValue else { return nil }
        let width = Float(bitPattern: uint32(data, at: 2))
        let height = Float(bitPattern: uint32(data, at: 6))
        guard width > 0, height > 0 else { return nil }
        return (width, height)
    }

    private static func uint32(_ data: Data, at offset: Int) -> UInt32 {
        var value: UInt32 = 0
        for i in 0..<4 {
            value |= UInt32(data[offset + i]) << (8 * UInt32(i))
        }
        return value
    }
}
