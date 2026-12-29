using System;
using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    // 設定画面。白・グレー基調。目立つ（濃い）ボタンは「位置を指定」だけ。赤は未設定・エラーだけに使う。
    public class MainForm : Form
    {
        readonly AppSettings S;
        RemoteServer server;
        TextBox tokenBox;
        Label addressLabel;
        Label regionLabel;
        ListView list;
        TextBox logBox;
        Button pickBtn;
        string lastTitle = "";

        static readonly Color Gray = Color.FromArgb(102, 102, 102);
        static readonly Color Alert = Color.FromArgb(185, 28, 28);

        public MainForm()
        {
            S = AppSettings.Load();
            bool reset = S.ResetIfScreensChanged();

            Text = "グラブル リモコン";
            Font = new Font("Meiryo UI", 9f);
            BackColor = Color.White;
            ClientSize = new Size(560, 600);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(560, 600);

            BuildUi();
            RefreshAll();
            S.Save();

            Shown += delegate
            {
                if (S.IsFirstRun) ShowFirstRunNotice();
                if (reset)
                    MessageBox.Show(this, "モニターの構成が前回と変わっていたため、ボタンの位置とゲーム画面の範囲を消しました。\nもう一度指定してください。",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                StartServer();
            };
            FormClosed += delegate { if (server != null) server.Stop(); };
        }

        void BuildUi()
        {
            int y = 12;
            addressLabel = AddLabel("", 16, y, 520);
            y += 28;

            AddLabel("合言葉", 16, y + 4, 60);
            tokenBox = new TextBox();
            tokenBox.ReadOnly = true;
            tokenBox.BackColor = Color.FromArgb(245, 245, 245);
            tokenBox.SetBounds(80, y, 280, 24);
            Controls.Add(tokenBox);
            Button copy = AddButton("コピー", 368, y - 1, 70, 26, OnCopyToken);
            Button regen = AddButton("再生成", 444, y - 1, 90, 26, OnRegenToken);
            y += 40;

            AddLabel("ボタン（Apple Watch のショートカットごとに1つ使います）", 16, y, 520);
            y += 24;
            list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.Columns.Add("名前", 200);
            list.Columns.Add("ID", 90);
            list.Columns.Add("位置", 200);
            list.SetBounds(16, y, 520, 120);
            Controls.Add(list);
            y += 128;

            pickBtn = new Button();
            pickBtn.Text = "位置を指定";
            pickBtn.SetBounds(16, y, 120, 30);
            pickBtn.FlatStyle = FlatStyle.Flat;
            pickBtn.FlatAppearance.BorderSize = 0;
            pickBtn.BackColor = Color.FromArgb(51, 51, 51);
            pickBtn.ForeColor = Color.White;
            pickBtn.Click += OnPickPoint;
            Controls.Add(pickBtn);
            AddButton("名前を変更", 144, y, 90, 30, OnRename);
            AddButton("追加", 240, y, 70, 30, OnAdd);
            AddButton("削除", 316, y, 70, 30, OnDelete);
            y += 46;

            AddLabel("ゲーム画面の範囲（スクリーンショットと /view に使います）", 16, y, 520);
            y += 24;
            regionLabel = AddLabel("", 16, y + 5, 280);
            AddButton("範囲を指定", 304, y, 110, 30, OnPickRegion);
            AddButton("確認", 422, y, 70, 30, OnPreview);
            y += 46;

            AddLabel("ログ", 16, y, 100);
            y += 22;
            logBox = new TextBox();
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.BackColor = Color.FromArgb(250, 250, 250);
            logBox.SetBounds(16, y, 520, 120);
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(logBox);
            logBox.Height = ClientSize.Height - y - 16;
        }

        Label AddLabel(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.SetBounds(x, y, w, 20);
            l.ForeColor = Color.FromArgb(51, 51, 51);
            Controls.Add(l);
            return l;
        }

        Button AddButton(string text, int x, int y, int w, int h, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(200, 200, 200);
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(51, 51, 51);
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        void AppendLog(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg + "\r\n";
            if (!IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate { logBox.AppendText(line); }));
            }
            catch (Exception) { }
        }

        void RefreshAll()
        {
            tokenBox.Text = S.Token;
            RefreshList();
            if (S.HasRegion)
            {
                regionLabel.Text = "指定済み（" + S.Region.Width + " × " + S.Region.Height + "）";
                regionLabel.ForeColor = Color.FromArgb(51, 51, 51);
            }
            else
            {
                regionLabel.Text = "未設定";
                regionLabel.ForeColor = Alert;
            }
        }

        void RefreshList()
        {
            string selId = null;
            RemoteButton cur = Selected();
            if (cur != null) selId = cur.Id;
            list.Items.Clear();
            foreach (RemoteButton b in S.Buttons)
            {
                ListViewItem it = new ListViewItem(b.Name);
                it.SubItems.Add(b.Id);
                string pos;
                if (b.IsKey) pos = "F5 キー";
                else if (b.HasPos) pos = b.X + ", " + b.Y;
                else pos = "未設定";
                it.SubItems.Add(pos);
                if (!b.IsKey && !b.HasPos) it.SubItems[2].ForeColor = Alert;
                it.Tag = b;
                list.Items.Add(it);
                if (b.Id == selId) it.Selected = true;
            }
        }

        RemoteButton Selected()
        {
            if (list.SelectedItems.Count == 0) return null;
            return (RemoteButton)list.SelectedItems[0].Tag;
        }

        // ---- サーバー ----

        void StartServer()
        {
            try
            {
                server = new RemoteServer(S, AppendLog);
                server.Start();
                string ip = GuessTailscaleIp();
                addressLabel.Text = "待ち受け中: http://" + (ip != null ? ip : "<PCのTailscale IP>") + ":" + S.Port + "/view?token=…";
                addressLabel.ForeColor = Color.FromArgb(51, 51, 51);
                AppendLog("起動しました（ポート " + S.Port + "）");
            }
            catch (Exception ex)
            {
                addressLabel.Text = "起動できません: ポート " + S.Port + " が使えません";
                addressLabel.ForeColor = Alert;
                AppendLog("エラー: " + ex.Message);
            }
        }

        static string GuessTailscaleIp()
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
            catch (Exception) { }
            return null;
        }

        void ShowFirstRunNotice()
        {
            MessageBox.Show(this,
                "初めての起動です。\n\n" +
                "Windows ファイアウォールの確認画面が出たら、「プライベート ネットワーク」を許可してください。" +
                "出ない場合や、スマホから繋がらない場合は、Windows の設定でこのアプリの通信（ポート " + S.Port + "）を許可してください。\n" +
                "このアプリは Windows の設定を勝手に変更しません。\n\n" +
                "次に、「位置を指定」と「範囲を指定」を行ってください。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---- 操作 ----

        void OnCopyToken(object s, EventArgs e)
        {
            try { Clipboard.SetText(S.Token); AppendLog("合言葉をコピーしました"); }
            catch (Exception) { }
        }

        void OnRegenToken(object s, EventArgs e)
        {
            if (MessageBox.Show(this, "合言葉を作り直します。Apple Watch のショートカットも新しい合言葉に直す必要があります。よろしいですか？",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            lock (S.Sync) { S.Token = AppSettings.NewToken(); }
            S.Save();
            RefreshAll();
            AppendLog("合言葉を作り直しました");
        }

        void OnPickPoint(object s, EventArgs e)
        {
            RemoteButton b = Selected();
            if (b == null) { Info("一覧からボタンを選んでください。"); return; }
            if (b.IsKey) { Info("このボタンは F5 キーを押すだけなので、位置の指定は不要です。"); return; }
            OverlayForm ov = ShowOverlay(false, "「" + b.Name + "」にしたい場所をクリックしてください");
            if (!ov.Picked) return;
            string title = lastTitle;
            lock (S.Sync)
            {
                b.X = ov.PickedPoint.X;
                b.Y = ov.PickedPoint.Y;
                b.HasPos = true;
                if (title.Length > 0) S.Target = title;
            }
            S.Save();
            RefreshList();
            AppendLog("位置を保存: " + b.Name + "（" + b.X + ", " + b.Y + "）");
        }

        void OnPickRegion(object s, EventArgs e)
        {
            OverlayForm ov = ShowOverlay(true, "ゲーム画面の範囲をドラッグで囲んでください");
            if (!ov.Picked) return;
            lock (S.Sync)
            {
                S.Region = ov.PickedRect;
                S.HasRegion = true;
            }
            S.Save();
            RefreshAll();
            AppendLog("ゲーム画面の範囲を保存しました");
        }

        OverlayForm ShowOverlay(bool rect, string text)
        {
            Hide();
            Thread.Sleep(200);
            OverlayForm ov = new OverlayForm(rect, text);
            ov.ShowDialog();
            // 設定画面を出す前に、クリックされた場所のウィンドウ名を調べる
            lastTitle = (ov.Picked && !rect) ? Native.TitleAt(ov.PickedPoint.X, ov.PickedPoint.Y) : "";
            ov.Dispose();
            Show();
            Activate();
            return ov;
        }

        void OnPreview(object s, EventArgs e)
        {
            if (!S.HasRegion) { Info("先に「範囲を指定」を行ってください。"); return; }
            Rectangle r = S.Region;
            Hide();
            Thread.Sleep(300);
            Bitmap bmp = new Bitmap(r.Width, r.Height);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
            }
            Show();
            Form f = new Form();
            f.Text = "切り取り結果";
            f.StartPosition = FormStartPosition.CenterParent;
            f.ClientSize = new Size(Math.Min(r.Width, 800), Math.Min(r.Height, 600));
            PictureBox pb = new PictureBox();
            pb.Dock = DockStyle.Fill;
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            pb.Image = bmp;
            f.Controls.Add(pb);
            f.ShowDialog(this);
            f.Dispose();
            bmp.Dispose();
        }

        void OnRename(object s, EventArgs e)
        {
            RemoteButton b = Selected();
            if (b == null) { Info("一覧からボタンを選んでください。"); return; }
            string name = Ask("新しい名前", b.Name);
            if (name == null) return;
            lock (S.Sync) { b.Name = name; }
            S.Save();
            RefreshList();
        }

        void OnAdd(object s, EventArgs e)
        {
            string name = Ask("ボタンの名前", "");
            if (name == null) return;
            S.AddButton(name);
            S.Save();
            RefreshList();
        }

        void OnDelete(object s, EventArgs e)
        {
            RemoteButton b = Selected();
            if (b == null) { Info("一覧からボタンを選んでください。"); return; }
            if (b.Id == "fullauto" || b.Id == "next" || b.Id == "reload") { Info("標準のボタンは削除できません。"); return; }
            lock (S.Sync) { S.Buttons.Remove(b); }
            S.Save();
            RefreshList();
        }

        void Info(string msg)
        {
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // 小さな入力ダイアログ。取り消しや空欄のときは null
        string Ask(string label, string initial)
        {
            Form f = new Form();
            f.Text = Text;
            f.Font = Font;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.ShowInTaskbar = false;
            f.ClientSize = new Size(320, 100);
            Label l = new Label();
            l.Text = label;
            l.SetBounds(12, 12, 296, 20);
            TextBox t = new TextBox();
            t.Text = initial;
            t.SetBounds(12, 36, 296, 24);
            Button ok = new Button();
            ok.Text = "OK";
            ok.DialogResult = DialogResult.OK;
            ok.SetBounds(148, 68, 76, 26);
            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(232, 68, 76, 26);
            f.Controls.Add(l);
            f.Controls.Add(t);
            f.Controls.Add(ok);
            f.Controls.Add(cancel);
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            string result = null;
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                string v = t.Text.Trim();
                if (v.Length > 0) result = v;
            }
            f.Dispose();
            return result;
        }
    }
}
