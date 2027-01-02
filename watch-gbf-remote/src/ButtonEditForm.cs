using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // ボタンの追加・編集ダイアログ（名前・種類・キー／URL）
    public sealed class ButtonEditForm : Form
    {
        readonly RemoteButton target;
        TextBox txtName;
        ComboBox cmbKind;
        TextBox txtKey;
        TextBox txtUrl;
        CheckBox chkWatch;
        Label lblKey;
        Label lblUrl;

        public ButtonEditForm(RemoteButton b)
        {
            target = b;
            Text = "ボタンの編集";
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(480, 270);
            BackColor = Color.White;

            AddLabel("ボタン名", 16, 20);
            txtName = new TextBox(); txtName.SetBounds(110, 16, 350, 24); txtName.MaxLength = 20; txtName.Text = b.Name; Controls.Add(txtName);

            AddLabel("種類", 16, 56);
            cmbKind = new ComboBox(); cmbKind.SetBounds(110, 52, 200, 24); cmbKind.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbKind.Items.AddRange(new object[] { "クリック", "キー送信", "URLを開く" });
            cmbKind.SelectedIndex = b.Kind == RemoteButton.KindKey ? 1 : (b.Kind == RemoteButton.KindUrl ? 2 : 0);
            cmbKind.SelectedIndexChanged += delegate { UpdateVisibility(); };
            Controls.Add(cmbKind);

            lblKey = AddLabel("キー", 16, 92);
            txtKey = new TextBox(); txtKey.SetBounds(110, 88, 150, 24); txtKey.Text = b.Key; Controls.Add(txtKey);
            Label keyHint = new Label(); keyHint.SetBounds(270, 90, 200, 20); keyHint.Text = "例: F5 / Return / Space"; keyHint.ForeColor = Color.Gray; Controls.Add(keyHint);

            lblUrl = AddLabel("URL", 16, 128);
            txtUrl = new TextBox(); txtUrl.SetBounds(110, 124, 350, 24); txtUrl.Text = b.Url; Controls.Add(txtUrl);

            chkWatch = new CheckBox(); chkWatch.SetBounds(110, 160, 360, 24);
            chkWatch.Text = "押したら終了通知の監視を開始する"; chkWatch.Checked = b.StartsWatch; Controls.Add(chkWatch);

            Label note = new Label(); note.SetBounds(16, 192, 448, 36);
            note.Text = "クリックのボタンは、保存後に「位置を指定」で場所を決めます。URL は http:// か https:// で始まるものだけ使えます。";
            note.ForeColor = Color.Gray; Controls.Add(note);

            Button ok = new Button(); ok.Text = "保存"; ok.SetBounds(290, 232, 80, 28); ok.Click += OnOk; Controls.Add(ok);
            Button cancel = new Button(); cancel.Text = "キャンセル"; cancel.SetBounds(380, 232, 80, 28);
            cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            UpdateVisibility();
        }

        Label AddLabel(string text, int x, int y)
        {
            Label l = new Label(); l.Text = text; l.SetBounds(x, y + 3, 90, 20); Controls.Add(l); return l;
        }

        void UpdateVisibility()
        {
            int k = cmbKind.SelectedIndex;
            lblKey.Visible = txtKey.Visible = (k == 1);
            lblUrl.Visible = txtUrl.Visible = (k == 2);
            chkWatch.Visible = (k == 0);
        }

        void OnOk(object sender, EventArgs e)
        {
            string name = txtName.Text.Trim();
            if (name.Length == 0) { MessageBox.Show(this, "ボタン名を入力してください。", Text); return; }
            int k = cmbKind.SelectedIndex;
            if (k == 1)
            {
                Keys key;
                string kt = txtKey.Text.Trim();
                if (!Enum.TryParse<Keys>(kt, true, out key) || key == Keys.None)
                {
                    MessageBox.Show(this, "キーの名前が正しくありません。例: F5 / Return / Space", Text);
                    return;
                }
                target.Key = key.ToString();
            }
            if (k == 2)
            {
                Uri u;
                string ut = txtUrl.Text.Trim();
                if (!Uri.TryCreate(ut, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                {
                    MessageBox.Show(this, "URL は http:// か https:// で始まるものを入力してください。", Text);
                    return;
                }
                target.Url = u.AbsoluteUri;
            }
            target.Name = name;
            target.Kind = k == 1 ? RemoteButton.KindKey : (k == 2 ? RemoteButton.KindUrl : RemoteButton.KindClick);
            target.StartsWatch = (k == 0) && chkWatch.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
