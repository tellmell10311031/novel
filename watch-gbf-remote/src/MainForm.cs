using System;
using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    /// <summary>設定画面。白・グレー基調で、色は意味を持たせる所（主ボタン）にだけ使う。</summary>
    class MainForm : Form
    {
        static readonly Color Ink = Color.FromArgb(51, 51, 51);
        static readonly Color Sub = Color.FromArgb(119, 119, 119);
        static readonly Color Line = Color.FromArgb(204, 204, 204);

        readonly Settings settings;
        Server server;

        Label status;
        TextBox txtToken;
        TextBox txtUrl;
        Label lblIpNote;
        ListView list;
        Label lblCapture;
        TextBox logBox;

        public MainForm()
        {
            settings = Settings.Load();
            BuildUi();
            Load += OnFormLoad;
            FormClosed += delegate { if (server != null) server.Stop(); };
        }

        // ---- 画面の組み立て ----

        Button MakeButton(string text, int x, int y, int w, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 30);
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            if (primary)
            {
                b.BackColor = Ink;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Ink;
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = Ink;
                b.FlatAppearance.BorderColor = Line;
            }
            Controls.Add(b);
            return b;
        }

        Label MakeLabel(string text, int x, int y, int w, bool heading)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, w, heading ? 24 : 20);
            l.ForeColor = heading ? Ink : Sub;
            if (heading) l.Font = new Font(Font, FontStyle.Bold);
            Controls.Add(l);
            return l;
        }

        TextBox MakeReadOnlyBox(int x, int y, int w)
        {
            TextBox t = new TextBox();
            t.SetBounds(x, y, w, 26);
            t.ReadOnly = true;
            t.BackColor = Color.FromArgb(245, 245, 245);
            t.ForeColor = Ink;
            t.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(t);
            return t;
        }

        void BuildUi()
        {
            Text = "Watch リモコン（手動操作用）";
            Font = new Font("Yu Gothic UI", 9.5f);
            BackColor = Color.White;
            ForeColor = Ink;
            ClientSize = new Size(720, 680);
            MinimumSize = new Size(740, 720);
            StartPosition = FormStartPosition.CenterScreen;

            status = MakeLabel("", 16, 12, 688, true);

            MakeLabel("接続", 16, 44, 200, true);
            MakeLabel("合言葉", 16, 72, 90, false);
            txtToken = MakeReadOnlyBox(110, 68, 330);
            Button copyToken = MakeButton("コピー", 450, 66, 80, false);
            Button regen = MakeButton("再生成", 540, 66, 80, false);
            copyToken.Click += delegate { Clipboard.SetText(settings.Token); Log("合言葉をコピーしました"); };
            regen.Click += OnRegenerate;

            MakeLabel("操作ページ", 16, 108, 90, false);
            txtUrl = MakeReadOnlyBox(110, 104, 420);
            Button copyUrl = MakeButton("コピー", 540, 102, 80, false);
            copyUrl.Click += delegate { Clipboard.SetText(txtUrl.Text); Log("操作ページのURLをコピーしました"); };
            lblIpNote = MakeLabel("", 110, 134, 590, false);

            MakeLabel("ボタン", 16, 170, 200, true);
            list = new ListView();
            list.SetBounds(16, 198, 560, 160);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.Columns.Add("名前", 170);
            list.Columns.Add("ID", 100);
            list.Columns.Add("位置（画面の絶対座標）", 270);
            Controls.Add(list);

            Button pos = MakeButton("位置を指定", 590, 198, 114, true);
            Button rename = MakeButton("名前を変更", 590, 234, 114, false);
            Button add = MakeButton("追加", 590, 270, 114, false);
            Button del = MakeButton("削除", 590, 306, 114, false);
            pos.Click += OnPickPosition;
            rename.Click += OnRename;
            add.Click += OnAdd;
            del.Click += OnDelete;

            MakeLabel("ゲーム画面の範囲（スクリーンショットに使う範囲）", 16, 374, 500, true);
            lblCapture = MakeLabel("", 16, 404, 560, false);
            Button cap = MakeButton("範囲を指定", 590, 398, 114, false);
            cap.Click += OnPickCapture;

            MakeLabel("ログ", 16, 442, 200, true);
            logBox = new TextBox();
            logBox.SetBounds(16, 470, 688, 194);
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.BackColor = Color.FromArgb(245, 245, 245);
            logBox.ForeColor = Ink;
            logBox.BorderStyle = BorderStyle.FixedSingle;
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(logBox);
        }

        // ---- 起動処理 ----

        void OnFormLoad(object sender, EventArgs e)
        {
            RefreshAll();
            try
            {
                server = new Server(settings, Log);
                server.Start();
                status.Text = "待ち受け中（ポート " + settings.Port + "）　受け付けた操作は下のログに表示されます";
                Log("待ち受けを開始しました（ポート " + settings.Port + "）");
            }
            catch (Exception ex)
            {
                status.Text = "待ち受けを開始できません";
                Log("エラー: " + ex.Message + "（ポート " + settings.Port + " が使用中の可能性があります。settings.txt の port を変えてください）");
            }

            if (settings.ScreenChanged)
            {
                MessageBox.Show(this,
                    "前回と画面（モニター）の構成が変わっています。\r\n保存済みの位置や範囲がずれている可能性があるので、「位置を指定」「範囲を指定」でもう一度指定してください。",
                    "画面の構成が変わりました", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (settings.IsFirstRun) ShowFirewallGuide();
        }

        /// <summary>ファイアウォールの案内を表示するだけ。設定は勝手に変更しない。</summary>
        void ShowFirewallGuide()
        {
            string exe = Application.ExecutablePath;
            string cmd = "netsh advfirewall firewall add rule name=\"WatchRemote\" dir=in action=allow protocol=TCP localport="
                + settings.Port + " remoteip=100.64.0.0/10 program=\"" + exe + "\"";
            MessageBox.Show(this,
                "はじめに（Windows ファイアウォールについて）\r\n\r\n"
                + "起動時に「Windows セキュリティの重要な警告」が出たら、通信を「許可」してください。\r\n"
                + "警告が出ない、または iPhone から繋がらない場合は、Windows のファイアウォール設定で\r\n"
                + "このアプリ（ポート " + settings.Port + "）の受信を許可する必要があります。\r\n\r\n"
                + "管理者として開いたコマンドプロンプトで、次の1行を実行する方法もあります（Tailscale からの接続だけを許可します）。\r\n"
                + "このアプリが自動で設定を変えることはありません。\r\n\r\n"
                + cmd,
                "初回のご案内", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---- 表示の更新 ----

        void RefreshAll()
        {
            txtToken.Text = settings.Token;
            RefreshUrl();
            RefreshList();
            RefreshCapture();
        }

        void RefreshUrl()
        {
            bool tailscale;
            string ip = FindIp(out tailscale);
            txtUrl.Text = "http://" + ip + ":" + settings.Port + "/view?token=" + settings.Token;
            lblIpNote.Text = tailscale
                ? "Tailscale の IP アドレス（" + ip + "）で作りました。"
                : "Tailscale の IP が見つかりません。Tailscale をインストールしてログインし、IP を確認して <PCのIP> を置き換えてください。";
        }

        static string FindIp(out bool tailscale)
        {
            tailscale = false;
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] b = ua.Address.GetAddressBytes();
                    if (b[0] == 100 && (b[1] & 0xC0) == 0x40)
                    {
                        tailscale = true;
                        return ua.Address.ToString();
                    }
                }
            }
            return "<PCのIP>";
        }

        void RefreshList()
        {
            string selected = null;
            if (list.SelectedItems.Count > 0) selected = (string)list.SelectedItems[0].Tag;
            list.Items.Clear();
            lock (settings.Sync)
            {
                foreach (ButtonDef b in settings.Buttons)
                {
                    ListViewItem it = new ListViewItem(b.Name);
                    it.SubItems.Add(b.Id);
                    it.SubItems.Add(b.PosText());
                    it.Tag = b.Id;
                    if (b.Kind == "click" && !b.HasPos) it.ForeColor = Sub;
                    list.Items.Add(it);
                    if (b.Id == selected) it.Selected = true;
                }
            }
        }

        void RefreshCapture()
        {
            lock (settings.Sync)
            {
                lblCapture.Text = settings.HasCapture
                    ? "X " + settings.Capture.X + ", Y " + settings.Capture.Y + "　／　" + settings.Capture.Width + " × " + settings.Capture.Height
                    : "未設定（「範囲を指定」を押して、ゲーム画面をドラッグで囲んでください）";
            }
        }

        public void Log(string message)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Log), message); } catch (Exception) { }
                return;
            }
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            logBox.AppendText(logBox.TextLength == 0 ? line : "\r\n" + line);
            if (logBox.Lines.Length > 300)
            {
                string[] keep = new string[200];
                Array.Copy(logBox.Lines, logBox.Lines.Length - 200, keep, 0, 200);
                logBox.Text = string.Join("\r\n", keep);
                logBox.SelectionStart = logBox.TextLength;
                logBox.ScrollToCaret();
            }
        }

        // ---- 操作 ----

        ButtonDef Selected()
        {
            if (list.SelectedItems.Count == 0)
            {
                MessageBox.Show(this, "先に一覧からボタンを選んでください。", "ボタンが選ばれていません", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return settings.Find((string)list.SelectedItems[0].Tag);
        }

        /// <summary>オーバーレイを出して結果を受け取る。設定画面は一時的に隠す。</summary>
        PickOverlay RunOverlay(bool rectMode, string message)
        {
            WindowState prev = WindowState;
            WindowState = FormWindowState.Minimized;
            System.Threading.Thread.Sleep(250);
            PickOverlay ov = new PickOverlay(rectMode, message);
            ov.ShowDialog();
            WindowState = prev;
            Activate();
            return ov;
        }

        void OnPickPosition(object sender, EventArgs e)
        {
            ButtonDef b = Selected();
            if (b == null) return;
            if (b.Kind == "key")
            {
                MessageBox.Show(this, "「" + b.Name + "」は F5 キーを押すだけなので、位置の指定は要りません。\r\nゲーム画面の範囲が指定されていれば、その中心のウィンドウに F5 を送ります。",
                    "位置の指定は不要です", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            PickOverlay ov = RunOverlay(false, "「" + b.Name + "」にしたい場所をクリックしてください");
            if (!ov.Picked) { Log("位置の指定を中止しました"); return; }
            lock (settings.Sync)
            {
                b.X = ov.PickedPoint.X;
                b.Y = ov.PickedPoint.Y;
                b.HasPos = true;
                settings.ScreenSig = Settings.CurrentScreenSig();
            }
            settings.Save();
            RefreshList();
            Log("「" + b.Name + "」の位置を保存しました（" + b.X + ", " + b.Y + "）");
        }

        void OnPickCapture(object sender, EventArgs e)
        {
            PickOverlay ov = RunOverlay(true, "ゲーム画面の範囲をドラッグして囲んでください");
            if (!ov.Picked) { Log("範囲の指定を中止しました"); return; }
            lock (settings.Sync)
            {
                settings.Capture = ov.PickedRect;
                settings.HasCapture = true;
                settings.ScreenSig = Settings.CurrentScreenSig();
            }
            settings.Save();
            RefreshCapture();
            Log("ゲーム画面の範囲を保存しました");
        }

        void OnRename(object sender, EventArgs e)
        {
            ButtonDef b = Selected();
            if (b == null) return;
            string name = Prompt("名前を変更", "新しい名前", b.Name);
            if (name == null) return;
            lock (settings.Sync) { b.Name = name; }
            settings.Save();
            RefreshList();
        }

        void OnAdd(object sender, EventArgs e)
        {
            string name = Prompt("ボタンを追加", "ボタンの名前（例：召喚石1）", "");
            if (name == null) return;
            ButtonDef b = new ButtonDef();
            b.Id = settings.NewButtonId();
            b.Name = name;
            b.Kind = "click";
            lock (settings.Sync) { settings.Buttons.Add(b); }
            settings.Save();
            RefreshList();
            Log("ボタン「" + name + "」を追加しました。「位置を指定」で場所を決めてください");
        }

        void OnDelete(object sender, EventArgs e)
        {
            ButtonDef b = Selected();
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除しますか？", "削除の確認", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            lock (settings.Sync) { settings.Buttons.Remove(b); }
            settings.Save();
            RefreshList();
        }

        void OnRegenerate(object sender, EventArgs e)
        {
            if (MessageBox.Show(this,
                "合言葉を作り直します。iPhone のショートカットに入れている古い合言葉は使えなくなります。\r\nよろしいですか？",
                "合言葉の再生成", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            lock (settings.Sync) { settings.Token = Settings.NewToken(); }
            settings.Save();
            RefreshAll();
            Log("合言葉を作り直しました");
        }

        string Prompt(string title, string label, string initial)
        {
            using (Form f = new Form())
            {
                f.Text = title;
                f.Font = Font;
                f.ClientSize = new Size(360, 120);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.BackColor = Color.White;
                Label l = new Label();
                l.Text = label;
                l.SetBounds(12, 12, 336, 20);
                TextBox t = new TextBox();
                t.Text = initial;
                t.SetBounds(12, 38, 336, 26);
                Button ok = new Button();
                ok.Text = "OK";
                ok.SetBounds(180, 78, 80, 28);
                ok.DialogResult = DialogResult.OK;
                Button cancel = new Button();
                cancel.Text = "キャンセル";
                cancel.SetBounds(268, 78, 80, 28);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(l);
                f.Controls.Add(t);
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                if (f.ShowDialog(this) != DialogResult.OK) return null;
                string v = t.Text.Trim().Replace("|", "");
                return v.Length == 0 ? null : v;
            }
        }
    }
}
