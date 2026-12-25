# デスクトップを漂う写真アプリ

保存した写真(既定: `Documents\mitene-backup\mitene_photos`)からランダムに選び、
小さな窓でデスクトップの上をゆっくり漂わせる Windows 用アプリです。
このフォルダ(`desktop-photo-pet/`)の中だけで完結しており、リポジトリの他のファイルには影響しません。

## 動き

- 同時に 5 枚を表示し、各写真は 30 秒ごとに入れ替わります(入れ替えのタイミングは写真ごとにずらしています)。
- 写真を**左クリック**すると、その写真をすぐ入れ替えます。
- **右クリック**でメニュー(入れ替え・終了)が出ます。終了はここからです。
- 似たカット(連写など)は「知覚ハッシュ(dHash)」でグループにまとめ、**グループ単位**で選びます。
  連写が 20 枚あっても 1 グループなので、出やすくなりません。同じグループの写真が同時に 2 枚出ることもありません。
  グループの中のどの 1 枚を出すかは、そのたびランダムです。

## 起動方法

1. [Python 3.10 以上](https://www.python.org/downloads/)を入れます(インストール時に「Add python.exe to PATH」にチェック)。
2. `desktop-photo-pet` フォルダの **`start.bat` をダブルクリック**します。
   初回だけ Pillow(画像ライブラリ)が自動でインストールされます。

コマンドで起動する場合:

```
cd desktop-photo-pet
python -m pip install -r requirements.txt
python photo_pet.py
```

## 初回は時間がかかります(2 回目以降は速い)

約 26,000 枚の特徴を調べるため、初回は数分〜十数分かかることがあります(画面に進み具合が出ます)。
結果は `%LOCALAPPDATA%\desktop-photo-pet\groups-cache.json` に保存され、次回からは再利用されます。

- 途中で閉じても、次回は続きから再開します。
- 写真が増えたときは、増えた分だけ調べ直します。
- 最初からやり直したいときは `--rebuild-cache` を付けて起動してください。

## オプション

| オプション | 意味 | 既定値 |
| --- | --- | --- |
| `--folder パス` | 写真フォルダ | `Documents\mitene-backup\mitene_photos` |
| `--count 数` | 同時に出す枚数 | 5 |
| `--interval 秒` | 入れ替え間隔 | 30 |
| `--size ピクセル` | 写真の長辺の大きさ | 240 |
| `--speed 数` | 漂う速さ(ピクセル/秒) | 25 |
| `--threshold 0〜7` | 似ている判定の広さ。大きいほど広くまとめる | 5 |
| `--rebuild-cache` | グループ化をやり直す | - |

例: `start.bat --count 3 --interval 60 --size 320`

「似ているのに別グループになる」ときは `--threshold 7`、「違う写真までまとまる」ときは `--threshold 3` を試してください。
`--threshold` を変えると、グループ化だけが自動でやり直されます(特徴の再計算はしません)。

## テスト

```
python -m unittest discover -s tests
```

## 補足・制限

- 対象は `jpg / jpeg / png / webp / bmp / gif` です(動画・HEIC は対象外)。
- Windows 以外でも動く場合がありますが、動作確認の対象は Windows です。
