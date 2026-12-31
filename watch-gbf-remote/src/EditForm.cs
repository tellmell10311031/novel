using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // ボタン名（と URL）を入力する小さなダイアログ
    public class EditForm : Form
    {
        private readonly TextBox nameBox;
        private readonly TextBox urlBox;
        private readonly bool needUrl;

        public string ResultName = "";
        public string ResultUrl = "";

        public EditForm(string title, string name, string url, bool needUrl)
        {
            this.needUrl = needUrl;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Yu Gothic UI", 9f);
            BackColor = Color.White;
            ClientSize = new Size(440, needUrl ? 150 : 100);

            Label l1 = new Label();
            l1.Text = "ボタン名";
            l1.Location = new Point(14, 18);
            l1.AutoSize = true;
            Controls.Add(l1);

            nameBox = new TextBox();
            nameBox.Location = new Point(80, 14);
            nameBox.Size = new Size(346, 23);
            nameBox.MaxLength = 20;
            nameBox.Text = name;
            Controls.Add(nameBox);

            int y = 56;
            urlBox = new TextBox();
            if (needUrl)
            {
                Label l2 = new Label();
                l2.Text = "URL";
                l2.Location = new Point(14, 52);
                l2.AutoSize = true;
                Controls.Add(l2);

                urlBox.Location = new Point(80, 48);
                urlBox.Size = new Size(346, 23);
                urlBox.Text = url;
                Controls.Add(urlBox);

                Label hint = new Label();
                hint.Text = "http:// または https:// で始まるURL";
                hint.ForeColor = Color.Gray;
                hint.Location = new Point(80, 76);
                hint.AutoSize = true;
                Controls.Add(hint);
                y = 106;
            }

            Button ok = new Button();
            ok.Text = "OK";
            ok.Location = new Point(264, y);
            ok.Size = new Size(76, 28);
            ok.FlatStyle = FlatStyle.System;
            ok.Click += OnOk;
            Controls.Add(ok);
            AcceptButton = ok;

            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.Location = new Point(350, y);
            cancel.Size = new Size(76, 28);
            cancel.FlatStyle = FlatStyle.System;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        private void OnOk(object sender, EventArgs e)
        {
            string name = nameBox.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(this, "ボタン名を入力してください。", Text);
                return;
            }
            string url = "";
            if (needUrl)
            {
                url = urlBox.Text.Trim();
                if (!IsValidUrl(url))
                {
                    MessageBox.Show(this, "URL は http:// または https:// で始まる形で入力してください。", Text);
                    return;
                }
            }
            ResultName = name;
            ResultUrl = url;
            DialogResult = DialogResult.OK;
        }

        public static bool IsValidUrl(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            return u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps;
        }
    }
}
