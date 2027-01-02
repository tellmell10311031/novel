using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    /// <summary>ボタンの追加・編集ダイアログ。</summary>
    public class EditForm : Form
    {
        readonly BtnDef def;
        readonly TextBox tbName = new TextBox();
        readonly ComboBox cbType = new ComboBox();
        readonly TextBox tbArg = new TextBox();
        readonly Label lblArg = new Label();
        readonly CheckBox cbWatch = new CheckBox();

        public EditForm(BtnDef d)
        {
            def = d;
            Text = "ボタンの設定";
            Font = new Font("Yu Gothic UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(460, 220);
            BackColor = Color.White;

            Label l1 = new Label();
            l1.Text = "ボタン名";
            l1.SetBounds(12, 16, 90, 20);
            tbName.SetBounds(110, 12, 330, 24);
            tbName.MaxLength = 30;
            tbName.Text = d.Name;

            Label l2 = new Label();
            l2.Text = "種類";
            l2.SetBounds(12, 52, 90, 20);
            cbType.SetBounds(110, 48, 200, 24);
            cbType.DropDownStyle = ComboBoxStyle.DropDownList;
            cbType.Items.Add("クリック（位置を指定）");
            cbType.Items.Add("キー送信");
            cbType.Items.Add("URLを開く");
            cbType.SelectedIndex = d.Type == "key" ? 1 : (d.Type == "url" ? 2 : 0);
            cbType.SelectedIndexChanged += delegate { UpdateArg(); };

            lblArg.SetBounds(12, 88, 96, 36);
            tbArg.SetBounds(110, 84, 330, 24);
            tbArg.Text = d.Arg;

            cbWatch.Text = "押したら終了通知の監視を始める";
            cbWatch.SetBounds(110, 120, 330, 24);
            cbWatch.Checked = d.Watch;

            Button ok = new Button();
            ok.Text = "OK";
            ok.SetBounds(270, 170, 80, 30);
            ok.FlatStyle = FlatStyle.Flat;
            ok.BackColor = Color.White;
            ok.Click += OnOk;
            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.SetBounds(360, 170, 80, 30);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Color.White;
            cancel.DialogResult = DialogResult.Cancel;

            Controls.AddRange(new Control[] { l1, tbName, l2, cbType, lblArg, tbArg, cbWatch, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            UpdateArg();
        }

        void UpdateArg()
        {
            int i = cbType.SelectedIndex;
            tbArg.Enabled = (i != 0);
            if (i == 1) lblArg.Text = "キー（例: F5 / Enter / Ctrl+R）";
            else if (i == 2) lblArg.Text = "URL（http:// か https://）";
            else lblArg.Text = "クリック位置は一覧の「位置を指定」で決めます";
        }

        void OnOk(object sender, EventArgs e)
        {
            string name = tbName.Text.Trim();
            if (name.Length == 0) { MessageBox.Show("ボタン名を入れてください。"); return; }
            int i = cbType.SelectedIndex;
            string arg = tbArg.Text.Trim();
            if (i == 1)
            {
                byte vk;
                if (!Native.ParseKey(arg, new List<byte>(), out vk))
                {
                    MessageBox.Show("キーの指定が正しくありません。例: F5 / Enter / Ctrl+R");
                    return;
                }
            }
            else if (i == 2)
            {
                if (!Core.ValidUrl(arg))
                {
                    MessageBox.Show("URL は http:// か https:// から始まる形で入れてください。");
                    return;
                }
            }
            def.Name = name;
            def.Type = (i == 1) ? "key" : (i == 2 ? "url" : "click");
            def.Arg = (i == 0) ? "" : arg;
            def.Watch = cbWatch.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
