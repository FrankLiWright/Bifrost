import Foundation

/// One customizable express key on the tablet's side rail, mirroring the
/// physical ExpressKeys on a Wacom/XP-Pen tablet. Pressing it sends the
/// keystroke to the Windows computer.
struct ShortcutKey: Codable, Identifiable, Equatable {
    var id = UUID()
    var name: String
    /// Modifier bitmask sent over the wire: bit0 Ctrl, bit1 Shift, bit2 Alt, bit3 Win.
    var modifiers: UInt16
    /// Windows virtual-key code (e.g. Z = 0x5A, "[" = 0xDB).
    var keyCode: UInt16

    var modifierSymbols: String {
        var parts: [String] = []
        if modifiers & 1 != 0 { parts.append("⌃") }
        if modifiers & 2 != 0 { parts.append("⇧") }
        if modifiers & 4 != 0 { parts.append("⌥") }
        if modifiers & 8 != 0 { parts.append("⊞") }
        return parts.joined()
    }

    var keyLabel: String {
        ShortcutKey.keyName(for: keyCode)
    }

    var comboLabel: String {
        modifierSymbols + keyLabel
    }

    static func keyName(for code: UInt16) -> String {
        switch code {
        case 0x08: return "⌫"
        case 0x09: return "⇥"
        case 0x0D: return "↩"
        case 0x1B: return "Esc"
        case 0x20: return "Space"
        case 0x21: return "PgUp"
        case 0x22: return "PgDn"
        case 0x2D: return "Ins"
        case 0x2E: return "Del"
        case 0x30...0x39, 0x41...0x5A:
            return String(UnicodeScalar(UInt8(code)))
        case 0x70...0x7B:
            return "F\(code - 0x6F)"
        case 0xBA: return ";"
        case 0xBB: return "="
        case 0xBC: return ","
        case 0xBD: return "-"
        case 0xBE: return "."
        case 0xBF: return "/"
        case 0xC0: return "`"
        case 0xDB: return "["
        case 0xDC: return "\\"
        case 0xDD: return "]"
        case 0xDE: return "'"
        default: return String(format: "0x%02X", code)
        }
    }

    /// Keys offered in the editor picker.
    static let pickableKeys: [(label: String, code: UInt16)] = {
        var keys: [(String, UInt16)] = []
        for c in UInt16(0x41)...0x5A { keys.append((String(UnicodeScalar(UInt8(c))), c)) }
        for c in UInt16(0x30)...0x39 { keys.append((String(UnicodeScalar(UInt8(c))), c)) }
        for i in UInt16(1)...12 { keys.append(("F\(i)", 0x6F + i)) }
        keys += [("[", 0xDB), ("]", 0xDD), ("-", 0xBD), ("=", 0xBB),
                 (",", 0xBC), (".", 0xBE), ("/", 0xBF), (";", 0xBA),
                 ("'", 0xDE), ("`", 0xC0), ("\\", 0xDC),
                 ("Esc", 0x1B), ("Tab", 0x09), ("Space", 0x20), ("↩", 0x0D)]
        return keys
    }()

    /// Factory defaults mirroring common drawing-app shortcuts (Photoshop).
    static let defaults: [ShortcutKey] = [
        ShortcutKey(name: "撤销", modifiers: 1, keyCode: 0x5A),        // Ctrl+Z
        ShortcutKey(name: "重做", modifiers: 1, keyCode: 0x59),        // Ctrl+Y
        ShortcutKey(name: "保存", modifiers: 1, keyCode: 0x53),        // Ctrl+S
        ShortcutKey(name: "笔刷−", modifiers: 0, keyCode: 0xDB),       // [
        ShortcutKey(name: "笔刷＋", modifiers: 0, keyCode: 0xDD),       // ]
        ShortcutKey(name: "橡皮擦", modifiers: 0, keyCode: 0x45),      // E
    ]
}

/// Persists the user's key layout.
final class ShortcutStore: ObservableObject {
    @Published var keys: [ShortcutKey] {
        didSet { save() }
    }

    private static let storageKey = "shortcutKeys.v1"

    init() {
        if let data = UserDefaults.standard.data(forKey: Self.storageKey),
           let decoded = try? JSONDecoder().decode([ShortcutKey].self, from: data),
           !decoded.isEmpty {
            keys = decoded
        } else {
            keys = ShortcutKey.defaults
        }
    }

    func resetToDefaults() {
        keys = ShortcutKey.defaults
    }

    private func save() {
        if let data = try? JSONEncoder().encode(keys) {
            UserDefaults.standard.set(data, forKey: Self.storageKey)
        }
    }
}
