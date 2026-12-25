// 設定の保存・読み込みと設定画面(Windows フォームのみ。C# 5 の構文だけ)。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PhotoViewer
{
    public class AppSettings
    {
        public string Folder;
        public int Seconds = 30;            // 写真を表示する秒数
        public double FadeSeconds = 1.0;    // 白へのフェードアウト/フェードインそれぞれの秒数
        public int Monitor = 0;             // 0=自動(メインでない方を優先) 1以上=モニター番号
        public Color Background = Color.Black;

        public AppSettings()
        {
            Folder = DefaultFolder();
        }

        public static string DataDir
        {
            get
            {
                string b = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(b)) b = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(b, "desktop-photo-pet");
            }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(DataDir, "settings.ini"); }
        }

        // OneDrive 側を指す「ドキュメント」特別フォルダは使わず、ユーザーフォルダ直下の Documents を使う
        public static string DefaultFolder()
        {
            string home = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(Path.Combine(Path.Combine(home, "Documents"), "mitene-backup"), "mitene_photos");
        }

        public static bool Exists()
        {
            return File.Exists(SettingsPath);
        }

        public AppSettings Clone()
        {
            AppSettings s = new AppSettings();
            s.Folder = Folder;
            s.Seconds = Seconds;
            s.FadeSeconds = FadeSeconds;
            s.Monitor = Monitor;
            s.Background = Background;
            return s;
        }

        public static string ColorToHex(Color c)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        static bool TryParseColor(string v, out Color c)
        {
            c = Color.Black;
            if (v == null) return false;
            v = v.Trim();
            if (v.StartsWith("#")) v = v.Substring(1);
            int rgb;
            if (v.Length != 6 || !int.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) return false;
            c = Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            return true;
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                foreach (string raw in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = raw.Substring(eq + 1).Trim();
                    int i;
                    double d;
                    Color c;
                    switch (k)
                    {
                        case "folder":
                            if (v.Length > 0) s.Folder = v;
                            break;
                        case "seconds":
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) && i >= 1 && i <= 3600) s.Seconds = i;
                            break;
                        case "fade":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 10) s.FadeSeconds = d;
                            break;
                        case "monitor":
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) && i >= 0 && i <= 16) s.Monitor = i;
                            break;
                        case "background":
                            if (TryParseColor(v, out c)) s.Background = c;
                            break;
                    }
                }
            }
            catch (Exception ex) { Logger.Write("設定を読めませんでした(既定値を使います): " + ex.Message); }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                StringBuilder sb = new StringBuilder();
                sb.Append("folder=").Append(Folder).Append("\r\n");
                sb.Append("seconds=").Append(Seconds.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                sb.Append("fade=").Append(FadeSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append("\r\n");
                sb.Append("monitor=").Append(Monitor.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                sb.Append("background=").Append(ColorToHex(Background)).Append("\r\n");
                File.WriteAllText(SettingsPath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                MessageBox.Show("設定を保存できませんでした。\n" + ex.Message, "写真ビューア", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // 表示するモニターを決める
        public Screen PickScreen()
        {
            Screen[] all = Screen.AllScreens;
            if (Monitor >= 1 && Monitor <= all.Length) return all[Monitor - 1];
            foreach (Screen s in all)
            {
                if (!s.Primary) return s;
            }
            return Screen.PrimaryScreen;
        }
    }

    public class SettingsForm : Form
    {
        public AppSettings Result;

        NumericUpDown secondsBox;
        NumericUpDown fadeBox;
        ComboBox monitorBox;
        TextBox folderBox;
        Panel swatch;
        Color bg;

        public SettingsForm(AppSettings current)
        {
            Result = current.Clone();
            bg = current.Background;

            Text = "写真ビューア - 設定";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            Font = new Font("Yu Gothic UI", 9F);
            ClientSize = new Size(520, 270);

            int y = 20;
            AddLabel("写真の切り替え時間(秒)", 16, y + 3);
            secondsBox = new NumericUpDown();
            secondsBox.Minimum = 1;
            secondsBox.Maximum = 3600;
            secondsBox.Value = Math.Max(1, Math.Min(3600, current.Seconds));
            secondsBox.SetBounds(200, y, 80, 24);
            Controls.Add(secondsBox);
            AddLabel("※動画は最後まで再生してから次へ進みます", 290, y + 3);

            y += 38;
            AddLabel("フェード時間(秒)", 16, y + 3);
            fadeBox = new NumericUpDown();
            fadeBox.DecimalPlaces = 1;
            fadeBox.Increment = 0.1M;
            fadeBox.Minimum = 0;
            fadeBox.Maximum = 10;
            fadeBox.Value = (decimal)Math.Max(0, Math.Min(10, current.FadeSeconds));
            fadeBox.SetBounds(200, y, 80, 24);
            Controls.Add(fadeBox);
            AddLabel("※白への消え方と、白からの現れ方それぞれの長さ", 290, y + 3);

            y += 38;
            AddLabel("表示するモニター", 16, y + 3);
            monitorBox = new ComboBox();
            monitorBox.DropDownStyle = ComboBoxStyle.DropDownList;
            monitorBox.SetBounds(200, y, 300, 24);
            monitorBox.Items.Add("自動(メインでないモニターを優先)");
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                string name = (i + 1) + ": " + all[i].Bounds.Width + "x" + all[i].Bounds.Height + (all[i].Primary ? " (メイン)" : "");
                monitorBox.Items.Add(name);
            }
            int sel = current.Monitor;
            if (sel < 0 || sel > all.Length) sel = 0;
            monitorBox.SelectedIndex = sel;
            Controls.Add(monitorBox);

            y += 38;
            AddLabel("写真フォルダ", 16, y + 3);
            folderBox = new TextBox();
            folderBox.Text = current.Folder;
            folderBox.SetBounds(200, y, 230, 24);
            Controls.Add(folderBox);
            Button browse = new Button();
            browse.Text = "選ぶ...";
            browse.SetBounds(438, y - 1, 62, 26);
            browse.Click += OnBrowse;
            Controls.Add(browse);

            y += 38;
            AddLabel("背景の色(余白の色)", 16, y + 3);
            swatch = new Panel();
            swatch.BorderStyle = BorderStyle.FixedSingle;
            swatch.BackColor = bg;
            swatch.SetBounds(200, y, 40, 24);
            Controls.Add(swatch);
            Button pick = new Button();
            pick.Text = "色を選ぶ...";
            pick.SetBounds(250, y - 1, 90, 26);
            pick.Click += OnPickColor;
            Controls.Add(pick);

            y += 50;
            Button ok = new Button();
            ok.Text = "保存して始める";
            ok.SetBounds(270, y, 130, 30);
            ok.Click += OnOk;
            Controls.Add(ok);
            Button cancel = new Button();
            cancel.Text = "キャンセル";
            cancel.SetBounds(410, y, 90, 30);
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
                if (Directory.Exists(folderBox.Text)) d.SelectedPath = folderBox.Text;
                if (d.ShowDialog(this) == DialogResult.OK) folderBox.Text = d.SelectedPath;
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
                    swatch.BackColor = bg;
                }
            }
        }

        void OnOk(object sender, EventArgs e)
        {
            string folder = folderBox.Text.Trim();
            if (!Directory.Exists(folder))
            {
                MessageBox.Show(this, "このフォルダが見つかりません。\n" + folder + "\n\nフォルダを選び直してください。", "写真ビューア", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result.Folder = folder;
            Result.Seconds = (int)secondsBox.Value;
            Result.FadeSeconds = (double)fadeBox.Value;
            Result.Monitor = monitorBox.SelectedIndex;
            Result.Background = bg;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
