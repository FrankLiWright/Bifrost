import SwiftUI

/// The express-key rail down the side of the tablet, styled after the
/// physical ExpressKeys on a Wacom/XP-Pen tablet: minimal, dark, tactile.
struct KeyRailView: View {
    @ObservedObject var model: TabletModel
    @ObservedObject var store: ShortcutStore
    @State private var editingKey: ShortcutKey?
    @State private var showEditor = false

    var body: some View {
        VStack(spacing: 10) {
            ForEach(store.keys) { key in
                ExpressKeyCap(key: key) {
                    model.press(key)
                }
                .contextMenu {
                    Button("编辑") { editingKey = key }
                    Button("删除", role: .destructive) {
                        store.keys.removeAll { $0.id == key.id }
                    }
                }
            }

            Button {
                editingKey = ShortcutKey(name: "新按键", modifiers: 0, keyCode: 0x41)
            } label: {
                Image(systemName: "plus")
                    .font(.system(size: 15, weight: .medium))
                    .frame(width: 62, height: 40)
                    .background(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .strokeBorder(Color.white.opacity(0.12), lineWidth: 1)
                    )
                    .foregroundColor(.white.opacity(0.45))
            }

            Spacer(minLength: 0)

            Button {
                showEditor = true
            } label: {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 14, weight: .medium))
                    .frame(width: 62, height: 40)
                    .foregroundColor(.white.opacity(0.45))
            }
        }
        .padding(.vertical, 14)
        .frame(width: 88)
        .background(Color.white.opacity(0.03))
        .sheet(item: $editingKey) { key in
            KeyEditorView(store: store, key: key)
        }
        .sheet(isPresented: $showEditor) {
            KeyListEditorView(store: store)
        }
    }
}

/// A single key cap. Uses ButtonStyle so taps are never swallowed by the
/// press-animation gesture on any iOS version.
struct ExpressKeyCap: View {
    let key: ShortcutKey
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            VStack(spacing: 3) {
                Text(key.name)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundColor(.white.opacity(0.85))
                    .lineLimit(1)
                Text(key.comboLabel)
                    .font(.system(size: 10, design: .monospaced))
                    .foregroundColor(.white.opacity(0.4))
            }
            .frame(width: 62, height: 52)
        }
        .buttonStyle(KeyCapStyle())
    }
}

struct KeyCapStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.white.opacity(configuration.isPressed ? 0.14 : 0.07))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.1), lineWidth: 1)
            )
            .scaleEffect(configuration.isPressed ? 0.94 : 1)
            .animation(.easeOut(duration: 0.1), value: configuration.isPressed)
    }
}

/// Editor for one key: name + modifier toggles + key picker.
struct KeyEditorView: View {
    @ObservedObject var store: ShortcutStore
    @Environment(\.dismiss) private var dismiss

    @State private var name: String
    @State private var modifiers: UInt16
    @State private var keyCode: UInt16
    private let keyID: UUID

    init(store: ShortcutStore, key: ShortcutKey) {
        self.store = store
        self.keyID = key.id
        _name = State(initialValue: key.name)
        _modifiers = State(initialValue: key.modifiers)
        _keyCode = State(initialValue: key.keyCode)
    }

    var body: some View {
        NavigationView {
            Form {
                Section("名称") {
                    TextField("按键名称", text: $name)
                }
                Section("修饰键") {
                    Toggle("Ctrl", isOn: binding(1))
                    Toggle("Shift", isOn: binding(2))
                    Toggle("Alt", isOn: binding(4))
                    Toggle("Win", isOn: binding(8))
                }
                Section("按键") {
                    Picker("按键", selection: $keyCode) {
                        ForEach(ShortcutKey.pickableKeys, id: \.code) { item in
                            Text(item.label).tag(item.code)
                        }
                    }
                    .pickerStyle(.wheel)
                    .frame(height: 120)
                }
                Section {
                    HStack {
                        Text("组合预览")
                        Spacer()
                        Text(currentKey.comboLabel)
                            .font(.system(.body, design: .monospaced))
                            .foregroundColor(.secondary)
                    }
                }
            }
            .navigationTitle("编辑快捷键")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        var updated = currentKey
                        updated.id = keyID
                        if let index = store.keys.firstIndex(where: { $0.id == keyID }) {
                            store.keys[index] = updated
                        } else {
                            store.keys.append(updated)
                        }
                        dismiss()
                    }
                }
            }
        }
        .navigationViewStyle(.stack)
    }

    private var currentKey: ShortcutKey {
        ShortcutKey(id: keyID,
                    name: name.isEmpty ? "按键" : name,
                    modifiers: modifiers,
                    keyCode: keyCode)
    }

    private func binding(_ bit: UInt16) -> Binding<Bool> {
        Binding(
            get: { modifiers & bit != 0 },
            set: { on in
                if on { modifiers |= bit } else { modifiers &= ~bit }
            }
        )
    }
}

/// Manage the whole key list: reorder, delete, reset.
struct KeyListEditorView: View {
    @ObservedObject var store: ShortcutStore
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationView {
            List {
                Section("快捷键（长按拖动排序）") {
                    ForEach(store.keys) { key in
                        HStack {
                            Text(key.name)
                            Spacer()
                            Text(key.comboLabel)
                                .font(.system(.footnote, design: .monospaced))
                                .foregroundColor(.secondary)
                        }
                    }
                    .onDelete { store.keys.remove(atOffsets: $0) }
                    .onMove { store.keys.move(fromOffsets: $0, toOffset: $1) }
                }
                Section {
                    Button("恢复默认") { store.resetToDefaults() }
                }
            }
            .environment(\.editMode, .constant(.active))
            .navigationTitle("快捷键设置")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") { dismiss() }
                }
            }
        }
        .navigationViewStyle(.stack)
    }
}
