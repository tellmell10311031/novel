// 全画面ビューア本体 (WPF)。C# 5 の構文だけで書いています。
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using WF = System.Windows.Forms;

namespace PhotoPet
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            WF.Application.EnableVisualStyles();
            bool settingsOnly = false;
            string folderArg = null;
            foreach (string a in args)
            {
                if (a.Equals("/settings", StringComparison.OrdinalIgnoreCase) || a.Equals("--settings", StringComparison.OrdinalIgnoreCase)) settingsOnly = true;
                else if (!a.StartsWith("/") && !a.StartsWith("--")) folderArg = a;
            }

            bool first = !AppSettings.Exists();
            AppSettings s = AppSettings.Load();
            if (settingsOnly || first)
            {
                if (!SettingsForm.ShowSettings(s)) return 0;
                if (settingsOnly) return 0;
            }
            if (folderArg != null) s.Folder = folderArg;

            try
            {
                Log.Reset();
                Application app = new Application();
                app.Run(new ViewerWindow(s));
            }
            catch (Exception ex)
            {
                Log.Write("致命的なエラー: " + ex);
                WF.MessageBox.Show("エラーで終了しました。\r\n" + ex.Message + "\r\n\r\n詳細: " + Log.FilePath, "写真ビューア",
                    WF.MessageBoxButtons.OK, WF.MessageBoxIcon.Error);
                return 1;
            }
            return 0;
        }
    }

    public class ViewerWindow : Window
    {
        const double BlurMax = 40;

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        readonly AppSettings st;
        readonly Grid root;
        readonly Grid content;
        readonly Image img;
        readonly MediaElement media;
        readonly Border overlay;
        readonly Border statusBox;
        readonly TextBlock statusText;
        readonly BlurEffect blur;
        readonly DispatcherTimer photoTimer;
        readonly DispatcherTimer videoTimeout;
        readonly DispatcherTimer statusHide;

        Picker picker;
        MediaItem current;
        MediaItem pendingVideo;
        bool busy;
        bool menuOpen;
        int attempts;
        int displayFailed;
        int shownCount;

        public ViewerWindow(AppSettings settings)
        {
            st = settings;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Title = "写真ビューア";
            WindowStartupLocation = WindowStartupLocation.Manual;
            Cursor = Cursors.None;

            System.Windows.Media.Color bgc = System.Windows.Media.Color.FromRgb(st.Background.R, st.Background.G, st.Background.B);
            Background = new SolidColorBrush(bgc);

            root = new Grid();
            root.Background = new SolidColorBrush(bgc);

            content = new Grid();
            img = new Image();
            img.Stretch = Stretch.Uniform;
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.VerticalAlignment = VerticalAlignment.Center;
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

            overlay = new Border();
            overlay.Background = Brushes.White;
            overlay.Opacity = 0;
            overlay.IsHitTestVisible = false;

            statusText = new TextBlock();
            statusText.Foreground = Brushes.White;
            statusText.FontSize = 16;
            statusText.FontFamily = new FontFamily("Meiryo UI");
            statusText.TextWrapping = TextWrapping.Wrap;
            statusBox = new Border();
            statusBox.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 0, 0, 0));
            statusBox.Padding = new Thickness(10, 6, 10, 6);
            statusBox.Margin = new Thickness(16);
            statusBox.HorizontalAlignment = HorizontalAlignment.Left;
            statusBox.VerticalAlignment = VerticalAlignment.Bottom;
            statusBox.MaxWidth = 900;
            statusBox.IsHitTestVisible = false;
            statusBox.Child = statusText;
            statusBox.Visibility = Visibility.Collapsed;

            root.Children.Add(content);
            root.Children.Add(overlay);
            root.Children.Add(statusBox);
            Content = root;

            blur = new BlurEffect();
            blur.Radius = 0;

            photoTimer = new DispatcherTimer();
            photoTimer.Tick += delegate { photoTimer.Stop(); ShowNext(); };
            videoTimeout = new DispatcherTimer();
            videoTimeout.Interval = TimeSpan.FromSeconds(15);
            videoTimeout.Tick += delegate { videoTimeout.Stop(); OnVideoFailed("読み込みに時間がかかりすぎました"); };
            statusHide = new DispatcherTimer();
            statusHide.Interval = TimeSpan.FromSeconds(12);
            statusHide.Tick += delegate { statusHide.Stop(); SetStatus(null); };

            ContextMenu menu = new ContextMenu();
            MenuItem miNext = new MenuItem();
            miNext.Header = "次へ";
            miNext.Click += delegate { ShowNext(); };
            MenuItem miSet = new MenuItem();
            miSet.Header = "設定...";
            miSet.Click += delegate { OpenSettings(); };
            MenuItem miQuit = new MenuItem();
            miQuit.Header = "終了";
            miQuit.Click += delegate { Close(); };
            menu.Items.Add(miNext);
            menu.Items.Add(miSet);
            menu.Items.Add(new Separator());
            menu.Items.Add(miQuit);
            menu.Opened += delegate { menuOpen = true; Cursor = Cursors.Arrow; };
            menu.Closed += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { menuOpen = false; Cursor = Cursors.None; }), DispatcherPriority.Background);
            };
            root.ContextMenu = menu;

            SourceInitialized += delegate { PlaceOnMonitor(); };
            Loaded += OnLoaded;
            KeyDown += OnKeyDown;
            MouseLeftButtonDown += delegate
            {
                if (menuOpen) return;
                ShowNext();
            };
        }

        void PlaceOnMonitor()
        {
            try
            {
                System.Drawing.Rectangle b = Monitors.Select(st.Monitor).Bounds;
                IntPtr h = new WindowInteropHelper(this).Handle;
                // HWND_TOPMOST(-1)、SWP_SHOWWINDOW(0x40)。物理ピクセルで画面全体に合わせる
                SetWindowPos(h, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, 0x0040);
            }
            catch (Exception ex)
            {
                Log.Write("モニターへの配置に失敗: " + ex.Message);
            }
        }

        void SetStatus(string msg)
        {
            if (string.IsNullOrEmpty(msg))
            {
                statusBox.Visibility = Visibility.Collapsed;
                return;
            }
            statusText.Text = msg;
            statusBox.Visibility = Visibility.Visible;
        }

        // ---------- 準備(探索・ハッシュ・グループ化) ----------

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            PlaceOnMonitor();
            Activate();
            if (!Directory.Exists(st.Folder))
            {
                SetStatus("写真フォルダが見つかりません:\r\n" + st.Folder + "\r\n\r\nSキーで設定を開き、フォルダを直してください。Escで終了します。");
                return;
            }
            SetStatus("準備しています…");
            Thread t = new Thread(Prepare);
            t.IsBackground = true;
            t.Start();
        }

        void PostStatus(string msg)
        {
            Dispatcher.BeginInvoke(new Action(delegate { SetStatus(msg); }));
        }

        void Prepare()
        {
            try
            {
                Action<string> status = PostStatus;
                Log.Write("フォルダ: " + st.Folder);
                ScanResult scan = Grouper.Scan(st.Folder, status);
                int photos = 0;
                int videos = 0;
                foreach (MediaItem m in scan.Items)
                {
                    if (m.IsVideo) videos++; else photos++;
                }
                Log.Write("見つかった数: 写真 " + photos + " / 動画 " + videos + " / 対象外 " + scan.SkippedTotal + " / 読めないフォルダ " + scan.UnreadableDirs);
                if (scan.SkippedTotal > 0)
                {
                    List<KeyValuePair<string, int>> sk = new List<KeyValuePair<string, int>>(scan.Skipped);
                    sk.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
                    StringBuilder sb = new StringBuilder("対象外にしたファイル(拡張子別):");
                    foreach (KeyValuePair<string, int> kv in sk) sb.Append(" " + kv.Key + "=" + kv.Value);
                    Log.Write(sb.ToString());
                }

                Grouper.Compute(scan.Items, status);
                int failed = 0;
                foreach (MediaItem m in scan.Items)
                {
                    if (m.Failed) failed++;
                }
                List<List<MediaItem>> groups = Grouper.BuildGroups(scan.Items, Grouper.Threshold);
                Log.Write("グループ数: " + groups.Count + " / 計算に失敗した写真: " + failed);

                string summary = "写真 " + photos + "枚 / 動画 " + videos + "本 / 似たカットをまとめたグループ " + groups.Count +
                    (failed > 0 ? "\r\n計算に失敗して除外した写真: " + failed + "枚" : "") +
                    (scan.UnreadableDirs > 0 ? "\r\n読めなかったフォルダ: " + scan.UnreadableDirs + "個" : "") +
                    (scan.SkippedTotal > 0 ? "\r\n写真・動画ではないため対象外: " + scan.SkippedTotal + "件" : "") +
                    "\r\n詳細: " + Log.FilePath;
                Dispatcher.BeginInvoke(new Action(delegate { OnReady(groups, summary); }));
            }
            catch (Exception ex)
            {
                Log.Write("準備中のエラー: " + ex);
                PostStatus("準備中にエラーが起きました: " + ex.Message + "\r\n詳細: " + Log.FilePath);
            }
        }

        void OnReady(List<List<MediaItem>> groups, string summary)
        {
            if (groups.Count == 0)
            {
                SetStatus("表示できる写真・動画がありません。\r\n" + summary + "\r\nSキーで設定、Escで終了します。");
                return;
            }
            picker = new Picker(groups);
            SetStatus(summary);
            statusHide.Stop();
            statusHide.Start();
            ShowNext();
        }

        // ---------- 切り替え ----------

        void ShowNext()
        {
            if (picker == null || busy) return;
            busy = true;
            attempts = 0;
            photoTimer.Stop();
            videoTimeout.Stop();
            pendingVideo = null;
            FadeOut(delegate { SwapContent(); });
        }

        void AnimateFade(bool toWhite, Action done)
        {
            double secs = st.FadeSeconds;
            double from = toWhite ? 0 : 1;
            double to = toWhite ? 1 : 0;
            if (secs <= 0.01)
            {
                overlay.Opacity = to;
                if (!toWhite) content.Effect = null;
                done();
                return;
            }
            content.Effect = blur;
            Duration d = new Duration(TimeSpan.FromSeconds(secs));
            QuadraticEase ease = new QuadraticEase();
            ease.EasingMode = EasingMode.EaseInOut;
            DoubleAnimation aOp = new DoubleAnimation(from, to, d);
            aOp.EasingFunction = ease;
            DoubleAnimation aBlur = new DoubleAnimation(from * BlurMax, to * BlurMax, d);
            aBlur.EasingFunction = ease;
            aOp.Completed += delegate
            {
                overlay.BeginAnimation(UIElement.OpacityProperty, null);
                overlay.Opacity = to;
                blur.BeginAnimation(BlurEffect.RadiusProperty, null);
                blur.Radius = to * BlurMax;
                if (!toWhite) content.Effect = null;
                done();
            };
            overlay.BeginAnimation(UIElement.OpacityProperty, aOp);
            blur.BeginAnimation(BlurEffect.RadiusProperty, aBlur);
        }

        void FadeOut(Action done)
        {
            AnimateFade(true, done);
        }

        // 真っ白な間に、次の写真・動画に差し替える
        void SwapContent()
        {
            while (attempts < 50)
            {
                attempts++;
                MediaItem item = picker.Next();
                if (item == null) break;
                if (item.IsVideo)
                {
                    if (StartVideo(item)) return;
                }
                else
                {
                    if (LoadPhoto(item))
                    {
                        FinishSwap(item);
                        return;
                    }
                }
            }
            busy = false;
            SetStatus("表示できる写真・動画が見つかりませんでした。\r\n詳細: " + Log.FilePath);
            AnimateFade(false, delegate { });
        }

        void FinishSwap(MediaItem item)
        {
            current = item;
            shownCount++;
            AnimateFade(false, delegate
            {
                busy = false;
                if (current.IsVideo)
                {
                    media.Play();
                }
                else
                {
                    photoTimer.Interval = TimeSpan.FromSeconds(st.Seconds);
                    photoTimer.Start();
                }
            });
        }

        void ClearMedia()
        {
            try
            {
                media.Close();
            }
            catch (Exception)
            {
            }
            media.Visibility = Visibility.Collapsed;
        }

        bool LoadPhoto(MediaItem item)
        {
            try
            {
                int orientation = 1;
                int decodeW = 0;
                int decodeH = 0;
                try
                {
                    using (FileStream fs0 = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        BitmapFrame fr = BitmapFrame.Create(fs0, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                        if (fr.PixelWidth > 4096 && fr.PixelWidth >= fr.PixelHeight) decodeW = 4096;
                        else if (fr.PixelHeight > 4096) decodeH = 4096;
                        try
                        {
                            BitmapMetadata md = fr.Metadata as BitmapMetadata;
                            if (md != null)
                            {
                                object o = md.GetQuery("System.Photo.Orientation");
                                if (o != null) orientation = Convert.ToInt32(o);
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                catch (Exception)
                {
                }

                BitmapImage bi = new BitmapImage();
                using (FileStream fs = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    bi.BeginInit();
                    bi.StreamSource = fs;
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    if (decodeW > 0) bi.DecodePixelWidth = decodeW;
                    if (decodeH > 0) bi.DecodePixelHeight = decodeH;
                    bi.EndInit();
                }
                bi.Freeze();

                ClearMedia();
                img.LayoutTransform = BuildTransform(orientation);
                img.Source = bi;
                img.Visibility = Visibility.Visible;
                return true;
            }
            catch (Exception ex)
            {
                displayFailed++;
                Log.Write("写真を表示できません(飛ばしました): " + item.Path + " (" + ex.Message + ")");
                picker.Drop(item);
                UpdateFailureNote();
                return false;
            }
        }

        // EXIF の向きを反映する変換
        static Transform BuildTransform(int orientation)
        {
            double angle = 0;
            bool flip = false;
            switch (orientation)
            {
                case 2: flip = true; break;
                case 3: angle = 180; break;
                case 4: angle = 180; flip = true; break;
                case 5: angle = 90; flip = true; break;
                case 6: angle = 90; break;
                case 7: angle = 270; flip = true; break;
                case 8: angle = 270; break;
                default: return null;
            }
            TransformGroup g = new TransformGroup();
            if (angle != 0) g.Children.Add(new RotateTransform(angle));
            if (flip) g.Children.Add(new ScaleTransform(-1, 1));
            return g;
        }

        void UpdateFailureNote()
        {
            if (statusBox.Visibility == Visibility.Visible) return;
            if (displayFailed > 0 && displayFailed % 10 == 1)
            {
                SetStatus("表示できず飛ばしたファイル: " + displayFailed + "件(詳細: " + Log.FilePath + ")");
                statusHide.Stop();
                statusHide.Start();
            }
        }

        // ---------- 動画 ----------

        bool StartVideo(MediaItem item)
        {
            try
            {
                pendingVideo = item;
                img.Source = null;
                img.Visibility = Visibility.Collapsed;
                media.Visibility = Visibility.Visible;
                media.Source = new Uri(item.Path);
                media.Pause();
                videoTimeout.Stop();
                videoTimeout.Start();
                return true;
            }
            catch (Exception ex)
            {
                OnVideoFailedCore(item, ex.Message);
                return false;
            }
        }

        void OnMediaOpened(object sender, RoutedEventArgs e)
        {
            if (pendingVideo == null) return;
            videoTimeout.Stop();
            MediaItem it = pendingVideo;
            pendingVideo = null;
            FinishSwap(it);
        }

        void OnMediaEnded(object sender, RoutedEventArgs e)
        {
            if (current != null && current.IsVideo && !busy) ShowNext();
        }

        void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            string msg = e.ErrorException != null ? e.ErrorException.Message : "不明なエラー";
            if (pendingVideo != null)
            {
                OnVideoFailed(msg);
            }
            else if (current != null && current.IsVideo)
            {
                Log.Write("動画の再生中にエラー(次へ進みます): " + current.Path + " (" + msg + ")");
                displayFailed++;
                picker.Drop(current);
                if (!busy) ShowNext();
            }
        }

        void OnVideoFailed(string msg)
        {
            MediaItem it = pendingVideo;
            pendingVideo = null;
            if (it == null) return;
            OnVideoFailedCore(it, msg);
            SwapContent();
        }

        void OnVideoFailedCore(MediaItem it, string msg)
        {
            videoTimeout.Stop();
            displayFailed++;
            Log.Write("動画を再生できません(飛ばしました): " + it.Path + " (" + msg + ")");
            picker.Drop(it);
            ClearMedia();
            UpdateFailureNote();
        }

        // ---------- 操作 ----------

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape || e.Key == Key.Q)
            {
                Close();
            }
            else if (e.Key == Key.Space || e.Key == Key.Right || e.Key == Key.Enter)
            {
                ShowNext();
            }
            else if (e.Key == Key.S)
            {
                OpenSettings();
            }
        }

        void OpenSettings()
        {
            bool wasVideo = current != null && current.IsVideo && !busy;
            photoTimer.Stop();
            if (wasVideo) media.Pause();
            Topmost = false;
            Cursor = Cursors.Arrow;
            bool ok = SettingsForm.ShowSettings(st);
            Cursor = Cursors.None;
            Topmost = true;
            if (ok)
            {
                try
                {
                    Process.Start(Process.GetCurrentProcess().MainModule.FileName);
                }
                catch (Exception ex)
                {
                    Log.Write("再起動に失敗: " + ex.Message);
                }
                Close();
                return;
            }
            if (wasVideo) media.Play();
            else if (current != null && !busy && !current.IsVideo)
            {
                photoTimer.Interval = TimeSpan.FromSeconds(st.Seconds);
                photoTimer.Start();
            }
        }
    }
}
