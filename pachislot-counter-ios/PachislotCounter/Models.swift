import Foundation
import SwiftUI

/// ドット絵アイコンの種類
enum PixelIconKind: String, Codable, CaseIterable, Identifiable {
    case bell, replay, cherry, watermelon, generic

    var id: String { rawValue }

    var label: String {
        switch self {
        case .bell: return "ベル"
        case .replay: return "リプレイ"
        case .cherry: return "チェリー"
        case .watermelon: return "スイカ"
        case .generic: return "その他"
        }
    }
}

/// 小役ひとつ分のカウンター
struct CounterItem: Identifiable, Codable, Equatable {
    var id = UUID()
    var name: String
    var count: Int = 0
    var icon: PixelIconKind
}

/// 操作の履歴（itemID が nil のときは「総ゲーム数」への操作）
struct HistoryEntry: Identifiable, Codable, Equatable {
    var id = UUID()
    var date = Date()
    var itemID: UUID?
    var name: String
    var delta: Int
}

/// 画面レイアウト（PiP 小窓を置くための空きスペース）
enum LayoutMode: String, Codable, CaseIterable, Identifiable {
    case normal, spaceTop, spaceBottom

    var id: String { rawValue }

    var label: String {
        switch self {
        case .normal: return "ふつう"
        case .spaceTop: return "上を空ける"
        case .spaceBottom: return "下を空ける"
        }
    }
}

/// 保存される状態すべて
struct AppState: Codable, Equatable {
    var totalGames: Int = 0
    var items: [CounterItem] = []
    var history: [HistoryEntry] = []
    var layout: LayoutMode = .normal
    var decrementMode: Bool = false

    static var initial: AppState {
        AppState(items: [
            CounterItem(name: "ベル", icon: .bell),
            CounterItem(name: "リプレイ", icon: .replay),
            CounterItem(name: "チェリー", icon: .cherry),
            CounterItem(name: "スイカ", icon: .watermelon),
        ])
    }

    var totalHits: Int { items.reduce(0) { $0 + $1.count } }

    /// 「1/xx.x」形式の文字列。出現がまだないときは「1/---」
    func rateText(hits: Int) -> String {
        guard hits > 0, totalGames > 0 else { return "1/---" }
        return String(format: "1/%.1f", Double(totalGames) / Double(hits))
    }
}

@MainActor
final class CounterStore: ObservableObject {
    @Published private(set) var state: AppState

    private let key = "pachislot-counter-state-v1"
    private static let historyLimit = 1000

    init() {
        if let data = UserDefaults.standard.data(forKey: key),
           let saved = try? JSONDecoder().decode(AppState.self, from: data) {
            state = saved
        } else {
            state = .initial
        }
    }

    func save() {
        if let data = try? JSONEncoder().encode(state) {
            UserDefaults.standard.set(data, forKey: key)
        }
    }

    private func mutate(_ change: (inout AppState) -> Void) {
        change(&state)
        if state.history.count > Self.historyLimit {
            state.history.removeFirst(state.history.count - Self.historyLimit)
        }
        save()
    }

    // MARK: カウント操作

    /// 総ゲーム数を増やす（減らすモードのときは減らす）
    func addGames(_ amount: Int) {
        let wanted = state.decrementMode ? -amount : amount
        let delta = max(wanted, -state.totalGames)
        guard delta != 0 else { return }
        mutate {
            $0.totalGames += delta
            $0.history.append(HistoryEntry(itemID: nil, name: "ゲーム数", delta: delta))
        }
    }

    /// 小役を1つ増やす（減らすモードのときは減らす）
    func hit(_ id: UUID) {
        guard let index = state.items.firstIndex(where: { $0.id == id }) else { return }
        let delta = state.decrementMode ? -1 : 1
        guard state.items[index].count + delta >= 0 else { return }
        mutate {
            $0.items[index].count += delta
            $0.history.append(HistoryEntry(itemID: id, name: $0.items[index].name, delta: delta))
        }
    }

    /// ひとつ前の操作を取り消す
    func undo() {
        guard let last = state.history.last else { return }
        mutate { s in
            s.history.removeLast()
            if let id = last.itemID {
                if let i = s.items.firstIndex(where: { $0.id == id }) {
                    s.items[i].count = max(0, s.items[i].count - last.delta)
                }
            } else {
                s.totalGames = max(0, s.totalGames - last.delta)
            }
        }
    }

    var canUndo: Bool { !state.history.isEmpty }

    func setDecrementMode(_ on: Bool) { mutate { $0.decrementMode = on } }
    func setLayout(_ layout: LayoutMode) { mutate { $0.layout = layout } }

    // MARK: 小役の編集

    func addItem(name: String, icon: PixelIconKind) {
        mutate { $0.items.append(CounterItem(name: name, icon: icon)) }
    }

    func updateItem(_ id: UUID, name: String, icon: PixelIconKind) {
        guard let i = state.items.firstIndex(where: { $0.id == id }) else { return }
        mutate {
            $0.items[i].name = name
            $0.items[i].icon = icon
        }
    }

    func deleteItem(_ id: UUID) {
        mutate {
            $0.items.removeAll { $0.id == id }
            $0.history.removeAll { $0.itemID == id }
        }
    }

    /// 回数と履歴をすべて 0 / 空に戻す（小役の名前や並びは残す）
    func resetCounts() {
        mutate {
            $0.totalGames = 0
            for i in $0.items.indices { $0.items[i].count = 0 }
            $0.history.removeAll()
        }
    }

    /// 履歴に表示する名前（名前変更後は新しい名前を使う）
    func displayName(for entry: HistoryEntry) -> String {
        if let id = entry.itemID, let item = state.items.first(where: { $0.id == id }) {
            return item.name
        }
        return entry.name
    }
}
