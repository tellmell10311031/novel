import SwiftUI

@main
struct PachislotCounterApp: App {
    @StateObject private var store = CounterStore()
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(store)
                .onAppear {
                    // 動画を見ながら数えている間、画面が暗くならないようにする
                    UIApplication.shared.isIdleTimerDisabled = true
                }
        }
        .onChange(of: scenePhase) { phase in
            // 念のため、バックグラウンドに行くときにも保存する
            if phase != .active { store.save() }
        }
    }
}
