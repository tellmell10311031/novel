// 設定の読み書き、ログ、モニター選び、設定画面。C# 5 の構文だけで書いています。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PhotoPet
{
    public static class Log
    {
        static readonly object sync = new object();

        public static string FilePath
        {
            get { return Path.Combine(AppSettings.DataDir, "log.txt"); }
        }

        public static void Write(string msg)
        {
            try
            {
                lock (sync)
                {
                    Directory.CreateDirectory(AppSettings.DataDir);
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\r\n", Encoding.UTF8);
                }
            }
            catch (Exception)
            {
            }
        }

        public static void Reset()
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                File.WriteAllText(FilePath, "", Encoding.UTF8);
            }
            catch (Exception)
            {
            }
        }
    }

    public static class Monitors
    {
        // idx 0 = 自動(メインでないモニターを優先)、1 以降 = モニター番号
        public static Screen Select(int idx)
        {
            Screen[] all = Screen.AllScreens;
            if (idx >= 1 && idx <= all.Length) return all[idx - 1];
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].Primary) return all[i];
            }
            return Screen.PrimaryScreen;
        }
    }

    public class AppSettings
    {
        public int Seconds = 30;
        public double FadeSeconds = 1.0;
        public int Monitor = 0;
        public string Folder = DefaultFolder();
        public Color Background = Color.Black;

        public static string DataDir
        {
            get
            {
                string b = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(b)) b = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(b, "desktop-photo-pet");
            }
        }

        public static string IniPath
        {
            get { return Path.Combine(DataDir, "settings.ini"); }
        }

        // OneDrive 側の「ドキュメント」ではなく、通常の Documents を既定にする
        public static string DefaultFolder()
        {
            string home = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, @"Documents\mitene-backup\mitene_photos");
        }

        public static bool Exists()
        {
            return File.Exists(IniPath);
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(IniPath)) return s;
                foreach (string raw in File.ReadAllLines(IniPath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line[0] == '#') continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    int iv;
                    double dv;
                    if (k == "seconds" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv)) s.Seconds = iv;
                    else if (k == "fadeseconds" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) s.FadeSeconds = dv;
                    else if (k == "monitor" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv)) s.Monitor = iv;
                    else if (k == "folder" && v.Length > 0) s.Folder = v;
                    else if (k == "background" && v.Length == 7 && v[0] == '#' &&
                        int.TryParse(v.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out iv))
                    {
                        s.Background = Color.FromArgb(255, (iv >> 16) & 255, (iv >> 8) & 255, iv & 255);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("設定を読めませんでした(既定値を使います): " + ex.Message);
            }
            if (s.Seconds < 1) s.Seconds = 1;
            if (s.Seconds > 3600) s.Seconds = 3600;
            if (s.FadeSeconds < 0) s.FadeSeconds = 0;
            if (s.FadeSeconds > 5) s.FadeSeconds = 5;
            if (s.Monitor < 0) s.Monitor = 0;
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(DataDir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# desktop-photo-pet の設定");
            sb.AppendLine("seconds=" + Seconds.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("fadeseconds=" + FadeSeconds.ToString("0.0", CultureInfo.InvariantCulture));
            sb.AppendLine("monitor=" + Monitor.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("folder=" + Folder);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "background=#{0:X2}{1:X2}{2:X2}", Background.R, Background.G, Background.B));
            File.WriteAllText(IniPath, sb.ToString(), new UTF8Encoding(false));
        }
    }

    public class SettingsForm : Form
    {
        readonly AppSettings st;
        NumericUpDown numSeconds;
        NumericUpDown numFade;
        ComboBox cmbMonitor;
        TextBox txtFolder;
        Panel colorPreview;
        Color bg;

        public static bool ShowSettings(AppSettings s)
        {
            using (SettingsForm f = new SettingsForm(s))
            {
                return f.ShowDialog() == DialogResult.OK;
            }
        }

        SettingsForm(AppSettings s)
        {
            st = s;
            bg = s.Background;
            Text = "写真ビューア 設定";
            Font = new Font("Meiryo UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(540, 280);

            int y = 20;
            AddLabel("写真が切り替わるまでの時間(秒)", 20, y);
            numSeconds = new NumericUpDown();
            numSeconds.Minimum = 1;
            numSeconds.Maximum = 3600;
            numSeconds.Value = Math.Max(1, Math.Min(3600, s.Seconds));
            numSeconds.SetBounds(300, y - 3, 80, 24);
            Controls.Add(numSeconds);
            AddLabel("(動画は最後まで再生します)", 390, y);

            y += 40;
            AddLabel("フェード時間(秒)", 20, y);
            numFade = new NumericUpDown();
            numFade.DecimalPlaces = 1;
            numFade.Increment = 0.1m;
            numFade.Minimum = 0;
            numFade.Maximum = 5;
            numFade.Value = (decimal)Math.Max(0.0, Math.Min(5.0, Math.Round(s.FadeSeconds, 1)));
            numFade.SetBounds(300, y - 3, 80, 24);
            Controls.Add(numFade);
            AddLabel("(白に消える/現れる時間)", 390, y);

            y += 40;
            AddLabel("表示するモニター", 20, y);
            cmbMonitor = new ComboBox();
            cmbMonitor.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbMonitor.Items.Add("自動(メインでないモニターを優先)");
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                cmbMonitor.Items.Add("モニター " + (i + 1) + " (" + all[i].Bounds.Width + "x" + all[i].Bounds.Height + ")" +
                    (all[i].Primary ? " メイン" : ""));
            }
            cmbMonitor.SelectedIndex = (s.Monitor >= 0 && s.Monitor <= all.Length) ? s.Monitor : 0;
            cmbMonitor.SetBounds(150, y - 3, 365, 24);
            Controls.Add(cmbMonitor);

            y += 40;
            AddLabel("写真フォルダ", 20, y);
            txtFolder = new TextBox();
            txtFolder.Text = s.Folder;
            txtFolder.SetBounds(150, y - 3, 280, 24);
            Controls.Add(txtFolder);
            Button browse = new Button();
            browse.Text = "参照...";
            browse.SetBounds(440, y - 4, 75, 26);
            browse.Click += OnBrowse;
            Controls.Add(browse);

            y += 40;
            AddLabel("背景の色(余白の色)", 20, y);
            colorPreview = new Panel();
            colorPreview.BorderStyle = BorderStyle.FixedSingle;
            colorPreview.BackColor = bg;
            colorPreview.SetBounds(150, y - 4, 60, 26);
            Controls.Add(colorPreview);
            Button pick = new Button();
            pick.Text = "色を選ぶ...";
            pick.SetBounds(220, y - 4, 100, 26);
            pick.Click += OnPickColor;
            Controls.Add(pick);

            Button ok = new Button();
            ok.Text = "保存";
            ok.SetBounds(335, 230, 85, 30);
            ok.Click += OnOk;
            Controls.Add(ok);
            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.SetBounds(430, 230, 85, 30);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        void AddLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            Controls.Add(l);
        }

        void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "写真・動画が入っているフォルダを選んでください";
                if (Directory.Exists(txtFolder.Text)) d.SelectedPath = txtFolder.Text;
                if (d.ShowDialog(this) == DialogResult.OK) txtFolder.Text = d.SelectedPath;
            }
        }

        void OnPickColor(object sender, EventArgs e)
        {
            using (ColorDialog d = new ColorDialog())
            {
                d.Color = bg;
                d.FullOpen = true;
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    bg = d.Color;
                    colorPreview.BackColor = bg;
                }
            }
        }

        void OnOk(object sender, EventArgs e)
        {
            string folder = txtFolder.Text.Trim();
            if (folder.Length == 0)
            {
                MessageBox.Show(this, "写真フォルダを入力してください。", "写真ビューア", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Directory.Exists(folder))
            {
                DialogResult r = MessageBox.Show(this, "このフォルダは見つかりません。\r\n" + folder + "\r\n\r\nこのまま保存しますか?",
                    "写真ビューア", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            st.Seconds = (int)numSeconds.Value;
            st.FadeSeconds = (double)numFade.Value;
            st.Monitor = cmbMonitor.SelectedIndex;
            st.Folder = folder;
            st.Background = bg;
            try
            {
                st.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "設定を保存できませんでした。\r\n" + ex.Message, "写真ビューア", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
