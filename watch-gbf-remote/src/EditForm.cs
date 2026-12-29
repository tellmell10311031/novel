using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // ボタン名（と URL）を入力する小さなダイアログ
    public class EditForm : Form
    {
        readonly TextBox txtName = new TextBox();
        readonly TextBox txtUrl = new TextBox();
        readonly bool needUrl;

        public string ButtonName { get { return txtName.Text.Trim(); } }
        public string ButtonUrl { get { return txtUrl.Text.Trim(); } }

        public EditForm(string title, bool withUrl, string name, string url)
        {
            needUrl = withUrl;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            BackColor = Color.White;
            ClientSize = new Size(420, withUrl ? 150 : 100);

            Label l1 = new Label();
            l1.Text = "ボタンの名前";
            l1.Location = new Point(12, 14);
            l1.AutoSize = true;
            Controls.Add(l1);
            txtName.Location = new Point(12, 34);
            txtName.Width = 396;
            txtName.MaxLength = 30;
            txtName.Text = name ?? "";
            Controls.Add(txtName);

            int y = 70;
            if (withUrl)
            {
                Label l2 = new Label();
                l2.Text = "開くURL（http:// か https:// で始まるもの）";
                l2.Location = new Point(12, 64);
                l2.AutoSize = true;
                Controls.Add(l2);
                txtUrl.Location = new Point(12, 84);
                txtUrl.Width = 396;
                txtUrl.Text = url ?? "";
                Controls.Add(txtUrl);
                y = 116;
            }

            Button ok = new Button();
            ok.Text = "OK";
            ok.FlatStyle = FlatStyle.Flat;
            ok.Location = new Point(228, y);
            ok.Size = new Size(88, 28);
            ok.Click += OnOk;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.Location = new Point(322, y);
            cancel.Size = new Size(88, 28);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        void OnOk(object sender, EventArgs e)
        {
            if (ButtonName.Length == 0)
            {
                MessageBox.Show(this, "ボタンの名前を入れてください。", "入力を確認してください");
                return;
            }
            if (needUrl && !IsValidUrl(ButtonUrl))
            {
                MessageBox.Show(this, "URL は http:// か https:// で始まる形で入れてください。", "入力を確認してください");
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        public static bool IsValidUrl(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u)
                && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
        }
    }
}
