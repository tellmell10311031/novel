using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    /// <summary>設定画面。白・グレー基調。濃い色のボタンは「位置を指定」だけ。</summary>
    public class MainForm : Form
    {
        static readonly Color Gray = Color.FromArgb(100, 100, 100);
        static readonly Color Bad = Color.FromArgb(179, 38, 30);     // 未設定・エラーだけに使う
        static readonly Color Good = Color.FromArgb(26, 127, 55);    // 監視中だけに使う

        readonly Server server = new Server();
        readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer();
        bool loading = true;

        TextBox tbToken, tbTopic, tbViewUrl, tbLog;
        CheckBox cbChrome;
        Label lblPort, lblChrome, lblRect, lblMark, lblWatch;
        ListView lv;
        NumericUpDown numDelay, numTol;

        public MainForm()
        {
            Core.S = Settings.Load();
            Log.Secrets = Core.S;
            Text = "GbfRemote（設定）";
            Font = new Font("Yu Gothic UI", 9F);
            BackColor = Color.White;
            ClientSize = new Size(760, 800);
            MinimumSize = new Size(780, 700);
            StartPosition = FormStartPosition.CenterScreen;
            BuildUi();
            Log.Line += OnLogLine;
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshStatus(); };
            Shown += OnShown;
            FormClosing += delegate { Log.Line -= OnLogLine; server.Stop(); };
        }

        // ---- 部品づくり ----
        Label Lbl(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y + 4, w, 20);
            l.ForeColor = Color.FromArgb(60, 60, 60);
            Controls.Add(l);
            return l;
        }

        Button Btn(string text, int x, int y, int w, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 28);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(170, 170, 170);
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(40, 40, 40);
            b.UseVisualStyleBackColor = false;
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        Button PrimaryBtn(string text, int x, int y, int w, EventHandler click)
        {
            Button b = Btn(text, x, y, w, click);
            b.BackColor = Color.FromArgb(55, 55, 55);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(55, 55, 55);
            return b;
        }

        TextBox Tb(int x, int y, int w, bool readOnly)
        {
            TextBox t = new TextBox();
            t.SetBounds(x, y + 1, w, 24);
            t.ReadOnly = readOnly;
            t.BackColor = Color.FromArgb(245, 245, 245);
            Controls.Add(t);
            return t;
        }

        void BuildUi()
        {
            // 接続
            Lbl("合言葉", 12, 12, 80);
            tbToken = Tb(100, 12, 340, true);
            Btn("コピー", 450, 12, 70, delegate { CopyText(tbToken.Text, "合言葉"); });
            Btn("再生成", 526, 12, 70, OnRegenToken);
            lblPort = Lbl("", 12, 44, 730);
            lblPort.ForeColor = Gray;

            // Chrome
            cbChrome = new CheckBox();
            cbChrome.Text = "起動時にChromeを開く";
            cbChrome.SetBounds(12, 80, 190, 24);
            cbChrome.CheckedChanged += OnChromeCheck;
            Controls.Add(cbChrome);
            Btn("Chromeに合わせる", 210, 78, 140, OnFit);
            Btn("Chromeを開く", 356, 78, 110, delegate { Core.LaunchChromeAsync(true); });
            lblChrome = Lbl("", 12, 110, 730);
            lblChrome.ForeColor = Gray;

            // ゲーム画面の範囲
            Lbl("ゲーム画面の範囲", 12, 142, 110);
            lblRect = Lbl("", 126, 142, 390);
            Btn("範囲を指定", 526, 140, 100, OnPickRect);
            Btn("確認", 632, 140, 70, OnPreview);

            // ボタン一覧
            lv = new ListView();
            lv.SetBounds(12, 180, 736, 150);
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.Columns.Add("名前", 170);
            lv.Columns.Add("種類", 110);
            lv.Columns.Add("位置・内容", 330);
            lv.Columns.Add("終了監視", 100);
            lv.DoubleClick += delegate { OnEditButton(null, null); };
            Controls.Add(lv);

            PrimaryBtn("位置を指定", 12, 338, 110, OnPickButtonPos);
            Btn("追加", 128, 338, 70, OnAddButton);
            Btn("編集", 204, 338, 70, OnEditButton);
            Btn("削除", 280, 338, 70, OnDeleteButton);
            Lbl("ボタン後の待ち時間（ミリ秒）", 400, 338, 190);
            numDelay = new NumericUpDown();
            numDelay.SetBounds(596, 340, 80, 24);
            numDelay.Minimum = 0;
            numDelay.Maximum = 5000;
            numDelay.Increment = 100;
            numDelay.ValueChanged += OnDelayChanged;
            Controls.Add(numDelay);

            // 通知
            Lbl("通知トピック名", 12, 382, 90);
            tbTopic = Tb(100, 382, 340, true);
            Btn("コピー", 450, 382, 70, delegate { CopyText(tbTopic.Text, "通知トピック名"); });
            Btn("再生成", 526, 382, 70, OnRegenTopic);
            Btn("テスト通知を送る", 602, 382, 130, OnTestNotify);
            Lbl("通知を押して開く操作ページURL", 12, 410, 190);
            tbViewUrl = Tb(204, 410, 528, false);
            tbViewUrl.Leave += OnViewUrlChanged;

            // 終了監視
            Lbl("戦闘終了の目印", 12, 448, 100);
            lblMark = Lbl("", 116, 448, 330);
            Btn("目印を登録", 450, 446, 100, OnPickMark);
            Lbl("許容誤差", 560, 448, 60);
            numTol = new NumericUpDown();
            numTol.SetBounds(624, 448, 60, 24);
            numTol.Minimum = 0;
            numTol.Maximum = 255;
            numTol.ValueChanged += OnTolChanged;
            Controls.Add(numTol);
            Btn("今の画面で確認", 12, 480, 120, OnCheckNow);
            Btn("終了通知の監視を開始", 138, 480, 160, OnStartWatch);
            Btn("キャンセル", 304, 480, 90, delegate { Watcher.Cancel(); RefreshStatus(); });
            lblWatch = Lbl("", 404, 480, 340);

            tbLog = new TextBox();
            tbLog.SetBounds(12, 520, 736, 268);
            tbLog.Multiline = true;
            tbLog.ReadOnly = true;
            tbLog.ScrollBars = ScrollBars.Vertical;
            tbLog.BackColor = Color.FromArgb(248, 248, 248);
            tbLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(tbLog);
        }

        // ---- 起動 ----
        void OnShown(object sender, EventArgs e)
        {
            Settings s = Core.S;
            loading = true;
            tbToken.Text = s.Token;
            tbTopic.Text = s.Topic;
            tbViewUrl.Text = s.ViewUrl;
            cbChrome.Checked = s.LaunchChrome;
            numDelay.Value = s.DelayMs;
            numTol.Value = s.Tol;
            loading = false;

            foreach (string n in s.Notes) Log.Write(n);

            string sig = Settings.MonitorSignature();
            if (s.Monitors != "" && s.Monitors != sig && !s.AutoRect)
            {
                s.HasRect = false;
                Log.Write("モニターの構成が前回と変わったため、ゲーム画面の範囲をリセットしました。「Chromeに合わせる」か「範囲を指定」をやり直してください。");
            }
            s.Monitors = sig;
            s.Save();

            string err;
            if (server.Start(out err))
            {
                Log.Write("待ち受けを開始しました（ポート " + s.Port.ToString(CultureInfo.InvariantCulture) + "）");
            }
            else
            {
                Log.Write("待ち受けを開始できませんでした: " + err + "（ほかのアプリが同じポートを使っている可能性があります）");
            }

            RefreshList();
            RefreshStatus();
            uiTimer.Start();

            if (!s.FirstRunDone)
            {
                MessageBox.Show(this,
                    "初めての起動です。\n\n"
                    + "Windows のファイアウォールの確認画面が出たら、「許可」を選んでください。\n"
                    + "（外出先の iPhone から接続するために必要です。このアプリが設定を勝手に変えることはありません。）\n\n"
                    + "合言葉と通知トピック名は自動で作りました。他人に見せたり、公開したりしないでください。",
                    "GbfRemote");
                s.FirstRunDone = true;
                s.Save();
            }

            if (s.LaunchChrome) Core.LaunchChromeAsync(true);
        }

        void OnLogLine(string line)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    tbLog.AppendText(line + "\r\n");
                    if (tbLog.TextLength > 60000) tbLog.Text = tbLog.Text.Substring(tbLog.TextLength - 30000);
                }));
            }
            catch (Exception) { }
        }

        // ---- 表示の更新 ----
        void RefreshStatus()
        {
            Settings s = Core.S;
            lblPort.Text = "ポート " + s.Port.ToString(CultureInfo.InvariantCulture) + " で待ち受け中（Tailscale とこの PC からだけ受け付けます"
                + (s.AllowLan ? "・同じ LAN も許可" : "") + "）";

            lblChrome.Text = string.IsNullOrEmpty(Core.ChromeStatus) ? "" : Core.ChromeStatus;
            lblChrome.ForeColor = (Core.ChromeStatus.IndexOf("見つかりません", StringComparison.Ordinal) >= 0) ? Bad : Gray;

            if (s.HasRect)
            {
                Rectangle r = s.Rect;
                lblRect.Text = r.Width.ToString(CultureInfo.InvariantCulture) + " × " + r.Height.ToString(CultureInfo.InvariantCulture)
                    + "（" + r.Left.ToString(CultureInfo.InvariantCulture) + ", " + r.Top.ToString(CultureInfo.InvariantCulture) + "）"
                    + (s.AutoRect ? " Chromeに追従" : " 手動で指定");
                lblRect.ForeColor = Gray;
            }
            else
            {
                lblRect.Text = "未設定";
                lblRect.ForeColor = Bad;
            }

            if (s.HasMark)
            {
                lblMark.Text = "登録済み 色 (" + s.MarkR + ", " + s.MarkG + ", " + s.MarkB + ")";
                lblMark.ForeColor = Gray;
            }
            else
            {
                lblMark.Text = "未登録";
                lblMark.ForeColor = Bad;
            }

            if (Watcher.Running)
            {
                int sec = Watcher.RemainingSec;
                lblWatch.Text = "監視中　残り " + (sec / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (sec % 60).ToString("00", CultureInfo.InvariantCulture);
                lblWatch.ForeColor = Good;
            }
            else
            {
                lblWatch.Text = "監視していません";
                lblWatch.ForeColor = Gray;
            }
        }

        static string TypeName(BtnDef b)
        {
            if (b.Type == "key") return "キー送信";
            if (b.Type == "url") return "URLを開く";
            return "クリック";
        }

        void RefreshList()
        {
            int sel = lv.SelectedIndices.Count > 0 ? lv.SelectedIndices[0] : -1;
            lv.BeginUpdate();
            lv.Items.Clear();
            lock (Core.S.Sync)
            {
                foreach (BtnDef b in Core.S.Buttons)
                {
                    ListViewItem it = new ListViewItem(b.Name);
                    it.SubItems.Add(TypeName(b));
                    string detail;
                    bool bad = false;
                    if (b.Type == "click")
                    {
                        if (b.HasPos)
                            detail = "x " + (b.Rx / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "% , y " + (b.Ry / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                        else
                        {
                            detail = "未設定（「位置を指定」を押してください）";
                            bad = true;
                        }
                    }
                    else detail = b.Arg;
                    it.SubItems.Add(detail);
                    it.SubItems.Add(b.Watch ? "始める" : "");
                    if (bad) it.SubItems[2].ForeColor = Bad;
                    it.UseItemStyleForSubItems = false;
                    it.Tag = b.Id;
                    lv.Items.Add(it);
                }
            }
            lv.EndUpdate();
            if (sel >= 0 && sel < lv.Items.Count) lv.Items[sel].Selected = true;
        }

        BtnDef SelectedButton()
        {
            if (lv.SelectedItems.Count == 0) return null;
            return Core.S.FindButton((string)lv.SelectedItems[0].Tag);
        }

        void CopyText(string text, string what)
        {
            try
            {
                Clipboard.SetText(text);
                Log.Write(what + "をコピーしました。");
            }
            catch (Exception ex) { Log.Write("コピーできませんでした: " + ex.Message); }
        }

        // ---- 接続・通知 ----
        void OnRegenToken(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "合言葉を作り直します。iPhone のショートカットの合言葉も書き換えが必要です。よろしいですか？", "合言葉の再生成", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Core.S.Token = Settings.RandomString(32);
            Core.S.Save();
            tbToken.Text = Core.S.Token;
            Log.Write("合言葉を作り直しました。");
        }

        void OnRegenTopic(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "通知トピック名を作り直します。iPhone の ntfy アプリで新しいトピック名を登録し直してください。よろしいですか？", "通知トピック名の再生成", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Core.S.Topic = Settings.RandomString(32);
            Core.S.Save();
            tbTopic.Text = Core.S.Topic;
            Log.Write("通知トピック名を作り直しました。");
        }

        void OnViewUrlChanged(object sender, EventArgs e)
        {
            string u = tbViewUrl.Text.Trim();
            if (u.Length > 0 && !Core.ValidUrl(u))
            {
                MessageBox.Show(this, "操作ページURLは http:// または https:// で始まるURLを入れてください。", "GbfRemote");
                tbViewUrl.Text = Core.S.ViewUrl;
                return;
            }
            Core.S.ViewUrl = u;
            Core.S.Save();
            Log.Write(u.Length > 0 ? "通知を押して開く操作ページURLを保存しました。" : "通知を押して開く操作ページURLを消しました。");
        }

        void OnTestNotify(object sender, EventArgs e)
        {
            Log.Write("テスト通知を送ります…");
            Thread t = new Thread(delegate()
            {
                if (Notifier.Send("グラブル", "グラブル：テスト通知です")) Log.Write("テスト通知を送りました。iPhone と Apple Watch を確認してください。");
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---- Chrome ----
        void OnChromeCheck(object sender, EventArgs e)
        {
            if (loading) return;
            Core.S.LaunchChrome = cbChrome.Checked;
            Core.S.Save();
        }

        void OnFit(object sender, EventArgs e)
        {
            Thread t = new Thread(delegate()
            {
                string err = Core.FitToChrome();
                if (err == null)
                {
                    Core.ChromeStatus = "Chrome に合わせました。";
                    Log.Write("Chrome に合わせて、ゲーム画面の範囲を設定しました。");
                }
                else
                {
                    Core.ChromeStatus = err;
                    Log.Write(err);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---- 手動の指定（オーバーレイ） ----
        // 設定画面を隠して、画面全体のスナップショットを撮ってからオーバーレイを出す。
        // （オーバーレイ越しだと色が変わってしまうため、目印の色はスナップショットから読む）
        bool RunOverlay(bool rectMode, string message, out OverlayForm result, out Bitmap snap)
        {
            result = null;
            snap = null;
            Hide();
            Application.DoEvents();
            Thread.Sleep(300);
            Rectangle vs = SystemInformation.VirtualScreen;
            try { snap = Native.Capture(vs); }
            catch (Exception) { snap = null; }
            OverlayForm ov = new OverlayForm(rectMode, message);
            DialogResult dr = ov.ShowDialog();
            Show();
            Activate();
            result = ov;
            return dr == DialogResult.OK;
        }

        void OnPickRect(object sender, EventArgs e)
        {
            OverlayForm ov;
            Bitmap snap;
            bool ok = RunOverlay(true, "ゲーム画面の範囲をドラッグで囲んでください", out ov, out snap);
            if (snap != null) snap.Dispose();
            if (!ok) return;
            lock (Core.S.Sync)
            {
                Core.S.Rect = ov.RectResult;
                Core.S.HasRect = true;
                Core.S.AutoRect = false;   // 手動で指定したので、Chrome への追従は止める
            }
            Core.S.Save();
            Log.Write("ゲーム画面の範囲を手動で指定しました（Chrome への追従は止めています。戻すには「Chromeに合わせる」）。");
            RefreshStatus();
        }

        bool NeedRect()
        {
            Core.RefreshRect();
            if (Core.S.HasRect) return true;
            MessageBox.Show(this, "先にゲーム画面の範囲を決めてください。「Chromeに合わせる」か「範囲を指定」を押します。", "GbfRemote");
            return false;
        }

        void OnPickButtonPos(object sender, EventArgs e)
        {
            BtnDef b = SelectedButton();
            if (b == null) { MessageBox.Show(this, "一覧からボタンを選んでください。", "GbfRemote"); return; }
            if (b.Type != "click") { MessageBox.Show(this, "位置を指定できるのは「クリック」のボタンだけです。", "GbfRemote"); return; }
            if (!NeedRect()) return;

            OverlayForm ov;
            Bitmap snap;
            bool ok = RunOverlay(false, "「" + b.Name + "」を押したい場所を1回クリックしてください", out ov, out snap);
            if (snap != null) snap.Dispose();
            if (!ok) return;

            Core.RefreshRect();
            Rectangle r = Core.S.Rect;
            Point p = ov.PointResult;
            if (!r.Contains(p))
            {
                MessageBox.Show(this, "ゲーム画面の範囲の外がクリックされました。範囲の中をクリックしてください。", "GbfRemote");
                return;
            }
            lock (Core.S.Sync)
            {
                foreach (BtnDef x in Core.S.Buttons)
                {
                    if (x.Id != b.Id) continue;
                    x.Rx = (int)((long)(p.X - r.Left) * 10000 / r.Width);
                    x.Ry = (int)((long)(p.Y - r.Top) * 10000 / r.Height);
                }
            }
            Core.S.Save();
            Log.Write("「" + b.Name + "」の位置を登録しました。");
            RefreshList();
        }

        void OnPickMark(object sender, EventArgs e)
        {
            if (!NeedRect()) return;
            OverlayForm ov;
            Bitmap snap;
            bool ok = RunOverlay(false, "戦闘終了の結果画面（OKボタンなどが出ている画面）で、目印にしたい1点をクリックしてください", out ov, out snap);
            try
            {
                if (!ok) return;
                Core.RefreshRect();
                Rectangle r = Core.S.Rect;
                Point p = ov.PointResult;
                if (!r.Contains(p))
                {
                    MessageBox.Show(this, "ゲーム画面の範囲の外がクリックされました。範囲の中をクリックしてください。", "GbfRemote");
                    return;
                }
                if (snap == null)
                {
                    MessageBox.Show(this, "画面の色を読み取れませんでした。", "GbfRemote");
                    return;
                }
                Rectangle vs = SystemInformation.VirtualScreen;
                Color c = snap.GetPixel(p.X - vs.Left, p.Y - vs.Top);
                lock (Core.S.Sync)
                {
                    Core.S.MarkRx = (int)((long)(p.X - r.Left) * 10000 / r.Width);
                    Core.S.MarkRy = (int)((long)(p.Y - r.Top) * 10000 / r.Height);
                    Core.S.MarkR = c.R;
                    Core.S.MarkG = c.G;
                    Core.S.MarkB = c.B;
                }
                Core.S.Save();
                Log.Write("戦闘終了の目印を登録しました。色 (" + c.R + ", " + c.G + ", " + c.B + ")");
                RefreshStatus();
            }
            finally
            {
                if (snap != null) snap.Dispose();
            }
        }

        void OnPreview(object sender, EventArgs e)
        {
            Core.RefreshRect();
            if (!Core.S.HasRect) { MessageBox.Show(this, "範囲が未設定です。", "GbfRemote"); return; }
            Bitmap bmp;
            try { bmp = Native.Capture(Core.S.Rect); }
            catch (Exception ex) { Log.Write("画面を取得できませんでした: " + ex.Message); return; }
            using (Form f = new Form())
            {
                f.Text = "範囲の確認";
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(420, 700);
                f.BackColor = Color.White;
                PictureBox pb = new PictureBox();
                pb.Dock = DockStyle.Fill;
                pb.SizeMode = PictureBoxSizeMode.Zoom;
                pb.Image = bmp;
                f.Controls.Add(pb);
                f.ShowDialog(this);
            }
            bmp.Dispose();
        }

        // ---- ボタンの追加・編集・削除 ----
        void OnAddButton(object sender, EventArgs e)
        {
            BtnDef b = new BtnDef();
            b.Id = "b" + Settings.RandomString(6);
            b.Name = "新しいボタン";
            using (EditForm f = new EditForm(b))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            lock (Core.S.Sync) { Core.S.Buttons.Add(b); }
            Core.S.Save();
            RefreshList();
            if (b.Type == "click") Log.Write("「" + b.Name + "」を追加しました。「位置を指定」でクリックする場所を決めてください。");
        }

        void OnEditButton(object sender, EventArgs e)
        {
            BtnDef b = SelectedButton();
            if (b == null) return;
            using (EditForm f = new EditForm(b))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            lock (Core.S.Sync)
            {
                for (int i = 0; i < Core.S.Buttons.Count; i++)
                    if (Core.S.Buttons[i].Id == b.Id) Core.S.Buttons[i] = b;
            }
            Core.S.Save();
            RefreshList();
        }

        void OnDeleteButton(object sender, EventArgs e)
        {
            BtnDef b = SelectedButton();
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除します。よろしいですか？", "削除", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            lock (Core.S.Sync) { Core.S.Buttons.RemoveAll(delegate(BtnDef x) { return x.Id == b.Id; }); }
            Core.S.Save();
            RefreshList();
        }

        void OnDelayChanged(object sender, EventArgs e)
        {
            if (loading) return;
            Core.S.DelayMs = (int)numDelay.Value;
            Core.S.Save();
        }

        void OnTolChanged(object sender, EventArgs e)
        {
            if (loading) return;
            Core.S.Tol = (int)numTol.Value;
            Core.S.Save();
        }

        // ---- 終了監視 ----
        void OnCheckNow(object sender, EventArgs e)
        {
            bool m;
            string info;
            Watcher.CheckMark(out m, out info);
            Log.Write((m ? "一致しました。" : "一致していません。") + info);
        }

        void OnStartWatch(object sender, EventArgs e)
        {
            string err;
            if (!Watcher.Start(out err)) MessageBox.Show(this, err, "GbfRemote");
            RefreshStatus();
        }
    }
}
