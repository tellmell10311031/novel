import SwiftUI

/// 小役の追加・名前変更・アイコン変更・削除をする画面
struct ItemEditorView: View {
    let item: CounterItem?
    let onSave: (String, PixelIconKind) -> Void
    let onDelete: () -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var icon: PixelIconKind
    @State private var confirmDelete = false

    init(item: CounterItem?,
         onSave: @escaping (String, PixelIconKind) -> Void,
         onDelete: @escaping () -> Void) {
        self.item = item
        self.onSave = onSave
        self.onDelete = onDelete
        _name = State(initialValue: item?.name ?? "")
        _icon = State(initialValue: item?.icon ?? .generic)
    }

    private var trimmedName: String {
        name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("名前") {
                    TextField("例：ボーナス", text: $name)
                }
                Section("アイコン") {
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible()), count: 3), spacing: 12) {
                        ForEach(PixelIconKind.allCases) { kind in
                            Button { icon = kind } label: {
                                VStack(spacing: 4) {
                                    PixelIconView(kind: kind)
                                        .frame(width: 48, height: 48)
                                    Text(kind.label)
                                        .font(.caption)
                                        .foregroundColor(.black)
                                }
                                .padding(6)
                                .frame(maxWidth: .infinity)
                                .overlay(
                                    Rectangle().stroke(Color.black, lineWidth: icon == kind ? 3 : 0)
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.vertical, 4)
                }
                if item != nil {
                    Section {
                        Button("この小役を削除", role: .destructive) { confirmDelete = true }
                    }
                }
            }
            .navigationTitle(item == nil ? "小役を追加" : "小役を編集")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("キャンセル") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        onSave(trimmedName, icon)
                        dismiss()
                    }
                    .disabled(trimmedName.isEmpty)
                }
            }
            .confirmationDialog("削除すると、この小役の回数と履歴も消えます。", isPresented: $confirmDelete, titleVisibility: .visible) {
                Button("削除する", role: .destructive) {
                    onDelete()
                    dismiss()
                }
                Button("キャンセル", role: .cancel) {}
            }
        }
    }
}
