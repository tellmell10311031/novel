// サブモニター全画面ビューア本体と Main。C# 5 の構文のみ。
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopPhotoPet
{
    public enum ViewerExit { Quit, Settings }

    public class ViewerWindow : Window
    {
        private const double MaxBlur = 20;
        private const int RecentMax = 5;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        private readonly AppSettings cfg;
        private readonly System.Windows.Forms.Screen screen;
        private Grid content;
        private Image img;
        private MediaElement media;
        private Border veil;
        private TextBlock status;
        private TextBlock info;
        private BlurEffect blur;

        private List<List<MediaItem>> groups = new List<List<MediaItem>>();
        private List<List<MediaItem>> recent = new List<List<MediaItem>>();
        private Random rnd = new Random();
        private DispatcherTimer photoTimer;
        private DispatcherTimer watchdog;
        private DispatcherTimer uiTimer;
        private DispatcherTimer infoTimer;
        private bool busy;
        private bool ready;
        private bool pendingNext;
        private int gen;
        private int skipped;
        private MediaItem current;

        private CancellationTokenSource cts = new CancellationTokenSource();
        private Thread loader;
        private Progress prog = new Progress();

        public ViewerExit Result = ViewerExit.Quit;

        public ViewerWindow(AppSettings settings)
        {
            cfg = settings;
            screen = cfg.PickScreen();

            Title = "デスクトップ写真ビューア";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            Background = Brushes.Black;
            Cursor = Cursors.None;
            Left = screen.Bounds.X;
            Top = screen.Bounds.Y;
            Width = screen.Bounds.Width;
            Height = screen.Bounds.Height;

            Grid root = new Grid();
            root.Background = Brushes.Black;
            Content = root;

            blur = new BlurEffect();
            blur.Radius = 0;
            blur.RenderingBias = RenderingBias.Performance;

            content = new Grid();
            content.Effect = blur;
            img = new Image();
            img.Stretch = Stretch.Uniform;
            img.Visibility = Visibility.Collapsed;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            media = new MediaElement();
            media.LoadedBehavior = MediaState.Manual;
            media.UnloadedBehavior = MediaState.Manual;
            media.Stretch = Stretch.Uniform;
            media.Visibility = Visibility.Collapsed;
            media.MediaOpened += OnMediaOpened;
            media.MediaEnded += OnMediaEnded;
            media.MediaFailed += OnMediaFailed;
            content.Children.Add(img);
            content.Children.Add(media);
            root.Children.Add(content);

            veil = new Border();
            veil.Background = Brushes.White;
            veil.Opacity = 0;
            veil.IsHitTestVisible = false;
            root.Children.Add(veil);

            status = new TextBlock();
            status.Foreground = Brushes.LightGray;
            status.FontSize = 22;
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.VerticalAlignment = VerticalAlignment.Center;
            status.TextAlignment = TextAlignment.Center;
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(40);
            status.Text = "準備しています...";
            root.Children.Add(status);

            info = new TextBlock();
            info.Foreground = Brushes.Gray;
            info.FontSize = 14;
            info.HorizontalAlignment = HorizontalAlignment.Left;
            info.VerticalAlignment = VerticalAlignment.Bottom;
            info.TextWrapping = TextWrapping.Wrap;
            info.Margin = new Thickness(16);
            info.Visibility = Visibility.Collapsed;
            info.IsHitTestVisible = false;
            root.Children.Add(info);

            ContextMenu menu = new ContextMenu();
            MenuItem miNext = new MenuItem();
            miNext.Header = "次へ";
            miNext.Click += delegate { ShowNext(false); };
            MenuItem miSet = new MenuItem();
            miSet.Header = "設定...(S)";
            miSet.Click += delegate { OpenSettings(); };
            MenuItem miQuit = new MenuItem();
            miQuit.Header = "終了(Esc)";
            miQuit.Click += delegate { Close(); };
            menu.Items.Add(miNext);
            menu.Items.Add(miSet);
            menu.Items.Add(miQuit);
            ContextMenu = menu;

            photoTimer = new DispatcherTimer();
            photoTimer.Interval = TimeSpan.FromSeconds(cfg.Seconds);
            photoTimer.Tick += delegate { photoTimer.Stop(); ShowNext(true); };

            watchdog = new DispatcherTimer();
            watchdog.Tick += delegate
            {
                watchdog.Stop();
                // 動画が開けない・止まったままのときは飛ばす
                if (current != null) { current.Bad = true; skipped++; }
                ForceNext();
            };

            infoTimer = new DispatcherTimer();
            infoTimer.Interval = TimeSpan.FromSeconds(15);
            infoTimer.Tick += delegate { infoTimer.Stop(); info.Visibility = Visibility.Collapsed; };

            uiTimer = new DispatcherTimer();
            uiTimer.Interval = TimeSpan.FromMilliseconds(300);
            uiTimer.Tick += delegate { UpdateProgressText(); };

            SourceInitialized += delegate { Place(); };
            Loaded += delegate
            {
                Place();
                Activate();
                uiTimer.Start();
                loader = new Thread(LoadWorker);
                loader.IsBackground = true;
                loader.Start();
            };
            Closed += delegate
            {
                cts.Cancel();
                photoTimer.Stop();
                watchdog.Stop();
                uiTimer.Stop();
                infoTimer.Stop();
                try { media.Close(); } catch (Exception) { }
            };
            PreviewKeyDown += OnKey;
            MouseLeftButtonDown += delegate { ShowNext(false); };
        }

        // 保存中のキャッシュを書き終えるまで少し待つ
        public void WaitLoader()
        {
            if (loader != null) loader.Join(8000);
        }

        // モニターの全画面をピクセル単位で覆う
        private void Place()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero) return;
                System.Drawing.Rectangle b = screen.Bounds;
                SetWindowPos(h, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, 0x0040);
            }
            catch (Exception) { }
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape || e.Key == Key.Q)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.Space || e.Key == Key.Right || e.Key == Key.Enter)
            {
                e.Handled = true;
                ShowNext(false);
            }
            else if (e.Key == Key.S)
            {
                e.Handled = true;
                OpenSettings();
            }
        }

        private void OpenSettings()
        {
            Result = ViewerExit.Settings;
            Close();
        }

        // ---------- 読み込み(別スレッド) ----------
        private void UpdateProgressText()
        {
            if (ready) { uiTimer.Stop(); return; }
            if (prog.Phase == "hash")
            {
                status.Text = string.Format("似ているカットを調べています... {0} / {1} 枚\n(2回目以降は保存した結果を使うので速くなります。Esc で中止)", prog.Done, prog.Total);
            }
            else
            {
                status.Text = string.Format("写真・動画を探しています... {0} 件\n(Esc で中止)", prog.Found);
            }
        }

        private void LoadWorker()
        {
            try
            {
                ScanResult sr = Grouper.Scan(cfg.Folder, prog, cts.Token);
                Grouper.EnsureHashes(sr.Items, AppSettings.CachePath, prog, cts.Token);
                if (cts.IsCancellationRequested) return;
                List<List<MediaItem>> g = Grouper.BuildGroups(sr.Items, Grouper.DefaultThreshold);
                string sum = Grouper.Summarize(sr, prog, g.Count);
                try
                {
                    Directory.CreateDirectory(AppSettings.DataDir);
                    File.WriteAllText(AppSettings.LogPath, Grouper.BuildLog(cfg.Folder, sr, prog, g.Count), new UTF8Encoding(false));
                }
                catch (Exception) { }
                Dispatcher.BeginInvoke(new Action(delegate { OnLoaded(g, sum); }));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                string msg = ex.Message;
                Dispatcher.BeginInvoke(new Action(delegate { status.Text = "読み込みに失敗しました: " + msg + "\n(Esc で終了)"; }));
            }
        }

        private void OnLoaded(List<List<MediaItem>> g, string summary)
        {
            groups = g;
            ready = true;
            uiTimer.Stop();
            status.Text = "";
            info.Text = summary;
            if (groups.Count == 0)
            {
                status.Text = "表示できる写真・動画がありません。\n" + summary + "\n(S で設定、Esc で終了)";
                return;
            }
            info.Visibility = Visibility.Visible;
            infoTimer.Start();
            ShowNext(false);
        }

        // ---------- 切り替え ----------
        private void ShowNext(bool auto)
        {
            if (!ready) return;
            if (busy)
            {
                if (auto) pendingNext = true;
                return;
            }
            busy = true;
            pendingNext = false;
            photoTimer.Stop();
            watchdog.Stop();
            AnimateVeil(1.0, OnFadedOut);
        }

        private void ForceNext()
        {
            busy = false;
            ShowNext(false);
        }

        private void OnFadedOut()
        {
            // 前の表示を片付ける
            try { media.Stop(); media.Close(); } catch (Exception) { }
            media.Visibility = Visibility.Collapsed;
            img.Source = null;
            img.Visibility = Visibility.Collapsed;
            status.Text = "";
            current = null;

            bool shown = false;
            for (int tries = 0; tries < 50 && !shown; tries++)
            {
                MediaItem it = Pick();
                if (it == null) break;
                if (it.IsVideo)
                {
                    try
                    {
                        media.Source = ToUri(it.Path);
                        media.Visibility = Visibility.Visible;
                        current = it;
                        media.Play();
                        watchdog.Interval = TimeSpan.FromSeconds(30);
                        watchdog.Start();
                        shown = true;
                    }
                    catch (Exception)
                    {
                        it.Bad = true;
                        skipped++;
                    }
                }
                else
                {
                    ImageSource src = LoadImage(it.Path);
                    if (src == null)
                    {
                        it.Bad = true;
                        skipped++;
                        continue;
                    }
                    img.Source = src;
                    img.Visibility = Visibility.Visible;
                    current = it;
                    shown = true;
                }
            }
            if (!shown)
            {
                status.Text = "表示できる写真・動画がありません。(Esc で終了)";
            }
            if (skipped > 0)
            {
                info.Text = "表示できず飛ばした: " + skipped + " 件";
                info.Visibility = Visibility.Visible;
                infoTimer.Stop();
                infoTimer.Start();
            }
            AnimateVeil(0.0, OnFadedIn);
        }

        private void OnFadedIn()
        {
            busy = false;
            if (current == null) return;
            if (pendingNext)
            {
                pendingNext = false;
                ShowNext(false);
                return;
            }
            if (!current.IsVideo)
            {
                photoTimer.Stop();
                photoTimer.Start();
            }
        }

        private void OnMediaOpened(object sender, RoutedEventArgs e)
        {
            watchdog.Stop();
            if (media.NaturalDuration.HasTimeSpan)
            {
                // 万一止まっても、動画の長さ+15秒で次へ進む
                watchdog.Interval = media.NaturalDuration.TimeSpan + TimeSpan.FromSeconds(15);
                watchdog.Start();
            }
        }

        private void OnMediaEnded(object sender, RoutedEventArgs e)
        {
            watchdog.Stop();
            ShowNext(true);
        }

        private void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            watchdog.Stop();
            if (current != null) { current.Bad = true; skipped++; }
            ForceNext();
        }

        // 白フェード。白に近づくほどぼかす。
        private void AnimateVeil(double to, Action done)
        {
            int myGen = ++gen;
            double secs = cfg.FadeSeconds;
            double from = veil.Opacity;
            if (secs < 0.05 || Math.Abs(from - to) < 0.001)
            {
                veil.BeginAnimation(UIElement.OpacityProperty, null);
                blur.BeginAnimation(BlurEffect.RadiusProperty, null);
                veil.Opacity = to;
                blur.Radius = to * MaxBlur;
                done();
                return;
            }
            veil.Opacity = to;
            blur.Radius = to * MaxBlur;
            Duration d = new Duration(TimeSpan.FromSeconds(secs));
            DoubleAnimation a = new DoubleAnimation(from, to, d);
            a.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
            a.FillBehavior = FillBehavior.Stop;
            DoubleAnimation b = new DoubleAnimation(from * MaxBlur, to * MaxBlur, d);
            b.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
            b.FillBehavior = FillBehavior.Stop;
            a.Completed += delegate { if (myGen == gen) done(); };
            veil.BeginAnimation(UIElement.OpacityProperty, a);
            blur.BeginAnimation(BlurEffect.RadiusProperty, b);
        }

        // グループを均等な確率で選び、その中から1枚をランダムに選ぶ。直近のグループは続けて選ばない。
        private MediaItem Pick()
        {
            while (groups.Count > 0)
            {
                int limit = Math.Min(RecentMax, groups.Count / 2);
                while (recent.Count > limit) recent.RemoveAt(0);
                int gi = rnd.Next(groups.Count);
                for (int t = 0; t < 30 && recent.Contains(groups[gi]); t++) gi = rnd.Next(groups.Count);
                List<MediaItem> g = groups[gi];
                g.RemoveAll(delegate(MediaItem m) { return m.Bad; });
                if (g.Count == 0)
                {
                    groups.RemoveAt(gi);
                    continue;
                }
                recent.Add(g);
                return g[rnd.Next(g.Count)];
            }
            return null;
        }

        private static Uri ToUri(string path)
        {
            try
            {
                UriBuilder ub = new UriBuilder();
                ub.Scheme = Uri.UriSchemeFile;
                ub.Host = "";
                ub.Path = path;
                return ub.Uri;
            }
            catch (Exception)
            {
                return new Uri(path);
            }
        }

        private static ImageSource LoadImage(string path)
        {
            try
            {
                BitmapImage bi = new BitmapImage();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = fs;
                    bi.EndInit();
                }
                bi.Freeze();
                ImageSource result = bi;
                int o = ReadOrientation(path);
                if (o > 1 && o <= 8)
                {
                    try
                    {
                        TransformGroup tg = new TransformGroup();
                        switch (o)
                        {
                            case 2: tg.Children.Add(new ScaleTransform(-1, 1)); break;
                            case 3: tg.Children.Add(new RotateTransform(180)); break;
                            case 4: tg.Children.Add(new ScaleTransform(1, -1)); break;
                            case 5: tg.Children.Add(new RotateTransform(90)); tg.Children.Add(new ScaleTransform(-1, 1)); break;
                            case 6: tg.Children.Add(new RotateTransform(90)); break;
                            case 7: tg.Children.Add(new RotateTransform(270)); tg.Children.Add(new ScaleTransform(-1, 1)); break;
                            case 8: tg.Children.Add(new RotateTransform(270)); break;
                        }
                        TransformedBitmap tb = new TransformedBitmap(bi, tg);
                        tb.Freeze();
                        result = tb;
                    }
                    catch (Exception)
                    {
                        result = bi;
                    }
                }
                return result;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int ReadOrientation(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    BitmapFrame f = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    BitmapMetadata m = f.Metadata as BitmapMetadata;
                    if (m == null) return 1;
                    string[] queries = new string[] { "System.Photo.Orientation", "/app1/ifd/{ushort=274}" };
                    foreach (string q in queries)
                    {
                        try
                        {
                            object v = m.GetQuery(q);
                            if (v != null) return Convert.ToInt32(v);
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
            return 1;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Dispatcher.CurrentDispatcher.UnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    try
                    {
                        Directory.CreateDirectory(AppSettings.DataDir);
                        File.AppendAllText(AppSettings.DataDir + "\\error.txt", DateTime.Now + "\r\n" + e.Exception + "\r\n\r\n");
                    }
                    catch (Exception) { }
                    e.Handled = true;
                };
                return Run(args);
            }
            catch (Exception ex)
            {
                MessageBox.Show("予期しないエラーが起きました。\n" + ex.Message, "デスクトップ写真ビューア");
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            AppSettings s = AppSettings.Load();
            bool needSettings = !AppSettings.Exists();
            string overrideFolder = null;
            foreach (string a in args)
            {
                if (a.Equals("/settings", StringComparison.OrdinalIgnoreCase) || a.Equals("--settings", StringComparison.OrdinalIgnoreCase)) needSettings = true;
                else if (!a.StartsWith("/") && !a.StartsWith("--")) overrideFolder = a;
            }
            if (overrideFolder != null) s.Folder = overrideFolder;
            string message = null;
            bool fromViewer = false;

            while (true)
            {
                if (!needSettings && !Directory.Exists(s.Folder))
                {
                    needSettings = true;
                    message = "写真フォルダが見つかりません: " + s.Folder + "\n正しいフォルダを選んでください。";
                }
                if (needSettings)
                {
                    bool ok = SettingsWindow.ShowSettings(s, message);
                    message = null;
                    needSettings = false;
                    if (!ok)
                    {
                        if (!(fromViewer && Directory.Exists(s.Folder))) return 0;
                    }
                    if (!Directory.Exists(s.Folder)) { needSettings = true; continue; }
                }
                fromViewer = false;
                ViewerWindow v = new ViewerWindow(s);
                v.ShowDialog();
                v.WaitLoader();
                if (v.Result == ViewerExit.Settings)
                {
                    needSettings = true;
                    fromViewer = true;
                    continue;
                }
                return 0;
            }
        }
    }
}
