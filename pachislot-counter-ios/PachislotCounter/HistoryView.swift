import SwiftUI

/// 操作の履歴（新しい順）
struct HistoryView: View {
    @EnvironmentObject private var store: CounterStore
    @Environment(\.dismiss) private var dismiss

    private static let formatter: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "ja_JP")
        f.dateFormat = "M/d HH:mm:ss"
        return f
    }()

    var body: some View {
        NavigationStack {
            Group {
                if store.state.history.isEmpty {
                    Text("まだ履歴はありません")
                        .foregroundColor(.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    List(store.state.history.reversed()) { entry in
                        HStack {
                            Text(Self.formatter.string(from: entry.date))
                                .font(.system(.footnote, design: .monospaced))
                                .foregroundColor(.secondary)
                            Text(store.displayName(for: entry))
                            Spacer()
                            Text(entry.delta > 0 ? "+\(entry.delta)" : "\(entry.delta)")
                                .font(.system(.body, design: .monospaced).bold())
                        }
                    }
                }
            }
            .navigationTitle("履歴（最新1000件）")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("閉じる") { dismiss() }
                }
            }
        }
    }
}
