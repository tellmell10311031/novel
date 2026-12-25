// 設定の保存と設定画面。C# 5 の構文のみ。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace DesktopPhotoPet
{
    public class AppSettings
    {
        public string Folder;
        public double Seconds;      // 写真の切り替わりまでの秒数
        public double FadeSeconds;  // 白フェードの片道の秒数
        public int Monitor;         // 0=自動(メインでない方を優先) / 1以上=モニター番号

        public AppSettings()
        {
            Folder = DefaultFolder();
            Seconds = 30;
            FadeSeconds = 1.0;
            Monitor = 0;
        }

        public static string DefaultFolder()
        {
            string u = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(u)) u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return System.IO.Path.Combine(u, @"Documents\mitene-backup\mitene_photos");
        }

        public static string DataDir
        {
            get
            {
                string b = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(b)) b = System.IO.Path.GetTempPath();
                return System.IO.Path.Combine(b, "desktop-photo-pet");
            }
        }

        public static string SettingsPath { get { return System.IO.Path.Combine(DataDir, "settings.ini"); } }
        public static string CachePath { get { return System.IO.Path.Combine(DataDir, "hash-cache.tsv"); } }
        public static string LogPath { get { return System.IO.Path.Combine(DataDir, "log.txt"); } }

        public static bool Exists()
        {
            return File.Exists(SettingsPath);
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                foreach (string line in File.ReadAllLines(SettingsPath, new UTF8Encoding(false)))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    double d;
                    int n;
                    if (k == "Folder" && v.Length > 0) s.Folder = v;
                    else if (k == "Seconds" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) s.Seconds = d;
                    else if (k == "FadeSeconds" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) s.FadeSeconds = d;
                    else if (k == "Monitor" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) s.Monitor = n;
                }
            }
            catch (Exception) { }
            s.Normalize();
            return s;
        }

        public void Normalize()
        {
            if (Seconds < 1) Seconds = 1;
            if (Seconds > 3600) Seconds = 3600;
            if (FadeSeconds < 0) FadeSeconds = 0;
            if (FadeSeconds > 10) FadeSeconds = 10;
            if (Monitor < 0) Monitor = 0;
            if (string.IsNullOrEmpty(Folder)) Folder = DefaultFolder();
        }

        public void Save()
        {
            Directory.CreateDirectory(DataDir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Folder=" + Folder);
            sb.AppendLine("Seconds=" + Seconds.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("FadeSeconds=" + FadeSeconds.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Monitor=" + Monitor.ToString(CultureInfo.InvariantCulture));
            File.WriteAllText(SettingsPath, sb.ToString(), new UTF8Encoding(false));
        }

        // 表示に使うモニター。指定が無効なら、メインでないモニターを優先し、無ければメイン。
        public System.Windows.Forms.Screen PickScreen()
        {
            System.Windows.Forms.Screen[] all = System.Windows.Forms.Screen.AllScreens;
            if (Monitor >= 1 && Monitor <= all.Length) return all[Monitor - 1];
            foreach (System.Windows.Forms.Screen sc in all)
            {
                if (!sc.Primary) return sc;
            }
            return System.Windows.Forms.Screen.PrimaryScreen;
        }
    }

    public static class SettingsWindow
    {
        private static bool ParseNumber(string text, out double value)
        {
            text = (text ?? "").Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                   double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static TextBlock Label(string t)
        {
            TextBlock tb = new TextBlock();
            tb.Text = t;
            tb.Margin = new Thickness(0, 10, 0, 3);
            tb.FontWeight = FontWeights.Bold;
            return tb;
        }

        // 保存して OK なら true。
        public static bool ShowSettings(AppSettings s, string message)
        {
            bool saved = false;
            Window w = new Window();
            w.Title = "設定 - デスクトップ写真ビューア";
            w.Width = 560;
            w.SizeToContent = SizeToContent.Height;
            w.ResizeMode = ResizeMode.NoResize;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            w.Topmost = true;

            StackPanel root = new StackPanel();
            root.Margin = new Thickness(16);
            w.Content = root;

            if (!string.IsNullOrEmpty(message))
            {
                TextBlock m = new TextBlock();
                m.Text = message;
                m.Foreground = System.Windows.Media.Brushes.Firebrick;
                m.TextWrapping = TextWrapping.Wrap;
                root.Children.Add(m);
            }

            root.Children.Add(Label("写真・動画のフォルダ"));
            DockPanel row = new DockPanel();
            Button browse = new Button();
            browse.Content = "参照...";
            browse.Padding = new Thickness(10, 2, 10, 2);
            browse.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(browse, Dock.Right);
            TextBox tbFolder = new TextBox();
            tbFolder.Text = s.Folder;
            tbFolder.Padding = new Thickness(2);
            row.Children.Add(browse);
            row.Children.Add(tbFolder);
            root.Children.Add(row);
            browse.Click += delegate
            {
                using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = "写真・動画が入っているフォルダを選んでください(サブフォルダも対象です)";
                    if (Directory.Exists(tbFolder.Text)) dlg.SelectedPath = tbFolder.Text;
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) tbFolder.Text = dlg.SelectedPath;
                }
            };

            root.Children.Add(Label("写真が切り替わるまでの時間(秒)  ※動画は最後まで再生してから切り替わります"));
            TextBox tbSec = new TextBox();
            tbSec.Text = s.Seconds.ToString(CultureInfo.CurrentCulture);
            tbSec.Padding = new Thickness(2);
            tbSec.Width = 100;
            tbSec.HorizontalAlignment = HorizontalAlignment.Left;
            root.Children.Add(tbSec);

            root.Children.Add(Label("白フェードの時間(秒)  ※白へ消える時間と、白から現れる時間。0 でフェードなし"));
            TextBox tbFade = new TextBox();
            tbFade.Text = s.FadeSeconds.ToString(CultureInfo.CurrentCulture);
            tbFade.Padding = new Thickness(2);
            tbFade.Width = 100;
            tbFade.HorizontalAlignment = HorizontalAlignment.Left;
            root.Children.Add(tbFade);

            root.Children.Add(Label("表示するモニター"));
            ComboBox cb = new ComboBox();
            cb.Items.Add("自動(メインでないモニターを優先。1台ならそのモニター)");
            System.Windows.Forms.Screen[] all = System.Windows.Forms.Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                cb.Items.Add(string.Format("モニター {0}{1}  ({2} x {3})", i + 1, all[i].Primary ? " [メイン]" : "",
                    all[i].Bounds.Width, all[i].Bounds.Height));
            }
            cb.SelectedIndex = (s.Monitor >= 0 && s.Monitor <= all.Length) ? s.Monitor : 0;
            root.Children.Add(cb);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 18, 0, 0);
            Button ok = new Button();
            ok.Content = "保存して開始";
            ok.IsDefault = true;
            ok.Padding = new Thickness(14, 4, 14, 4);
            Button cancel = new Button();
            cancel.Content = "キャンセル";
            cancel.IsCancel = true;
            cancel.Padding = new Thickness(14, 4, 14, 4);
            cancel.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);

            ok.Click += delegate
            {
                double sec, fade;
                if (!ParseNumber(tbSec.Text, out sec) || sec < 1 || sec > 3600)
                {
                    MessageBox.Show(w, "切り替え時間は 1〜3600 の数字(秒)で入力してください。", "設定");
                    return;
                }
                if (!ParseNumber(tbFade.Text, out fade) || fade < 0 || fade > 10)
                {
                    MessageBox.Show(w, "フェード時間は 0〜10 の数字(秒)で入力してください。", "設定");
                    return;
                }
                string folder = tbFolder.Text.Trim();
                if (!Directory.Exists(folder))
                {
                    MessageBox.Show(w, "写真フォルダが見つかりません。\n" + folder, "設定");
                    return;
                }
                s.Folder = folder;
                s.Seconds = sec;
                s.FadeSeconds = fade;
                s.Monitor = cb.SelectedIndex < 0 ? 0 : cb.SelectedIndex;
                try
                {
                    s.Save();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(w, "設定を保存できませんでした(今回だけ有効になります)。\n" + ex.Message, "設定");
                }
                saved = true;
                w.Close();
            };

            w.ShowDialog();
            return saved;
        }
    }
}
