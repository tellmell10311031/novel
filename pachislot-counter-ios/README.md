# パチスロ小役カウンター（iPhone アプリ版）

パチスロの総ゲーム数と小役（ベル・リプレイ・チェリー・スイカ）の出現回数を数えて、
出現確率（`1/xx.x`）を表示する iPhone アプリです。SwiftUI 製で、Xcode で開いてそのまま実機に入れられます。

このフォルダ（`pachislot-counter-ios/`）だけで完結していて、リポジトリ内の他のもの（ノベルゲームメーカー）には影響しません。

## 機能

- 総ゲーム数のカウント（+1 / +10）
- 小役のカウントと、小役ごと・合算の出現確率（例：`1/7.3`。まだ出ていないときは `1/---`）
- **ひとつ戻す**：直前の操作を取り消す（何回でも遡れます）
- **減らすモード**：ONの間、すべてのボタンが「増やす」から「減らす」に変わる（押し間違いの修正用）
- 小役の**名前変更・アイコン変更・追加・削除**（各行の「編集」、下の「＋小役」）
- **履歴**：操作を日時つきで保存（最新 1000 件）
- アプリを閉じても、再起動しても続きから数えられる（操作のたびに自動保存）
- **配置切替**：右上の「配置」から「ふつう／上を空ける／下を空ける」を選べます。
  動画のピクチャ・イン・ピクチャ（PiP）の小窓を置く場所として、画面の上または下を約 3 割空けます
- ドット絵風の白黒デザイン（ベル・リプレイ・チェリー・スイカ・その他のアイコン付き）
- 数えている間は画面が自動で暗くならない
- 「リセット」で回数と履歴をすべて 0 に戻す（小役の名前や追加した小役は残ります）

## 必要なもの

- Mac と Xcode 15 以降（App Store から無料）
- iPhone（iOS 16 以降）と、充電・接続用の USB ケーブル
- Apple ID（無料のものでOK）

## Xcode で開く

1. このリポジトリを Mac にダウンロード（または `git clone`）します。
2. `pachislot-counter-ios/PachislotCounter.xcodeproj` をダブルクリックして Xcode で開きます。
3. 左上のスキーム（実行対象）が `PachislotCounter` になっていることを確認します。
4. まずは動作確認：実行先を「iPhone 15」などの**シミュレータ**にして ▶（`Cmd + R`）を押すと起動します。

## 実機（自分の iPhone）に入れる（無料の Apple ID で署名）

有料の Apple Developer Program に入らなくても、無料の Apple ID で自分の iPhone に入れて使えます。

### 1. Apple ID を Xcode に登録する

1. Xcode のメニュー **Xcode → Settings…（設定）→ Accounts** を開きます。
2. 左下の **＋ → Apple ID** を選び、普段使っている Apple ID でサインインします。

### 2. 署名（Signing）を設定する

1. 左のファイル一覧で一番上の青い **PachislotCounter** プロジェクトをクリックします。
2. **TARGETS → PachislotCounter → Signing & Capabilities** タブを開きます。
3. **Automatically manage signing** にチェックを入れます。
4. **Team** で、自分の Apple ID（`○○ (Personal Team)`）を選びます。
5. **Bundle Identifier** を、世界で自分だけの名前に変えます。
   初期値の `com.example.PachislotCounter` のままだと失敗することがあるので、
   `com.<あなたの名前>.PachislotCounter` のように変えてください（例：`com.taro.PachislotCounter`）。

### 3. iPhone を準備する

1. iPhone を USB ケーブルで Mac につなぎ、「このコンピュータを信頼しますか？」で **信頼** を選びます。
2. iPhone の **設定 → プライバシーとセキュリティ → デベロッパモード** を ON にして、再起動します
   （項目が見つからないときは、一度 Xcode から実行を試すと表示されます）。

### 4. 実行する

1. Xcode 上部の実行先（デバイス名の表示）から、つないだ **自分の iPhone** を選びます。
2. ▶（`Cmd + R`）を押します。ビルドされて iPhone にインストールされます。
3. 初回は iPhone 側で「信頼されていないデベロッパ」と出て起動できないことがあります。
   **設定 → 一般 → VPN とデバイス管理** で自分の Apple ID を選び、**「信頼」** を押してからもう一度アプリを開いてください。

### 無料の Apple ID の注意点

- インストールしたアプリは **7 日間** で使えなくなります。使えなくなったら、もう一度 Xcode から ▶ を押せば入れ直せます
  （保存したデータは、アプリを消さずに上書きインストールすれば残ります）。
- 同時に入れられる自分用アプリの数や、1 週間に作れる App ID の数に上限があります。
- App Store での公開や TestFlight での配布には、有料の Apple Developer Program（年額）が必要です。

## 使い方

1. 1ゲームごとに「総ゲーム数」の **+1** を押します（まとめて数えるなら **+10**）。
2. 小役が出たら、その行（ベル／リプレイ…）をタップします。回数と確率が更新されます。
3. 押し間違えたら **↩ ひとつ戻す**。数え過ぎたものを減らしたいときは **減らすモード** を ON にしてからタップします。
4. 小役の名前を変えたいときや増やしたいときは、行の右の **編集**、または **＋小役** から。
5. 動画を小窓（PiP）で見ながら数えるときは、右上の **配置** で「上を空ける」または「下を空ける」を選び、
   空いたところに小窓を移動させます。

## ファイル構成

| ファイル | 内容 |
| --- | --- |
| `PachislotCounter.xcodeproj` | Xcode プロジェクト |
| `PachislotCounter/PachislotCounterApp.swift` | アプリの入り口 |
| `PachislotCounter/Models.swift` | データ（小役・履歴・状態）と、カウント・取り消し・自動保存 |
| `PachislotCounter/ContentView.swift` | メイン画面 |
| `PachislotCounter/ItemEditorView.swift` | 小役の追加・編集画面 |
| `PachislotCounter/HistoryView.swift` | 履歴画面 |
| `PachislotCounter/Theme.swift` | ドット絵風のデザインと、ドット絵アイコンのデータ |
| `PachislotCounter/Assets.xcassets` | アイコン・色の設定 |

データは iPhone 内の `UserDefaults`（キー `pachislot-counter-state-v1`）に JSON で保存され、外部には送信されません。

## 補足

- アプリのアイコン画像はまだ入っていません。ビルド時に「AppIcon に画像がない」という警告が出ますが、動作には影響しません。
  使いたい画像（1024×1024 の PNG）を `Assets.xcassets/AppIcon.appiconset` に置いて、Xcode で AppIcon にドラッグしてください。
- ドット絵アイコンは `Theme.swift` の文字列（`#` 黒 / `+` 灰 / `.` 透明）で描いています。形を変えたいときはここを編集します。
