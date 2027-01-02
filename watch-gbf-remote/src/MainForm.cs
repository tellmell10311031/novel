using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    // 設定画面。白・グレー基調。プライマリ（濃いグレー）のボタンは「位置を指定」だけ。
    // 赤は「未設定・エラー」、緑は「監視中」を表すときだけ使う。
    public class MainForm : Form
    {
        private readonly Settings settings;
        private readonly Notifier notifier;
        private readonly Watcher watcher;
        private readonly Server server;

        private TextBox tokenBox;
        private TextBox topicBox;
        private ListView list;
        private Label rectLabel;
        private Label markLabel;
        private Panel swatch;
        private NumericUpDown tolBox;
        private NumericUpDown delayBox;
        private Label watchLabel;
        private Button watchStart;
        private Button watchCancel;
        private TextBox logBox;
        private System.Windows.Forms.Timer uiTimer;
        private bool resetNotice;

        private static readonly Color Gray = Color.FromArgb(90, 90, 90);
        private static readonly Color Red = Color.FromArgb(190, 40, 40);
        private static readonly Color Green = Color.FromArgb(26, 127, 55);

        public MainForm()
        {
            settings = Settings.Load();
            resetNotice = settings.ResetIfMonitorsChanged();
            notifier = new Notifier(settings);
            watcher = new Watcher(settings, notifier);
            server = new Server(settings, watcher);
            notifier.Log = AppendLog;
            watcher.Log = AppendLog;
            server.Log = AppendLog;

            BuildUi();
            RefreshAll();

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000; // 画面表示（残り時間）の更新だけ。操作は一切しない。
            uiTimer.Tick += delegate { UpdateWatchUi(); };
            uiTimer.Start();

            Shown += OnShown;
            FormClosing += delegate
            {
                watcher.Cancel();
                server.Stop();
            };
        }

        // ---- 画面づくり ----

        private Button MakeButton(Control parent, string text, int x, int y, int w, EventHandler onClick, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 28);
            if (primary)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Color.FromArgb(55, 55, 55);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Color.White;
                b.ForeColor = Color.FromArgb(40, 40, 40);
                b.FlatAppearance.BorderColor = Color.FromArgb(190, 190, 190);
            }
            b.Click += onClick;
            parent.Controls.Add(b);
            return b;
        }

        private Label MakeLabel(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            l.ForeColor = Color.FromArgb(40, 40, 40);
            parent.Controls.Add(l);
            return l;
        }

        private GroupBox MakeGroup(string title, int y, int h)
        {
            GroupBox g = new GroupBox();
            g.Text = title;
            g.Location = new Point(12, y);
            g.Size = new Size(736, h);
            g.ForeColor = Color.FromArgb(40, 40, 40);
            Controls.Add(g);
            return g;
        }

        private void BuildUi()
        {
            Text = "グラブル リモコン";
            Font = new Font("Yu Gothic UI", 9f);
            BackColor = Color.White;
            ClientSize = new Size(760, 900);
            MinimumSize = new Size(780, 700);
            StartPosition = FormStartPosition.CenterScreen;

            // 接続
            GroupBox g1 = MakeGroup("接続", 8, 62);
            MakeLabel(g1, "ポート " + settings.Port + "　合言葉", 12, 27, 150);
            tokenBox = new TextBox();
            tokenBox.ReadOnly = true;
            tokenBox.Location = new Point(165, 24);
            tokenBox.Size = new Size(300, 23);
            tokenBox.BackColor = Color.FromArgb(245, 245, 245);
            g1.Controls.Add(tokenBox);
            MakeButton(g1, "コピー", 475, 22, 70, delegate { CopyText(tokenBox.Text, "合言葉"); }, false);
            MakeButton(g1, "再生成", 551, 22, 70, OnRegenToken, false);

            // 通知
            GroupBox g2 = MakeGroup("終了通知（ntfy）", 76, 92);
            MakeLabel(g2, "通知トピック名", 12, 27, 100);
            topicBox = new TextBox();
            topicBox.ReadOnly = true;
            topicBox.Location = new Point(115, 24);
            topicBox.Size = new Size(350, 23);
            topicBox.BackColor = Color.FromArgb(245, 245, 245);
            g2.Controls.Add(topicBox);
            MakeButton(g2, "コピー", 475, 22, 70, delegate { CopyText(topicBox.Text, "トピック名"); }, false);
            MakeButton(g2, "再生成", 551, 22, 70, OnRegenTopic, false);
            MakeButton(g2, "テスト通知を送る", 627, 22, 100, OnTestNotify, false);
            Label warn = MakeLabel(g2, "トピック名は合言葉と同じ扱いです。他人に見せないでください（ログにも出しません）。", 12, 58, 700);
            warn.ForeColor = Gray;

            // ボタン
            GroupBox g3 = MakeGroup("ボタン（Apple Watch・操作ページから押せるもの）", 174, 196);
            list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.Location = new Point(12, 24);
            list.Size = new Size(560, 160);
            list.Columns.Add("ボタン名", 170);
            list.Columns.Add("種類", 110);
            list.Columns.Add("設定", 260);
            list.DoubleClick += delegate { OnEditButton(null, EventArgs.Empty); };
            g3.Controls.Add(list);
            MakeButton(g3, "位置を指定", 584, 24, 140, OnPickPosition, true);
            MakeButton(g3, "ボタンを追加", 584, 60, 140, OnAddClickButton, false);
            MakeButton(g3, "URLボタンを追加", 584, 96, 140, OnAddUrlButton, false);
            MakeButton(g3, "編集", 584, 132, 66, OnEditButton, false);
            MakeButton(g3, "削除", 658, 132, 66, OnDeleteButton, false);

            // 範囲と目印
            GroupBox g4 = MakeGroup("ゲーム画面の範囲と、戦闘終了画面の目印", 376, 130);
            MakeLabel(g4, "ゲーム画面の範囲", 12, 29, 110);
            rectLabel = MakeLabel(g4, "", 125, 29, 330);
            MakeButton(g4, "範囲を指定", 470, 24, 100, OnPickRect, false);
            MakeButton(g4, "確認", 576, 24, 70, OnPreviewRect, false);
            MakeLabel(g4, "戦闘終了の目印", 12, 69, 110);
            swatch = new Panel();
            swatch.Location = new Point(125, 68);
            swatch.Size = new Size(22, 22);
            swatch.BorderStyle = BorderStyle.FixedSingle;
            g4.Controls.Add(swatch);
            markLabel = MakeLabel(g4, "", 155, 69, 300);
            MakeButton(g4, "目印を登録", 470, 64, 100, OnPickMark, false);
            MakeButton(g4, "今の画面で確認", 576, 64, 110, OnCheckMark, false);
            MakeLabel(g4, "許容誤差（0〜255。大きいほど色の違いを許します）", 12, 100, 340);
            tolBox = new NumericUpDown();
            tolBox.Minimum = 0;
            tolBox.Maximum = 255;
            tolBox.Location = new Point(360, 97);
            tolBox.Size = new Size(70, 23);
            tolBox.Value = Math.Max(0, Math.Min(255, settings.Tolerance));
            tolBox.ValueChanged += delegate
            {
                lock (settings.Sync)
                {
                    settings.Tolerance = (int)tolBox.Value;
                    settings.Save();
                }
            };
            g4.Controls.Add(tolBox);
            MakeLabel(g4, "ボタン後の待ち時間（ミリ秒）", 455, 100, 175);
            delayBox = new NumericUpDown();
            delayBox.Minimum = 0;
            delayBox.Maximum = 5000;
            delayBox.Increment = 100;
            delayBox.Location = new Point(635, 97);
            delayBox.Size = new Size(80, 23);
            delayBox.Value = Math.Max(0, Math.Min(5000, settings.ClickDelayMs));
            delayBox.ValueChanged += delegate
            {
                lock (settings.Sync)
                {
                    settings.ClickDelayMs = (int)delayBox.Value;
                    settings.Save();
                }
            };
            g4.Controls.Add(delayBox);

            // 監視
            GroupBox g5 = MakeGroup("終了通知の監視（通知するだけです。クリックなどは一切しません）", 512, 62);
            watchLabel = MakeLabel(g5, "", 12, 29, 400);
            watchStart = MakeButton(g5, "終了通知の監視を開始", 440, 24, 170, OnWatchStart, false);
            watchCancel = MakeButton(g5, "キャンセル", 616, 24, 100, delegate { watcher.Cancel(); UpdateWatchUi(); }, false);

            // ログ
            GroupBox g6 = MakeGroup("ログ", 580, 310);
            g6.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            logBox = new TextBox();
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.BackColor = Color.FromArgb(250, 250, 250);
            logBox.Location = new Point(12, 22);
            logBox.Size = new Size(712, 276);
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            g6.Controls.Add(logBox);
        }

        // ---- 表示の更新 ----

        private void RefreshAll()
        {
            lock (settings.Sync)
            {
                tokenBox.Text = settings.Token;
                topicBox.Text = settings.Topic;
            }
            RefreshList();
            RefreshRectMark();
            UpdateWatchUi();
        }

        private static string KindName(ButtonDef b)
        {
            if (b.Kind == "url") return "URLを開く";
            if (b.Kind == "key") return "キー（" + b.Key + "）";
            return "クリック";
        }

        private void RefreshList()
        {
            string selected = SelectedId();
            list.Items.Clear();
            foreach (ButtonDef b in settings.GetButtons())
            {
                string detail;
                bool bad = false;
                if (b.Kind == "url")
                {
                    detail = b.Url;
                }
                else if (b.Kind == "key")
                {
                    detail = "ゲーム画面の範囲の中心にキーを送ります";
                }
                else if (b.PosSet)
                {
                    detail = "位置 (" + b.X + ", " + b.Y + ")";
                }
                else
                {
                    detail = "位置が未指定";
                    bad = true;
                }
                ListViewItem item = new ListViewItem(b.Name);
                item.SubItems.Add(KindName(b));
                item.SubItems.Add(detail);
                item.Tag = b.Id;
                if (bad) item.ForeColor = Red;
                item.Selected = (b.Id == selected);
                list.Items.Add(item);
            }
        }

        private void RefreshRectMark()
        {
            Rectangle r;
            if (settings.GetRect(out r))
            {
                rectLabel.Text = "左上 (" + r.X + ", " + r.Y + ")　大きさ " + r.Width + " × " + r.Height;
                rectLabel.ForeColor = Color.FromArgb(40, 40, 40);
            }
            else
            {
                rectLabel.Text = "未指定";
                rectLabel.ForeColor = Red;
            }
            Point p;
            Color c;
            int tol;
            if (settings.GetMark(out p, out c, out tol))
            {
                swatch.BackColor = c;
                markLabel.Text = "位置 (" + p.X + ", " + p.Y + ")　色 RGB(" + c.R + ", " + c.G + ", " + c.B + ")";
                markLabel.ForeColor = Color.FromArgb(40, 40, 40);
            }
            else
            {
                swatch.BackColor = Color.White;
                markLabel.Text = "未登録";
                markLabel.ForeColor = Red;
            }
        }

        private void UpdateWatchUi()
        {
            if (watcher.Running)
            {
                int left = watcher.RemainingSeconds;
                watchLabel.Text = "監視中　残り " + (left / 60) + " 分 " + (left % 60).ToString("00") + " 秒";
                watchLabel.ForeColor = Green;
                watchStart.Enabled = false;
                watchCancel.Enabled = true;
            }
            else
            {
                watchLabel.Text = "監視していません";
                watchLabel.ForeColor = Gray;
                watchStart.Enabled = true;
                watchCancel.Enabled = false;
            }
        }

        public void AppendLog(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string>(AppendLog), text);
                }
                catch (Exception)
                {
                }
                return;
            }
            if (logBox == null) return;
            if (logBox.TextLength > 20000) logBox.Text = logBox.Text.Substring(10000);
            logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
        }

        private string SelectedId()
        {
            if (list == null || list.SelectedItems.Count == 0) return null;
            return (string)list.SelectedItems[0].Tag;
        }

        private void CopyText(string text, string what)
        {
            try
            {
                Clipboard.SetText(text);
                AppendLog(what + "をコピーしました。");
            }
            catch (Exception)
            {
                AppendLog("コピーできませんでした。");
            }
        }

        // ---- 起動時 ----

        private void OnShown(object sender, EventArgs e)
        {
            string err = server.Start();
            if (err != null)
            {
                AppendLog("サーバーを開始できませんでした：" + err);
                MessageBox.Show(this, "待ち受けを開始できませんでした。\r\nポート " + settings.Port
                    + " が他のアプリで使われている可能性があります。\r\n\r\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                AppendLog("待ち受けを開始しました（ポート " + settings.Port + "）。");
            }

            if (resetNotice)
            {
                MessageBox.Show(this, "モニターの構成が前回と変わっていました。\r\n保存していた位置・範囲・目印をすべて消したので、もう一度指定してください。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            bool first;
            lock (settings.Sync)
            {
                first = !settings.FirstRunDone;
            }
            if (first)
            {
                MessageBox.Show(this,
                    "初めて起動しました。\r\n\r\n"
                    + "Windows のセキュリティ警告（ファイアウォール）が出たら、内容を確認して、使うネットワークでの通信を許可してください。\r\n"
                    + "このアプリは、Windows の設定を自分で変更することはありません。\r\n\r\n"
                    + "インターネットには公開しないでください。外出先からは Tailscale 経由で使います。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                lock (settings.Sync)
                {
                    settings.FirstRunDone = true;
                    settings.Save();
                }
            }
        }

        // ---- 合言葉・トピック ----

        private void OnRegenToken(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "合言葉を作り直します。iPhone のショートカットの URL も書き換える必要があります。よろしいですか？",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            lock (settings.Sync)
            {
                settings.Token = Settings.NewToken();
                settings.Save();
            }
            RefreshAll();
            AppendLog("合言葉を作り直しました。");
        }

        private void OnRegenTopic(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "通知トピック名を作り直します。iPhone の ntfy アプリで、新しいトピック名を購読し直してください。よろしいですか？",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            lock (settings.Sync)
            {
                settings.Topic = Settings.NewTopic();
                settings.Save();
            }
            RefreshAll();
            AppendLog("通知トピック名を作り直しました。");
        }

        private void OnTestNotify(object sender, EventArgs e)
        {
            AppendLog("テスト通知を送ります…");
            notifier.SendAsync("グラブル リモコン（テスト）", "グラブル：テスト通知です", "テスト通知を送りました。");
        }

        // ---- ボタン ----

        private void OnAddClickButton(object sender, EventArgs e)
        {
            using (EditForm f = new EditForm("ボタンを追加", "", "", false))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                settings.AddButton(f.ResultName, "click", "");
            }
            RefreshList();
            AppendLog("ボタンを追加しました。「位置を指定」でクリック位置を決めてください。");
        }

        private void OnAddUrlButton(object sender, EventArgs e)
        {
            using (EditForm f = new EditForm("URLボタンを追加", "", "https://", true))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                settings.AddButton(f.ResultName, "url", f.ResultUrl);
            }
            RefreshList();
            AppendLog("URLボタンを追加しました。");
        }

        private void OnEditButton(object sender, EventArgs e)
        {
            string id = SelectedId();
            if (id == null) return;
            ButtonDef b = settings.FindButton(id);
            if (b == null) return;
            using (EditForm f = new EditForm("ボタンを編集", b.Name, b.Url, b.Kind == "url"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                settings.UpdateButton(id, f.ResultName, f.ResultUrl);
            }
            RefreshList();
        }

        private void OnDeleteButton(object sender, EventArgs e)
        {
            string id = SelectedId();
            if (id == null) return;
            ButtonDef b = settings.FindButton(id);
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除しますか？", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            settings.RemoveButton(id);
            RefreshList();
        }

        // ---- オーバーレイでの指定 ----

        // 設定画面を隠してから、半透明オーバーレイを出す。戻ったら設定画面を再表示する。
        private OverlayForm RunOverlay(bool rectMode, string message, out Bitmap snapshot, out bool ok)
        {
            Hide();
            Application.DoEvents();
            Thread.Sleep(300);
            snapshot = Native.Capture(SystemInformation.VirtualScreen);
            OverlayForm ov = new OverlayForm(rectMode, message);
            ok = (ov.ShowDialog() == DialogResult.OK);
            Show();
            Activate();
            return ov;
        }

        private void OnPickPosition(object sender, EventArgs e)
        {
            string id = SelectedId();
            if (id == null)
            {
                MessageBox.Show(this, "先に、一覧から位置を指定するボタンを選んでください。", Text);
                return;
            }
            ButtonDef b = settings.FindButton(id);
            if (b == null) return;
            if (b.Kind != "click")
            {
                MessageBox.Show(this, "このボタンは位置を指定する種類ではありません。", Text);
                return;
            }
            Bitmap snap;
            bool ok;
            OverlayForm ov = RunOverlay(false, "「" + b.Name + "」の位置：押したい場所を1回クリックしてください", out snap, out ok);
            snap.Dispose();
            if (ok)
            {
                settings.SetButtonPos(id, ov.ResultPoint.X, ov.ResultPoint.Y);
                AppendLog("「" + b.Name + "」の位置を保存しました。");
            }
            ov.Dispose();
            RefreshList();
        }

        private void OnPickRect(object sender, EventArgs e)
        {
            Bitmap snap;
            bool ok;
            OverlayForm ov = RunOverlay(true, "ゲーム画面の範囲：左上から右下までドラッグしてください", out snap, out ok);
            snap.Dispose();
            if (ok)
            {
                lock (settings.Sync)
                {
                    settings.Rect = ov.ResultRect;
                    settings.RectSet = true;
                    // 目印が新しい範囲の外に出たら、登録し直してもらう
                    if (settings.MarkSet && !settings.Rect.Contains(settings.MarkPos)) settings.MarkSet = false;
                    settings.Save();
                }
                AppendLog("ゲーム画面の範囲を保存しました。");
            }
            ov.Dispose();
            RefreshRectMark();
        }

        private void OnPreviewRect(object sender, EventArgs e)
        {
            Rectangle r;
            if (!settings.GetRect(out r))
            {
                MessageBox.Show(this, "先に「範囲を指定」してください。", Text);
                return;
            }
            Hide();
            Application.DoEvents();
            Thread.Sleep(300);
            Bitmap bmp = null;
            try
            {
                bmp = Native.Capture(r);
            }
            finally
            {
                Show();
                Activate();
            }
            using (Form f = new Form())
            using (PictureBox pb = new PictureBox())
            {
                f.Text = "範囲の確認（この範囲が操作ページに表示されます）";
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(720, 460);
                pb.Dock = DockStyle.Fill;
                pb.SizeMode = PictureBoxSizeMode.Zoom;
                pb.Image = bmp;
                f.Controls.Add(pb);
                f.ShowDialog(this);
            }
            bmp.Dispose();
        }

        private void OnPickMark(object sender, EventArgs e)
        {
            Rectangle r;
            if (!settings.GetRect(out r))
            {
                MessageBox.Show(this, "先に「範囲を指定」でゲーム画面の範囲を決めてください。", Text);
                return;
            }
            MessageBox.Show(this,
                "戦闘の結果画面（OK ボタンなどが出ている画面）を表示してから、OK を押してください。\r\n"
                + "次に、その画面で他の画面と色が違う場所（OK ボタンの上など）を1回クリックします。",
                Text);
            Bitmap snap;
            bool ok;
            OverlayForm ov = RunOverlay(false, "戦闘終了の目印：結果画面の特徴的な場所を1回クリックしてください", out snap, out ok);
            if (ok)
            {
                Point p = ov.ResultPoint;
                Rectangle vs = SystemInformation.VirtualScreen;
                if (!r.Contains(p))
                {
                    MessageBox.Show(this, "ゲーム画面の範囲の外が選ばれました。範囲の内側をクリックしてください。", Text);
                }
                else
                {
                    Color c = snap.GetPixel(p.X - vs.X, p.Y - vs.Y);
                    lock (settings.Sync)
                    {
                        settings.MarkPos = p;
                        settings.MarkColor = c;
                        settings.MarkSet = true;
                        settings.Save();
                    }
                    AppendLog("戦闘終了の目印を登録しました。");
                }
            }
            snap.Dispose();
            ov.Dispose();
            RefreshRectMark();
        }

        private void OnCheckMark(object sender, EventArgs e)
        {
            Point p;
            Color c;
            int tol;
            if (!settings.GetMark(out p, out c, out tol))
            {
                MessageBox.Show(this, "先に「目印を登録」してください。", Text);
                return;
            }
            Hide();
            Application.DoEvents();
            Thread.Sleep(300);
            Color cur;
            bool inRange;
            bool match = false;
            try
            {
                match = watcher.CheckNow(out cur, out inRange);
            }
            catch (Exception)
            {
                cur = Color.Black;
                inRange = false;
            }
            Show();
            Activate();
            if (!inRange)
            {
                AppendLog("確認できませんでした（範囲か目印の設定を見直してください）。");
                return;
            }
            AppendLog("今の色 RGB(" + cur.R + ", " + cur.G + ", " + cur.B + ") / 登録した色 RGB(" + c.R + ", " + c.G + ", " + c.B
                + ") / 許容誤差 " + tol + " → " + (match ? "一致します" : "一致しません"));
        }

        // ---- 監視 ----

        private void OnWatchStart(object sender, EventArgs e)
        {
            string err = watcher.Start();
            if (err != null)
            {
                MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            AppendLog("終了通知の監視を開始しました。");
            UpdateWatchUi();
        }
    }
}
