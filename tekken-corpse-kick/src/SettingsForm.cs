using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    public class SettingsForm : Form
    {
        readonly AppSettings st;
        TextBox txtUrl, txtKey;
        NumericUpDown numX, numY, numW, numH, numInterval, numCooldown;

        public SettingsForm(AppSettings settings)
        {
            st = settings;
            this.SuspendLayout();
            this.Text = "設定";
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = SystemFonts.MessageBoxFont;

            GroupBox gShare = new GroupBox();
            gShare.Text = "共有先（Googleスプレッドシート）";
            gShare.SetBounds(12, 10, 456, 110);
            Label l1 = Ui.MkLabel("共有先URL", 12, 25, 90, 20);
            txtUrl = new TextBox();
            txtUrl.SetBounds(106, 22, 336, 23);
            txtUrl.Text = st.ShareUrl;
            Label l2 = Ui.MkLabel("共有キー", 12, 55, 90, 20);
            txtKey = new TextBox();
            txtKey.SetBounds(106, 52, 336, 23);
            txtKey.UseSystemPasswordChar = true;
            txtKey.Text = st.ShareKey;
            Label l3 = Ui.MkLabel("空欄のときは、このパソコンだけに記録します。", 12, 82, 430, 20);
            gShare.Controls.AddRange(new Control[] { l1, txtUrl, l2, txtKey, l3 });

            GroupBox gReg = new GroupBox();
            gReg.Text = "相手IDの読み取り範囲（画面全体に対する % ）";
            gReg.SetBounds(12, 130, 456, 150);
            numX = Ui.Num(0, 100, 1, 1, st.RegionX);
            numY = Ui.Num(0, 100, 1, 1, st.RegionY);
            numW = Ui.Num(1, 100, 1, 1, st.RegionW);
            numH = Ui.Num(1, 100, 1, 1, st.RegionH);
            Label lx = Ui.MkLabel("左から", 12, 27, 50, 20);
            numX.SetBounds(64, 24, 70, 23);
            Label ly = Ui.MkLabel("上から", 150, 27, 50, 20);
            numY.SetBounds(202, 24, 70, 23);
            Label lw = Ui.MkLabel("幅", 288, 27, 30, 20);
            numW.SetBounds(320, 24, 70, 23);
            Label lh = Ui.MkLabel("高さ", 12, 57, 50, 20);
            numH.SetBounds(64, 54, 70, 23);

            Button btnDrag = new Button();
            btnDrag.Text = "範囲をドラッグで指定";
            btnDrag.SetBounds(12, 88, 200, 50);
            btnDrag.Click += OnDragRegion;
            Button btnTest = new Button();
            btnTest.Text = "範囲を確認（読み取りテスト）";
            btnTest.SetBounds(224, 88, 218, 50);
            btnTest.Click += OnTestRegion;
            gReg.Controls.AddRange(new Control[] { lx, numX, ly, numY, lw, numW, lh, numH, btnDrag, btnTest });

            GroupBox gOther = new GroupBox();
            gOther.Text = "そのほか";
            gOther.SetBounds(12, 290, 456, 84);
            Label l4 = Ui.MkLabel("自動読み取りの間隔（秒）", 12, 25, 180, 20);
            numInterval = Ui.Num(1, 60, 0, 1, st.AutoIntervalSec);
            numInterval.SetBounds(196, 22, 70, 23);
            Label l5 = Ui.MkLabel("同じ相手への記録制限（秒）", 12, 54, 180, 20);
            numCooldown = Ui.Num(0, 3600, 0, 10, st.CooldownSec);
            numCooldown.SetBounds(196, 51, 70, 23);
            gOther.Controls.AddRange(new Control[] { l4, numInterval, l5, numCooldown });

            Button btnConn = new Button();
            btnConn.Text = "共有先の接続テスト";
            btnConn.SetBounds(12, 384, 180, 34);
            btnConn.Click += OnConnTest;

            Button btnOk = new Button();
            btnOk.Text = "保存";
            btnOk.SetBounds(278, 384, 90, 34);
            btnOk.Click += OnOk;
            Button btnCancel = new Button();
            btnCancel.Text = "キャンセル";
            btnCancel.SetBounds(378, 384, 90, 34);
            btnCancel.DialogResult = DialogResult.Cancel;

            this.Controls.AddRange(new Control[] { gShare, gReg, gOther, btnConn, btnOk, btnCancel });
            this.CancelButton = btnCancel;
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(480, 430);
            this.ResumeLayout(false);
        }

        // 画面上の値を一時的な設定にコピーする
        AppSettings Snapshot()
        {
            AppSettings t = new AppSettings();
            t.RegionX = (double)numX.Value;
            t.RegionY = (double)numY.Value;
            t.RegionW = (double)numW.Value;
            t.RegionH = (double)numH.Value;
            return t;
        }

        void OnDragRegion(object sender, EventArgs e)
        {
            Form owner = this.Owner;
            this.Hide();
            if (owner != null) owner.Hide();
            Application.DoEvents();
            Thread.Sleep(300); // ウィンドウが消えるのを待つ
            Rectangle sel = Rectangle.Empty;
            try
            {
                using (RegionSelectorForm f = new RegionSelectorForm())
                {
                    if (f.ShowDialog() == DialogResult.OK) sel = f.Selected;
                }
            }
            finally
            {
                if (owner != null) owner.Show();
                this.Show();
                this.Activate();
            }
            if (sel.IsEmpty) return;

            Rectangle scr = Screen.PrimaryScreen.Bounds;
            double x = (sel.X - scr.X) * 100.0 / scr.Width;
            double y = (sel.Y - scr.Y) * 100.0 / scr.Height;
            double w = sel.Width * 100.0 / scr.Width;
            double h = sel.Height * 100.0 / scr.Height;
            numX.Value = Ui.Clamp(x, numX);
            numY.Value = Ui.Clamp(y, numY);
            numW.Value = Ui.Clamp(w, numW);
            numH.Value = Ui.Clamp(h, numH);
            // 「保存」を待たず、範囲だけはすぐ保存する
            st.RegionX = (double)numX.Value;
            st.RegionY = (double)numY.Value;
            st.RegionW = (double)numW.Value;
            st.RegionH = (double)numH.Value;
            st.Save();
        }

        void OnTestRegion(object sender, EventArgs e)
        {
            AppSettings t = Snapshot();
            Bitmap bmp = null;
            string err = null;
            string text = null;
            Cursor old = this.Cursor;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                bmp = OcrReader.Capture(t);
                text = OcrReader.Recognize(bmp, out err);
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }
            finally
            {
                this.Cursor = old;
            }

            using (Form f = new Form())
            {
                f.Text = "範囲の確認";
                f.StartPosition = FormStartPosition.CenterParent;
                f.Font = SystemFonts.MessageBoxFont;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                PictureBox pb = new PictureBox();
                pb.SizeMode = PictureBoxSizeMode.Zoom;
                pb.BorderStyle = BorderStyle.FixedSingle;
                pb.SetBounds(12, 12, 460, 120);
                pb.Image = bmp;
                Label lbl = new Label();
                lbl.SetBounds(12, 140, 460, 90);
                if (err != null)
                {
                    lbl.Text = "読み取りに失敗しました：\r\n" + err;
                }
                else
                {
                    string id = OcrReader.ExtractId(text);
                    lbl.Text = "読み取り結果（ID）： " + (id.Length > 0 ? id : "（文字が見つかりませんでした）")
                        + "\r\n\r\n上の画像にIDがはっきり写っていない場合は、範囲を調整してください。";
                }
                Button ok = new Button();
                ok.Text = "閉じる";
                ok.SetBounds(382, 236, 90, 30);
                ok.DialogResult = DialogResult.OK;
                f.Controls.AddRange(new Control[] { pb, lbl, ok });
                f.AcceptButton = ok;
                f.AutoScaleDimensions = new SizeF(96F, 96F);
                f.AutoScaleMode = AutoScaleMode.Dpi;
                f.ClientSize = new Size(484, 280);
                f.ShowDialog(this);
            }
            if (bmp != null) bmp.Dispose();
        }

        void OnConnTest(object sender, EventArgs e)
        {
            string url = txtUrl.Text.Trim();
            string key = txtKey.Text.Trim();
            if (url.Length == 0)
            {
                MessageBox.Show(this, "共有先URLが空です。空欄のときは、このパソコンだけに記録します。", "接続テスト");
                return;
            }
            Cursor old = this.Cursor;
            this.Cursor = Cursors.WaitCursor;
            int g, k;
            string err;
            bool ok;
            try
            {
                ok = Sharer.Summary(url, key, "接続テスト", out g, out k, out err);
            }
            finally
            {
                this.Cursor = old;
            }
            if (ok) MessageBox.Show(this, "共有先に接続できました。", "接続テスト");
            else MessageBox.Show(this, "接続できませんでした：\r\n" + err, "接続テスト");
        }

        void OnOk(object sender, EventArgs e)
        {
            st.ShareUrl = txtUrl.Text.Trim();
            st.ShareKey = txtKey.Text.Trim();
            st.RegionX = (double)numX.Value;
            st.RegionY = (double)numY.Value;
            st.RegionW = (double)numW.Value;
            st.RegionH = (double)numH.Value;
            st.AutoIntervalSec = (int)numInterval.Value;
            st.CooldownSec = (int)numCooldown.Value;
            st.Save();
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }

    /// <summary>画面部品を作る小さな道具。</summary>
    public static class Ui
    {
        public static Label MkLabel(string text, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, w, h);
            return l;
        }

        public static NumericUpDown Num(decimal min, decimal max, int decimals, decimal step, double value)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.DecimalPlaces = decimals;
            n.Increment = step;
            decimal v = (decimal)value;
            if (v < min) v = min;
            if (v > max) v = max;
            n.Value = v;
            return n;
        }

        public static decimal Clamp(double v, NumericUpDown n)
        {
            decimal d = (decimal)Math.Round(v, 1);
            if (d < n.Minimum) d = n.Minimum;
            if (d > n.Maximum) d = n.Maximum;
            return d;
        }
    }
}
