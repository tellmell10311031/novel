import SwiftUI

struct ContentView: View {
    @EnvironmentObject private var store: CounterStore
    @State private var showHistory = false
    @State private var showAdd = false
    @State private var editing: CounterItem?
    @State private var confirmReset = false

    private var state: AppState { store.state }

    var body: some View {
        GeometryReader { geo in
            VStack(spacing: 0) {
                if state.layout == .spaceTop {
                    PiPSpace(height: geo.size.height * 0.28)
                }
                mainContent
                if state.layout == .spaceBottom {
                    PiPSpace(height: geo.size.height * 0.28)
                }
            }
        }
        .background(Pixel.paper.ignoresSafeArea())
        .preferredColorScheme(.light)
        .sheet(isPresented: $showHistory) {
            HistoryView().environmentObject(store)
        }
        .sheet(isPresented: $showAdd) {
            ItemEditorView(item: nil) { name, icon in
                store.addItem(name: name, icon: icon)
            } onDelete: {
            }
        }
        .sheet(item: $editing) { item in
            ItemEditorView(item: item) { name, icon in
                store.updateItem(item.id, name: name, icon: icon)
            } onDelete: {
                store.deleteItem(item.id)
            }
        }
        .confirmationDialog("回数と履歴をすべて 0 に戻しますか？", isPresented: $confirmReset, titleVisibility: .visible) {
            Button("リセットする", role: .destructive) { store.resetCounts() }
            Button("キャンセル", role: .cancel) {}
        }
    }

    // MARK: 本体

    private var mainContent: some View {
        VStack(spacing: 12) {
            header
            gamesPanel
            combinedPanel
            ScrollView {
                VStack(spacing: 10) {
                    ForEach(state.items) { item in
                        itemRow(item)
                    }
                }
                .padding(.trailing, 4)
                .padding(.bottom, 4)
            }
            bottomBar
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    private var header: some View {
        HStack(spacing: 10) {
            Text("小役カウンター")
                .font(Pixel.font(20))
                .foregroundColor(Pixel.ink)
            Spacer()
            Menu {
                Picker("画面配置", selection: Binding(
                    get: { state.layout },
                    set: { store.setLayout($0) }
                )) {
                    ForEach(LayoutMode.allCases) { mode in
                        Text(mode.label).tag(mode)
                    }
                }
            } label: {
                headerLabel("配置")
            }
            Button { showHistory = true } label: { headerLabel("履歴") }
                .buttonStyle(PixelButtonStyle())
            Button { confirmReset = true } label: { headerLabel("リセット") }
                .buttonStyle(PixelButtonStyle())
        }
    }

    private func headerLabel(_ text: String) -> some View {
        Text(text)
            .font(Pixel.font(13))
            .foregroundColor(Pixel.ink)
            .padding(.horizontal, 8)
            .padding(.vertical, 6)
            .background(Pixel.paper)
            .overlay(Rectangle().stroke(Pixel.ink, lineWidth: 3))
    }

    private var gamesPanel: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                Text("総ゲーム数")
                    .font(Pixel.font(12))
                Text("\(state.totalGames)")
                    .font(Pixel.font(40))
                    .minimumScaleFactor(0.5)
                    .lineLimit(1)
            }
            .foregroundColor(Pixel.ink)
            Spacer()
            gameButton(1)
            gameButton(10)
        }
        .padding(10)
        .pixelPanel()
    }

    private func gameButton(_ amount: Int) -> some View {
        Button {
            store.addGames(amount)
            Haptics.tap()
        } label: {
            Text("\(state.decrementMode ? "−" : "+")\(amount)")
                .font(Pixel.font(22))
                .frame(width: 64, height: 52)
        }
        .buttonStyle(PixelButtonStyle(inverted: state.decrementMode))
    }

    private var combinedPanel: some View {
        HStack {
            Text("小役合算")
                .font(Pixel.font(14))
            Text("\(state.totalHits)回")
                .font(Pixel.font(14))
            Spacer()
            Text(state.rateText(hits: state.totalHits))
                .font(Pixel.font(26))
        }
        .foregroundColor(Pixel.ink)
        .padding(10)
        .pixelPanel()
    }

    private func itemRow(_ item: CounterItem) -> some View {
        HStack(spacing: 8) {
            Button {
                store.hit(item.id)
                Haptics.tap()
            } label: {
                HStack(spacing: 10) {
                    PixelIconView(kind: item.icon)
                        .frame(width: 48, height: 48)
                        .background(Pixel.paper)
                        .overlay(Rectangle().stroke(Pixel.ink, lineWidth: 2))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(item.name)
                            .font(Pixel.font(17))
                            .lineLimit(1)
                        Text(state.rateText(hits: item.count))
                            .font(Pixel.font(20))
                    }
                    Spacer()
                    Text("\(item.count)")
                        .font(Pixel.font(32))
                        .minimumScaleFactor(0.5)
                        .lineLimit(1)
                }
                .padding(8)
                .frame(minHeight: 68)
            }
            .buttonStyle(PixelButtonStyle(inverted: state.decrementMode))

            Button { editing = item } label: {
                Text("編集")
                    .font(Pixel.font(12))
                    .frame(width: 44, height: 68)
            }
            .buttonStyle(PixelButtonStyle())
        }
    }

    private var bottomBar: some View {
        HStack(spacing: 10) {
            Button {
                store.undo()
                Haptics.tap()
            } label: {
                Text("↩ ひとつ戻す")
                    .font(Pixel.font(15))
                    .frame(maxWidth: .infinity, minHeight: 48)
            }
            .buttonStyle(PixelButtonStyle())
            .disabled(!store.canUndo)
            .opacity(store.canUndo ? 1 : 0.4)

            Button {
                store.setDecrementMode(!state.decrementMode)
            } label: {
                Text(state.decrementMode ? "減らすモード ON" : "減らすモード")
                    .font(Pixel.font(13))
                    .frame(maxWidth: .infinity, minHeight: 48)
            }
            .buttonStyle(PixelButtonStyle(inverted: state.decrementMode))

            Button { showAdd = true } label: {
                Text("＋小役")
                    .font(Pixel.font(15))
                    .frame(minWidth: 64, minHeight: 48)
            }
            .buttonStyle(PixelButtonStyle())
        }
        .padding(.trailing, 3)
    }
}

/// ピクチャ・イン・ピクチャの小窓を置くための空きスペース
private struct PiPSpace: View {
    let height: CGFloat

    var body: some View {
        ZStack {
            Rectangle()
                .stroke(Pixel.ink, style: StrokeStyle(lineWidth: 3, dash: [6, 6]))
                .padding(8)
            Text("ここに動画の小窓（PiP）を置く")
                .font(Pixel.font(12))
                .foregroundColor(Pixel.gray)
        }
        .frame(height: height)
        .frame(maxWidth: .infinity)
    }
}

enum Haptics {
    static func tap() {
        UIImpactFeedbackGenerator(style: .light).impactOccurred()
    }
}
