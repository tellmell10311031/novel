using System;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    // 設定画面。白・グレー基調。色は意味があるときだけ使う（赤＝未設定・エラー、緑＝監視中）。
    public sealed class MainForm : Form
    {
        static readonly Color Ink = Color.FromArgb(34, 34, 34);
        static readonly Color Muted = Color.FromArgb(102, 102, 102);
        static readonly Color Line = Color.FromArgb(187, 187, 187);
        static readonly Color Soft = Color.FromArgb(240, 240, 240);
        static readonly Color Danger = Color.FromArgb(180, 35, 24);
        static readonly Color Good = Color.FromArgb(26, 127, 55);

        readonly HttpServer server;

        TextBox txtToken, txtUrl, txtTopic, txtLog;
        Label lblServer, lblChrome, lblArea, lblMark, lblWatch;
        CheckBox chkChrome;
        ListView list;
        NumericUpDown numDelay, numTol;
        System.Windows.Forms.Timer uiTimer;

        public MainForm(HttpServer server)
        {
            this.server = server;
            Text = "GbfRemote - Apple Watch リモコン";
            Font = SystemFonts.MessageBoxFont;
            BackColor = Color.White;
            ForeColor = Ink;
            ClientSize = new Size(800, 820);
            MinimumSize = new Size(500, 400);
            AutoScroll = true;
            AutoScrollMinSize = new Size(780, 1000);
            StartPosition = FormStartPosition.CenterScreen;
            BuildUi();

            Logger.Added += OnLogAdded;
            AppEvents.Changed += OnChanged;
            foreach (string l in Logger.Snapshot()) txtLog.AppendText(l + "\r\n");
            RefreshAll();

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshStatus(); };
            uiTimer.Start();
        }

        // ---------- 画面の組み立て ----------
        GroupBox Group(string title, int y, int height)
        {
            GroupBox g = new GroupBox();
            g.Text = title;
            g.SetBounds(10, y, 765, height);
            g.ForeColor = Ink;
            Controls.Add(g);
            return g;
        }

        Label Lbl(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, w, 20);
            l.ForeColor = Ink;
            parent.Controls.Add(l);
            return l;
        }

        Button Btn(Control parent, string text, int x, int y, int w, EventHandler click, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 28);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = primary ? Ink : Line;
            b.BackColor = primary ? Ink : Soft;
            b.ForeColor = primary ? Color.White : Ink;
            b.UseVisualStyleBackColor = false;
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        TextBox RoText(Control parent, int x, int y, int w)
        {
            TextBox t = new TextBox();
            t.SetBounds(x, y, w, 24);
            t.ReadOnly = true;
            t.BackColor = Color.White;
            t.ForeColor = Ink;
            parent.Controls.Add(t);
            return t;
        }

        void BuildUi()
        {
            // 接続
            GroupBox g1 = Group("接続", 10, 120);
            Lbl(g1, "合言葉", 14, 28, 80);
            txtToken = RoText(g1, 100, 24, 330);
            Btn(g1, "コピー", 440, 22, 70, delegate { CopyText(txtToken.Text, "合言葉"); }, false);
            Btn(g1, "再生成", 516, 22, 70, OnRegenToken, false);
            Lbl(g1, "操作ページ", 14, 62, 80);
            txtUrl = RoText(g1, 100, 58, 410);
            Btn(g1, "URLをコピー", 516, 56, 100, delegate { CopyText(txtUrl.Text, "操作ページのURL"); }, false);
            lblServer = Lbl(g1, "", 14, 92, 730);
            lblServer.ForeColor = Muted;

            // Chrome
            GroupBox g2 = Group("Chrome", 140, 140);
            chkChrome = new CheckBox();
            chkChrome.Text = "起動時にChromeを開く";
            chkChrome.SetBounds(14, 24, 200, 24);
            chkChrome.CheckedChanged += delegate
            {
                AppSettings.Cur.LaunchChrome = chkChrome.Checked;
                AppSettings.Cur.Save();
            };
            g2.Controls.Add(chkChrome);
            Btn(g2, "Chromeを開く", 230, 22, 120, OnOpenChrome, false);
            Btn(g2, "Chromeに合わせる", 358, 22, 140, OnFitChrome, false);
            lblChrome = Lbl(g2, "", 14, 58, 740);
            lblArea = Lbl(g2, "", 14, 82, 740);
            Btn(g2, "範囲を手動で指定", 14, 104, 140, OnPickArea, false);
            Lbl(g2, "Chrome 連携がうまくいかないときに使います。", 162, 109, 500).ForeColor = Muted;

            // ボタン
            GroupBox g3 = Group("ボタン", 290, 250);
            list = new ListView();
            list.SetBounds(14, 24, 735, 130);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.GridLines = false;
            list.Columns.Add("名前", 150);
            list.Columns.Add("種類", 80);
            list.Columns.Add("内容", 270);
            list.Columns.Add("位置", 220);
            list.DoubleClick += delegate { OnEditButton(null, EventArgs.Empty); };
            g3.Controls.Add(list);
            Btn(g3, "追加", 14, 162, 70, OnAddButton, false);
            Btn(g3, "編集", 90, 162, 70, OnEditButton, false);
            Btn(g3, "削除", 166, 162, 70, OnDeleteButton, false);
            Btn(g3, "位置を指定", 620, 162, 129, OnPickButtonPosition, true);
            Lbl(g3, "ボタン後の待ち時間（ミリ秒）", 14, 206, 190);
            numDelay = new NumericUpDown();
            numDelay.SetBounds(210, 202, 80, 24);
            numDelay.Minimum = 0; numDelay.Maximum = 5000; numDelay.Increment = 100;
            numDelay.Value = Math.Max(0, Math.Min(5000, AppSettings.Cur.DelayMs));
            numDelay.ValueChanged += delegate
            {
                AppSettings.Cur.DelayMs = (int)numDelay.Value;
                AppSettings.Cur.Save();
            };
            g3.Controls.Add(numDelay);
            Lbl(g3, "0〜5000（100 刻み）。ボタンを押してから操作ページへ戻るまで待ちます。", 300, 206, 450).ForeColor = Muted;

            // 戦闘終了の通知
            GroupBox g4 = Group("戦闘終了の通知", 550, 200);
            Lbl(g4, "通知トピック名", 14, 28, 100);
            txtTopic = RoText(g4, 120, 24, 310);
            Btn(g4, "コピー", 440, 22, 70, delegate { CopyText(txtTopic.Text, "通知トピック名"); }, false);
            Btn(g4, "再生成", 516, 22, 70, OnRegenTopic, false);
            Btn(g4, "テスト通知を送る", 592, 22, 157, OnTestNotify, false);
            Lbl(g4, "戦闘終了画面の目印", 14, 66, 130);
            lblMark = Lbl(g4, "", 150, 66, 600);
            Btn(g4, "目印を登録", 14, 90, 110, OnPickMark, false);
            Btn(g4, "今の画面で確認", 130, 90, 120, OnProbe, false);
            Lbl(g4, "許容誤差（0〜255）", 270, 95, 130);
            numTol = new NumericUpDown();
            numTol.SetBounds(404, 91, 60, 24);
            numTol.Minimum = 0; numTol.Maximum = 255; numTol.Increment = 5;
            numTol.Value = Math.Max(0, Math.Min(255, AppSettings.Cur.Tolerance));
            numTol.ValueChanged += delegate
            {
                AppSettings.Cur.Tolerance = (int)numTol.Value;
                AppSettings.Cur.Save();
            };
            g4.Controls.Add(numTol);
            Lbl(g4, "赤・緑・青それぞれの差がこの値以内なら一致とみなします。", 472, 95, 280).ForeColor = Muted;
            lblWatch = Lbl(g4, "", 14, 136, 560);
            Btn(g4, "終了通知の監視を開始", 14, 160, 170, OnWatchStart, false);
            Btn(g4, "キャンセル", 190, 160, 100, OnWatchCancel, false);
            Lbl(g4, "監視は通知だけです。検知してもクリックなどの操作はしません。", 300, 165, 450).ForeColor = Muted;

            // ログ
            Lbl(this, "ログ", 14, 758, 100);
            txtLog = new TextBox();
            txtLog.SetBounds(10, 780, 765, 200);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.White;
            txtLog.ForeColor = Ink;
            Controls.Add(txtLog);
        }

        // ---------- 表示の更新 ----------
        void OnLogAdded(string line)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new Action(delegate { txtLog.AppendText(line + "\r\n"); })); }
            catch (Exception) { }
        }

        void OnChanged()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new Action(RefreshAll)); }
            catch (Exception) { }
        }

        static string TailscaleIp()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = u.Address.GetAddressBytes();
                        if (b[0] == 100 && (b[1] & 0xC0) == 64) return u.Address.ToString();
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        static string Pct(int ratio)
        {
            return (ratio / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        void RefreshAll()
        {
            AppSettings s = AppSettings.Cur;
            txtToken.Text = s.Token;
            txtTopic.Text = s.Topic;
            string ip = TailscaleIp();
            txtUrl.Text = "http://" + (ip ?? "<PCのTailscale IP>") + ":" + s.Port + "/view?token=" + s.Token;
            if (!string.IsNullOrEmpty(server.StartError))
            {
                lblServer.Text = server.StartError;
                lblServer.ForeColor = Danger;
            }
            else
            {
                lblServer.Text = "ポート " + s.Port + " で待ち受け中。Tailscale とこの PC からだけ受け付けます"
                    + (s.AllowLan ? "（同じ LAN も許可）。" : "。")
                    + (ip == null ? " Tailscale の IP アドレスが見つかりません。" : "");
                lblServer.ForeColor = Muted;
            }
            if (chkChrome.Checked != s.LaunchChrome) chkChrome.Checked = s.LaunchChrome;
            RefreshStatus();
            RefreshList();
        }

        void RefreshStatus()
        {
            AppSettings s = AppSettings.Cur;
            lblChrome.Text = "Chrome: " + ChromeLink.Status;
            lblChrome.ForeColor = ChromeLink.StatusIsError ? Danger : Muted;

            Rectangle a = s.GetArea();
            if (AppSettings.AreaValid(a))
            {
                lblArea.Text = "ゲーム画面の範囲: 左上 " + a.X + "," + a.Y + " / 大きさ " + a.Width + "x" + a.Height
                    + (s.AreaAuto ? "（Chrome に追従）" : "（手動で指定）");
                lblArea.ForeColor = Ink;
            }
            else
            {
                lblArea.Text = "ゲーム画面の範囲: 未設定（「Chromeに合わせる」か「範囲を手動で指定」を使ってください）";
                lblArea.ForeColor = Danger;
            }

            if (s.MarkSet)
            {
                lblMark.Text = "登録済み（横 " + Pct(s.MarkRx) + " 縦 " + Pct(s.MarkRy) + " / 色 "
                    + s.MarkR + "," + s.MarkG + "," + s.MarkB + "）";
                lblMark.ForeColor = Ink;
            }
            else
            {
                lblMark.Text = "未設定（結果画面を出して「目印を登録」を押してください）";
                lblMark.ForeColor = Danger;
            }

            if (BattleWatcher.IsRunning)
            {
                lblWatch.Text = "監視中（残り " + BattleWatcher.RemainingText() + "）";
                lblWatch.ForeColor = Good;
            }
            else
            {
                lblWatch.Text = "監視していません";
                lblWatch.ForeColor = Muted;
            }
        }

        void RefreshList()
        {
            int sel = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (RemoteButton b in AppSettings.Cur.ButtonSnapshot())
            {
                string kind, content, pos;
                Color posColor = Ink;
                if (b.Kind == RemoteButton.KindKey)
                {
                    kind = "キー送信"; content = b.Key; pos = "不要";
                }
                else if (b.Kind == RemoteButton.KindUrl)
                {
                    kind = "URLを開く"; content = b.Url; pos = "不要";
                }
                else
                {
                    kind = "クリック"; content = b.StartsWatch ? "押したら終了通知の監視を開始" : "";
                    if (b.HasPosition) pos = "横 " + Pct(b.Rx) + " 縦 " + Pct(b.Ry);
                    else { pos = "未設定（指定が必要）"; posColor = Danger; }
                }
                ListViewItem it = new ListViewItem(b.Name);
                it.Tag = b;
                it.UseItemStyleForSubItems = false;
                it.SubItems.Add(kind);
                it.SubItems.Add(content);
                ListViewItem.ListViewSubItem ps = it.SubItems.Add(pos);
                ps.ForeColor = posColor;
                list.Items.Add(it);
            }
            if (sel >= 0 && sel < list.Items.Count) list.Items[sel].Selected = true;
            list.EndUpdate();
        }

        RemoteButton SelectedButton()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as RemoteButton;
        }

        void CopyText(string text, string what)
        {
            try { Clipboard.SetText(text); Logger.Log(what + "をコピーしました。"); }
            catch (Exception) { MessageBox.Show(this, "コピーできませんでした。", Text); }
        }

        // ---------- 接続 ----------
        void OnRegenToken(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "合言葉を作り直します。iPhone のショートカットに入れた合言葉も入れ替えてください。よろしいですか？",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            AppSettings.Cur.RegenerateToken();
            AppSettings.Cur.Save();
            Logger.Log("合言葉を作り直しました。");
            RefreshAll();
        }

        // ---------- Chrome ----------
        void OnOpenChrome(object sender, EventArgs e)
        {
            ChromeLink.LaunchAsync(true);
        }

        void OnFitChrome(object sender, EventArgs e)
        {
            Thread t = new Thread(delegate()
            {
                string msg;
                bool ok = ChromeLink.Fit(out msg);
                Logger.Log(ok ? msg : msg + " Chrome を開いてから、もう一度押してください。");
                AppEvents.RaiseChanged();
            });
            t.IsBackground = true;
            t.Start();
        }

        // 画面にかぶせた板で 1 点、または範囲を選ぶ。この画面は隠し、選んだ後に色を読む（板が写らないようにするため）。
        bool Pick(OverlayMode mode, string prompt, out Rectangle rect, out Color color)
        {
            rect = Rectangle.Empty;
            color = Color.Empty;
            Hide();
            Application.DoEvents();
            Thread.Sleep(250);
            bool ok = false;
            try
            {
                using (OverlayForm f = new OverlayForm(mode, prompt))
                {
                    if (f.ShowDialog() == DialogResult.OK)
                    {
                        rect = f.Result;
                        ok = true;
                    }
                }
                if (ok && mode == OverlayMode.Point)
                {
                    Thread.Sleep(250); // 板が消えるのを待ってから色を読む
                    color = Native.GetPixel(rect.X, rect.Y);
                }
            }
            finally
            {
                Show();
                Activate();
            }
            return ok;
        }

        void OnPickArea(object sender, EventArgs e)
        {
            Rectangle r; Color c;
            if (!Pick(OverlayMode.Area, "ゲーム画面の範囲をドラッグで選んでください", out r, out c)) return;
            AppSettings s = AppSettings.Cur;
            s.SetArea(r);
            s.AreaAuto = false;
            s.Save();
            Logger.Log("ゲーム画面の範囲を手動で指定しました（Chrome には追従しません）。ボタンの位置と目印は、この範囲に対する割合で使われます。");
            RefreshAll();
        }

        // ---------- ボタン ----------
        void OnAddButton(object sender, EventArgs e)
        {
            RemoteButton b = new RemoteButton();
            b.Id = AppSettings.Cur.NewButtonId();
            b.Name = "新しいボタン";
            using (ButtonEditForm f = new ButtonEditForm(b))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            lock (AppSettings.Cur.Sync) { AppSettings.Cur.Buttons.Add(b); }
            AppSettings.Cur.Save();
            RefreshList();
        }

        void OnEditButton(object sender, EventArgs e)
        {
            RemoteButton b = SelectedButton();
            if (b == null) return;
            using (ButtonEditForm f = new ButtonEditForm(b))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            AppSettings.Cur.Save();
            RefreshList();
        }

        void OnDeleteButton(object sender, EventArgs e)
        {
            RemoteButton b = SelectedButton();
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除します。よろしいですか？", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            lock (AppSettings.Cur.Sync) { AppSettings.Cur.Buttons.Remove(b); }
            AppSettings.Cur.Save();
            RefreshList();
        }

        bool EnsureArea()
        {
            ChromeLink.RefreshArea();
            if (AppSettings.AreaValid(AppSettings.Cur.GetArea())) return true;
            MessageBox.Show(this, "先にゲーム画面の範囲を決めてください。「Chromeに合わせる」か「範囲を手動で指定」を使います。", Text);
            return false;
        }

        void OnPickButtonPosition(object sender, EventArgs e)
        {
            RemoteButton b = SelectedButton();
            if (b == null) { MessageBox.Show(this, "位置を決めるボタンを一覧から選んでください。", Text); return; }
            if (b.Kind != RemoteButton.KindClick) { MessageBox.Show(this, "位置の指定が必要なのは「クリック」のボタンだけです。", Text); return; }
            if (!EnsureArea()) return;
            Rectangle r; Color c;
            if (!Pick(OverlayMode.Point, "「" + b.Name + "」にしたい場所を 1 回クリックしてください", out r, out c)) return;
            ChromeLink.RefreshArea();
            Rectangle a = AppSettings.Cur.GetArea();
            if (!a.Contains(r.Location))
            {
                MessageBox.Show(this, "ゲーム画面の範囲の外がクリックされました。範囲の中をクリックしてください。", Text);
                return;
            }
            b.Rx = AppSettings.ToRatio(r.X, a.X, a.Width);
            b.Ry = AppSettings.ToRatio(r.Y, a.Y, a.Height);
            AppSettings.Cur.Save();
            Logger.Log("「" + b.Name + "」の位置を保存しました（横 " + Pct(b.Rx) + " 縦 " + Pct(b.Ry) + "）。");
            RefreshList();
        }

        // ---------- 通知 ----------
        void OnRegenTopic(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "通知トピック名を作り直します。iPhone の ntfy アプリで、新しいトピック名を購読し直してください。よろしいですか？",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            AppSettings.Cur.RegenerateTopic();
            AppSettings.Cur.Save();
            Logger.Log("通知トピック名を作り直しました。");
            RefreshAll();
        }

        void OnTestNotify(object sender, EventArgs e)
        {
            Logger.Log("テスト通知を送ります…");
            Thread t = new Thread(delegate()
            {
                bool ok = Notifier.Send(Notifier.Title, Notifier.TestMessage);
                if (ok) Logger.Log("テスト通知を送りました。");
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnPickMark(object sender, EventArgs e)
        {
            if (!EnsureArea()) return;
            MessageBox.Show(this, "戦闘の結果画面（OK ボタンなどが出ている画面）を Chrome に表示してから、次の画面で目印にしたい場所を 1 回クリックしてください。"
                + "\r\n文字や背景が変わらない、はっきりした色の場所がおすすめです。", Text);
            Rectangle r; Color c;
            if (!Pick(OverlayMode.Point, "結果画面の目印にしたい場所を 1 回クリックしてください", out r, out c)) return;
            ChromeLink.RefreshArea();
            Rectangle a = AppSettings.Cur.GetArea();
            if (!a.Contains(r.Location))
            {
                MessageBox.Show(this, "ゲーム画面の範囲の外がクリックされました。範囲の中をクリックしてください。", Text);
                return;
            }
            AppSettings s = AppSettings.Cur;
            s.MarkRx = AppSettings.ToRatio(r.X, a.X, a.Width);
            s.MarkRy = AppSettings.ToRatio(r.Y, a.Y, a.Height);
            s.MarkR = c.R; s.MarkG = c.G; s.MarkB = c.B;
            s.Save();
            Logger.Log("戦闘終了画面の目印を登録しました（色 " + c.R + "," + c.G + "," + c.B + "）。");
            RefreshAll();
        }

        void OnProbe(object sender, EventArgs e)
        {
            Color now; int diff;
            if (!BattleWatcher.Probe(out now, out diff))
            {
                Logger.Log("確認できませんでした。目印とゲーム画面の範囲が設定されているか確認してください。");
                return;
            }
            AppSettings s = AppSettings.Cur;
            bool match = diff <= s.Tolerance;
            Logger.Log("今の色 " + now.R + "," + now.G + "," + now.B + " / 登録した色 " + s.MarkR + "," + s.MarkG + "," + s.MarkB
                + " / 差 " + diff + " / 許容誤差 " + s.Tolerance + " → " + (match ? "一致" : "不一致"));
        }

        void OnWatchStart(object sender, EventArgs e)
        {
            string err = BattleWatcher.Start("設定画面から");
            if (err != null) MessageBox.Show(this, err, Text);
        }

        void OnWatchCancel(object sender, EventArgs e)
        {
            BattleWatcher.Cancel();
        }

        // ---------- 起動・終了 ----------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AppSettings s = AppSettings.Cur;
            foreach (string n in s.LoadNotes) Logger.Log(n);
            if (s.LaunchChrome) ChromeLink.LaunchAsync(true);
            else ChromeLink.Status = "自動では開きません（「Chromeを開く」で開けます）";

            if (!s.FirstRunDone)
            {
                s.FirstRunDone = true;
                s.Save();
                MessageBox.Show(this,
                    "初回のご案内\r\n\r\n"
                    + "このあと Windows ファイアウォールの確認が出たら、「許可」を選んでください（Tailscale 経由で使うために必要です）。\r\n"
                    + "このアプリは Windows の設定を勝手には変更しません。\r\n\r\n"
                    + "合言葉と通知トピック名は、他の人に教えないでください。インターネットへ直接公開する設定（ポート開放）もしないでください。",
                    Text);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            BattleWatcher.Cancel();
            server.Stop();
            AppSettings.Cur.Save();
            base.OnFormClosing(e);
        }
    }
}
