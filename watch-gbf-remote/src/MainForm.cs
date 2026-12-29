using System;
using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;

namespace GbfRemote
{
    // 設定画面。白・グレー基調。主ボタンは「位置を指定」だけ。赤は未設定・エラーにだけ使う。
    public class MainForm : Form
    {
        static readonly Color Gray = Color.FromArgb(96, 96, 96);
        static readonly Color Red = Color.FromArgb(176, 0, 32);

        readonly AppSettings settings;
        readonly RemoteServer server;

        readonly TextBox txtToken = new TextBox();
        readonly TextBox txtUrl = new TextBox();
        readonly Label lblStatus = new Label();
        readonly Label lblRegion = new Label();
        readonly ListView list = new ListView();
        readonly TextBox txtLog = new TextBox();

        public MainForm()
        {
            settings = AppSettings.Load();
            server = new RemoteServer(settings, AppendLog);

            Text = "Watch リモコン（GBF）";
            Font = SystemFonts.MessageBoxFont;
            BackColor = Color.White;
            ClientSize = new Size(720, 640);
            MinimumSize = new Size(640, 560);
            StartPosition = FormStartPosition.CenterScreen;

            BuildControls();
            RefreshAll();
        }

        static Button MakeButton(string text, int x, int y, int w, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 28);
            b.FlatStyle = FlatStyle.Flat;
            if (primary)
            {
                b.BackColor = Color.FromArgb(64, 64, 64);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Color.FromArgb(64, 64, 64);
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = Color.FromArgb(40, 40, 40);
                b.FlatAppearance.BorderColor = Color.FromArgb(180, 180, 180);
            }
            return b;
        }

        static Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.AutoSize = true;
            l.ForeColor = Gray;
            return l;
        }

        void BuildControls()
        {
            Controls.Add(MakeLabel("合言葉", 12, 16));
            txtToken.Location = new Point(70, 12);
            txtToken.Width = 380;
            txtToken.ReadOnly = true;
            txtToken.BackColor = Color.FromArgb(245, 245, 245);
            txtToken.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtToken);
            Button copyToken = MakeButton("コピー", 460, 10, 80, false);
            copyToken.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            copyToken.Click += delegate { CopyText(txtToken.Text, "合言葉"); };
            Controls.Add(copyToken);
            Button regen = MakeButton("再生成", 546, 10, 80, false);
            regen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            regen.Click += OnRegenerate;
            Controls.Add(regen);

            Controls.Add(MakeLabel("操作ページ", 12, 50));
            txtUrl.Location = new Point(90, 46);
            txtUrl.Width = 450;
            txtUrl.ReadOnly = true;
            txtUrl.BackColor = Color.FromArgb(245, 245, 245);
            txtUrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtUrl);
            Button copyUrl = MakeButton("コピー", 546, 44, 80, false);
            copyUrl.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            copyUrl.Click += delegate { CopyText(txtUrl.Text, "操作ページのURL"); };
            Controls.Add(copyUrl);

            lblStatus.Location = new Point(12, 80);
            lblStatus.AutoSize = true;
            lblStatus.ForeColor = Gray;
            Controls.Add(lblStatus);

            Controls.Add(MakeLabel("ボタン", 12, 112));
            list.Location = new Point(12, 134);
            list.Size = new Size(580, 170);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BackColor = Color.White;
            list.Columns.Add("名前", 170);
            list.Columns.Add("種類", 110);
            list.Columns.Add("設定", 280);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            list.DoubleClick += delegate { OnEdit(null, EventArgs.Empty); };
            Controls.Add(list);

            Button pos = MakeButton("位置を指定", 604, 134, 104, true);
            pos.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            pos.Click += OnPickPosition;
            Controls.Add(pos);
            Button add = MakeButton("ボタンを追加", 604, 168, 104, false);
            add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            add.Click += OnAddClick;
            Controls.Add(add);
            Button addUrl = MakeButton("URLボタンを追加", 604, 202, 104, false);
            addUrl.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addUrl.Click += OnAddUrl;
            Controls.Add(addUrl);
            Button edit = MakeButton("編集", 604, 236, 104, false);
            edit.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            edit.Click += OnEdit;
            Controls.Add(edit);
            Button del = MakeButton("削除", 604, 270, 104, false);
            del.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            del.Click += OnDelete;
            Controls.Add(del);

            Controls.Add(MakeLabel("ゲーム画面の範囲（スクリーンショットで返す部分）", 12, 318));
            lblRegion.Location = new Point(12, 342);
            lblRegion.AutoSize = true;
            Controls.Add(lblRegion);
            Button pickRegion = MakeButton("範囲を指定", 360, 336, 104, false);
            pickRegion.Click += OnPickRegion;
            Controls.Add(pickRegion);
            Button preview = MakeButton("確認", 470, 336, 80, false);
            preview.Click += OnPreview;
            Controls.Add(preview);

            Controls.Add(MakeLabel("ログ", 12, 380));
            txtLog.Location = new Point(12, 402);
            txtLog.Size = new Size(696, 226);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(250, 250, 250);
            txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtLog);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                server.Start();
                AppendLog("起動しました（ポート " + settings.Port + "）");
            }
            catch (SocketException)
            {
                lblStatus.Text = "ポート " + settings.Port + " を使えません。別のアプリが使っている可能性があります。";
                lblStatus.ForeColor = Red;
                MessageBox.Show(this,
                    "ポート " + settings.Port + " を開始できませんでした。\n別のアプリが使っているか、すでにこのアプリが起動しています。",
                    "起動できません", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (settings.MonitorChanged)
            {
                MessageBox.Show(this,
                    "前回とモニターの構成が変わっていたため、クリック位置とゲーム画面の範囲をリセットしました。\n「位置を指定」「範囲を指定」でもう一度指定してください。",
                    "指定し直してください", MessageBoxButtons.OK, MessageBoxIcon.Information);
                settings.MonitorChanged = false;
            }
            if (!settings.FirewallShown)
            {
                MessageBox.Show(this,
                    "初めて起動しました。\n\nWindows のファイアウォールの確認が出たら、「プライベート ネットワーク」で許可してください。"
                    + "\n出ない場合は何もしなくて大丈夫です。このアプリは Windows の設定を勝手に変えません。"
                    + "\n\n外出先からは Tailscale 経由でつなぎます。インターネットには公開しないでください。",
                    "初回のご案内", MessageBoxButtons.OK, MessageBoxIcon.Information);
                settings.FirewallShown = true;
                settings.Save();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            server.Stop();
            base.OnFormClosed(e);
        }

        // ---- 表示の更新 ----

        public void AppendLog(string message)
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(AppendLog), message); }
                catch (InvalidOperationException) { }
                return;
            }
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message + "\r\n";
            if (txtLog.TextLength > 20000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 10000);
            txtLog.AppendText(line);
        }

        string FindTailscaleIp()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = ua.Address.GetAddressBytes();
                        if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return ua.Address.ToString();
                    }
                }
            }
            catch (NetworkInformationException) { }
            return null;
        }

        void RefreshAll()
        {
            string tsIp = FindTailscaleIp();
            lock (settings.Sync)
            {
                txtToken.Text = settings.Token;
                txtUrl.Text = "http://" + (tsIp ?? "<PCのTailscale IP>") + ":" + settings.Port + "/view?token=" + settings.Token;

                int sel = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;
                list.Items.Clear();
                foreach (ButtonDef b in settings.Buttons)
                {
                    string kind;
                    string info;
                    bool bad = false;
                    if (b.Kind == ButtonDef.KindUrl)
                    {
                        kind = "URLを開く";
                        info = b.Url;
                    }
                    else if (b.Kind == ButtonDef.KindKey)
                    {
                        kind = "F5キー";
                        bad = !settings.HasRegion;
                        info = bad ? "ゲーム画面の範囲が未設定" : "ゲーム画面にF5を送る";
                    }
                    else
                    {
                        kind = "クリック";
                        bad = !b.HasPos;
                        info = b.HasPos ? "位置 (" + b.X + ", " + b.Y + ")" : "未設定";
                    }
                    ListViewItem it = new ListViewItem(b.Name);
                    it.SubItems.Add(kind);
                    it.SubItems.Add(info);
                    it.Tag = b.Id;
                    if (bad) it.ForeColor = Red;
                    list.Items.Add(it);
                }
                if (sel >= 0 && sel < list.Items.Count) list.Items[sel].Selected = true;

                if (settings.HasRegion)
                {
                    Rectangle r = settings.Region;
                    lblRegion.Text = "指定済み：左上 (" + r.X + ", " + r.Y + ")　大きさ " + r.Width + " × " + r.Height;
                    lblRegion.ForeColor = Gray;
                }
                else
                {
                    lblRegion.Text = "未設定";
                    lblRegion.ForeColor = Red;
                }
                lblStatus.Text = "待ち受けポート " + settings.Port + "　／　Tailscale 経由の接続だけ受け付けます"
                    + (settings.AllowLan ? "（同じLANも許可中）" : "");
                lblStatus.ForeColor = Gray;
            }
        }

        string SelectedId()
        {
            if (list.SelectedItems.Count == 0) return null;
            return (string)list.SelectedItems[0].Tag;
        }

        ButtonDef FindById(string id)
        {
            foreach (ButtonDef b in settings.Buttons)
            {
                if (b.Id == id) return b;
            }
            return null;
        }

        void CopyText(string text, string what)
        {
            try
            {
                Clipboard.SetText(text);
                AppendLog(what + "をコピーしました");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "コピーできませんでした。もう一度お試しください。");
            }
        }

        // ---- ボタンの操作 ----

        void OnRegenerate(object sender, EventArgs e)
        {
            if (MessageBox.Show(this,
                "合言葉を作り直します。\niPhone のショートカットに入れた合言葉は、すべて入れ直しが必要になります。\nよろしいですか？",
                "合言葉の再生成", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            lock (settings.Sync) { settings.Token = AppSettings.MakeToken(); }
            settings.Save();
            RefreshAll();
            AppendLog("合言葉を作り直しました");
        }

        void OnAddClick(object sender, EventArgs e)
        {
            using (EditForm f = new EditForm("ボタンを追加", false, "", ""))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                ButtonDef b = new ButtonDef();
                b.Id = AppSettings.NewButtonId();
                b.Name = f.ButtonName;
                b.Kind = ButtonDef.KindClick;
                b.Url = "";
                lock (settings.Sync) { settings.Buttons.Add(b); }
            }
            settings.Save();
            RefreshAll();
            AppendLog("ボタンを追加しました。「位置を指定」でクリックする場所を決めてください");
        }

        void OnAddUrl(object sender, EventArgs e)
        {
            using (EditForm f = new EditForm("URLを開くボタンを追加", true, "", "https://"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                ButtonDef b = new ButtonDef();
                b.Id = AppSettings.NewButtonId();
                b.Name = f.ButtonName;
                b.Kind = ButtonDef.KindUrl;
                b.Url = f.ButtonUrl;
                lock (settings.Sync) { settings.Buttons.Add(b); }
            }
            settings.Save();
            RefreshAll();
            AppendLog("URLボタンを追加しました");
        }

        void OnEdit(object sender, EventArgs e)
        {
            string id = SelectedId();
            if (id == null)
            {
                MessageBox.Show(this, "編集するボタンを一覧から選んでください。");
                return;
            }
            ButtonDef b = FindById(id);
            if (b == null) return;
            bool isUrl = b.Kind == ButtonDef.KindUrl;
            using (EditForm f = new EditForm("ボタンを編集", isUrl, b.Name, b.Url))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                lock (settings.Sync)
                {
                    b.Name = f.ButtonName;
                    if (isUrl) b.Url = f.ButtonUrl;
                }
            }
            settings.Save();
            RefreshAll();
        }

        void OnDelete(object sender, EventArgs e)
        {
            string id = SelectedId();
            if (id == null)
            {
                MessageBox.Show(this, "削除するボタンを一覧から選んでください。");
                return;
            }
            ButtonDef b = FindById(id);
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除します。よろしいですか？", "ボタンの削除",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            lock (settings.Sync) { settings.Buttons.Remove(b); }
            settings.Save();
            RefreshAll();
        }

        // ---- 位置と範囲の指定 ----

        void OnPickPosition(object sender, EventArgs e)
        {
            string id = SelectedId();
            ButtonDef b = id == null ? null : FindById(id);
            if (b == null)
            {
                MessageBox.Show(this, "位置を決めるボタンを一覧から選んでください。");
                return;
            }
            if (b.Kind != ButtonDef.KindClick)
            {
                MessageBox.Show(this, "このボタンはクリック位置を使いません。\n（F5 は指定したゲーム画面へ送られ、URLボタンは既定のブラウザで開きます）");
                return;
            }
            Point p;
            using (OverlayForm ov = new OverlayForm(false, "「" + b.Name + "」の位置：クリックしたい場所を1回クリック"))
            {
                if (ov.ShowDialog(this) != DialogResult.OK) return;
                p = ov.ResultPoint;
            }
            lock (settings.Sync)
            {
                b.X = p.X;
                b.Y = p.Y;
                b.HasPos = true;
            }
            settings.Save();
            RefreshAll();
            AppendLog("「" + b.Name + "」の位置を保存しました (" + p.X + ", " + p.Y + ")");
        }

        void OnPickRegion(object sender, EventArgs e)
        {
            Rectangle r;
            using (OverlayForm ov = new OverlayForm(true, "ゲーム画面の範囲：左上から右下までドラッグ"))
            {
                if (ov.ShowDialog(this) != DialogResult.OK) return;
                r = ov.ResultRect;
            }
            if (r.Width < 20 || r.Height < 20)
            {
                MessageBox.Show(this, "範囲が小さすぎます。もう一度ドラッグして指定してください。");
                return;
            }
            lock (settings.Sync)
            {
                settings.Region = r;
                settings.HasRegion = true;
            }
            settings.Save();
            RefreshAll();
            AppendLog("ゲーム画面の範囲を保存しました");
        }

        void OnPreview(object sender, EventArgs e)
        {
            Rectangle r;
            bool has;
            lock (settings.Sync)
            {
                has = settings.HasRegion;
                r = settings.Region;
            }
            if (!has)
            {
                MessageBox.Show(this, "先に「範囲を指定」を押してください。");
                return;
            }
            // 自分の画面が写り込まないよう、取得の間だけ隠す
            Hide();
            System.Threading.Thread.Sleep(300);
            Bitmap bmp;
            try { bmp = Native.Capture(r); }
            finally { Show(); }

            using (Form f = new Form())
            using (bmp)
            {
                f.Text = "取得結果（これがスクリーンショットになります）";
                f.StartPosition = FormStartPosition.CenterParent;
                f.BackColor = Color.White;
                f.ClientSize = new Size(Math.Min(bmp.Width, 900), Math.Min(bmp.Height, 650));
                PictureBox pb = new PictureBox();
                pb.Dock = DockStyle.Fill;
                pb.SizeMode = PictureBoxSizeMode.Zoom;
                pb.Image = bmp;
                f.Controls.Add(pb);
                f.ShowDialog(this);
            }
        }
    }
}
