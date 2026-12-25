// サブモニター全画面ビューア本体(Windows フォームのみ。WPF は使いません。C# 5 の構文だけ)。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PhotoViewer
{
    static class Native
    {
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }

    // Windows に標準で入っている Windows Media Player の部品(追加インストール不要)
    class WmpHost : AxHost
    {
        public WmpHost() : base("6BF52A52-394A-11d3-B153-00C04F79FAA6") { }
    }

    // 白いフェード用の、クリックを通す透明ウィンドウ
    class OverlayForm : Form
    {
        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT(クリックを通す)
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }
    }

    static class ImageLoader
    {
        // 画面に収まる大きさに縮小(拡大)して読み込む。EXIF の向きも反映する。
        public static Bitmap LoadFit(string path, int boxW, int boxH)
        {
            byte[] data = File.ReadAllBytes(path);
            using (MemoryStream ms = new MemoryStream(data))
            using (Image img = Image.FromStream(ms, false, false))
            {
                int orient = 1;
                try
                {
                    PropertyItem p = img.GetPropertyItem(0x0112);
                    if (p != null && p.Value != null && p.Value.Length >= 2) orient = BitConverter.ToInt16(p.Value, 0);
                }
                catch (Exception) { }

                int w = img.Width;
                int h = img.Height;
                if (w <= 0 || h <= 0) throw new InvalidDataException("画像の大きさが不正です");
                bool swap = orient >= 5 && orient <= 8;
                double rw = swap ? h : w;
                double rh = swap ? w : h;
                double scale = Math.Min(boxW / rw, boxH / rh);
                int tw = Math.Max(1, (int)Math.Round(w * scale));
                int th = Math.Max(1, (int)Math.Round(h * scale));

                Bitmap bmp = new Bitmap(tw, th);
                try
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.DrawImage(img, new Rectangle(0, 0, tw, th), 0, 0, w, h, GraphicsUnit.Pixel);
                    }
                    switch (orient)
                    {
                        case 2: bmp.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                        case 3: bmp.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                        case 4: bmp.RotateFlip(RotateFlipType.RotateNoneFlipY); break;
                        case 5: bmp.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                        case 6: bmp.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                        case 7: bmp.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                        case 8: bmp.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
                    }
                }
                catch (Exception)
                {
                    bmp.Dispose();
                    throw;
                }
                return bmp;
            }
        }
    }

    class ViewerForm : Form
    {
        enum Phase { Loading, Holding, FadingOut, FadingIn, Empty }

        readonly AppSettings settings;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Random rnd = new Random();
        readonly object sync = new object();
        readonly int myPid = Process.GetCurrentProcess().Id;

        OverlayForm overlay;
        WmpHost wmp;
        object ocx;
        bool wmpFailed;

        Grouper grouper;
        List<List<MediaFile>> groups = new List<List<MediaFile>>();
        readonly List<List<MediaFile>> recent = new List<List<MediaFile>>();

        string status = "";
        bool ready;
        int closing;
        string summary = "";
        long summaryUntil;
        int displayFailed;
        int totalCandidates;

        Phase phase = Phase.Loading;
        long phaseStart;
        Bitmap current;
        bool isVideo;
        bool sawPlaying;
        long lastVideoPoll;
        bool inDialog;
        bool startedOnce;

        bool prevMouse;
        readonly Dictionary<int, bool> prevKeys = new Dictionary<int, bool>();

        public ViewerForm(AppSettings s)
        {
            settings = s;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "写真ビューア";
            BackColor = settings.Background;
            Bounds = settings.PickScreen().Bounds;

            timer.Interval = 15;
            timer.Tick += OnTick;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = settings.PickScreen().Bounds;
            Activate();

            overlay = new OverlayForm();
            overlay.Bounds = Bounds;
            overlay.Opacity = 0.0;
            overlay.Show(this);

            Thread t = new Thread(LoadWorker);
            t.IsBackground = true;
            t.Start();
            phaseStart = clock.ElapsedMilliseconds;
            timer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Interlocked.Exchange(ref closing, 1);
            if (grouper != null) grouper.Cancel();
            timer.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopVideo();
            if (current != null) { current.Dispose(); current = null; }
            if (overlay != null) { overlay.Close(); overlay.Dispose(); overlay = null; }
            base.OnFormClosed(e);
        }

        // ---------- 読み込み(別スレッド) ----------

        void SetStatus(string s)
        {
            lock (sync) { status = s; }
        }

        void LoadWorker()
        {
            try
            {
                Logger.Init();
                Logger.Write("フォルダ: " + settings.Folder);
                if (!Directory.Exists(settings.Folder))
                {
                    SetStatus("写真フォルダが見つかりません: " + settings.Folder + "  (S キーで設定を開けます)");
                    Logger.Write("フォルダが見つかりません");
                    lock (sync) { ready = true; }
                    return;
                }
                SetStatus("写真・動画を探しています...");
                ScanResult sr = Scanner.Scan(settings.Folder, delegate(int n) { SetStatus("写真・動画を探しています... " + n + " 件"); });

                int images = 0, videos = 0;
                foreach (MediaFile m in sr.Files)
                {
                    if (m.Kind == MediaKind.Image) images++; else videos++;
                }
                Logger.Write("見つかった数: 写真 " + images + " / 動画 " + videos + " / 合計 " + sr.Files.Count);
                Logger.Write("読めなかったフォルダ: " + sr.UnreadableDirs + " / 読めなかったファイル: " + sr.UnreadableFiles);
                int skippedTotal = 0;
                foreach (KeyValuePair<string, int> kv in sr.Skipped)
                {
                    skippedTotal += kv.Value;
                    Logger.Write("対象外 " + kv.Key + " : " + kv.Value + " 件");
                }
                foreach (string p in sr.Problems) Logger.Write(p);

                grouper = new Grouper(Path.Combine(AppSettings.DataDir, "hash-cache.tsv"));
                grouper.HashAll(sr.Files, delegate(int d, int total)
                {
                    SetStatus("似ているカットを調べています... " + d + " / " + total + " (初回だけ時間がかかります。途中で閉じても続きから再開できます)");
                });
                if (Thread.VolatileRead(ref closing) != 0) return;

                SetStatus("グループ分けしています...");
                List<List<MediaFile>> g = Grouper.BuildGroups(sr.Files, 6);
                foreach (string f in grouper.FailSamples) Logger.Write("計算失敗: " + f);
                Logger.Write("グループ数: " + g.Count + " / 計算に失敗: " + grouper.FailCount);

                int candidates = 0;
                foreach (List<MediaFile> one in g) candidates += one.Count;

                StringBuilder sb = new StringBuilder();
                sb.Append("写真・動画 " + sr.Files.Count + " 件 / グループ " + g.Count + " / 計算に失敗 " + grouper.FailCount + " 件");
                if (skippedTotal > 0) sb.Append(" / 対象外 " + skippedTotal + " 件");
                if (sr.UnreadableDirs + sr.UnreadableFiles > 0) sb.Append(" / 読めない " + (sr.UnreadableDirs + sr.UnreadableFiles) + " 件");

                lock (sync)
                {
                    groups = g;
                    totalCandidates = candidates;
                    summary = sb.ToString();
                    ready = true;
                }
            }
            catch (Exception ex)
            {
                Logger.Write("読み込みで例外: " + ex);
                SetStatus("読み込みに失敗しました: " + ex.Message);
                lock (sync) { ready = true; }
            }
        }

        // ---------- 選び方 ----------

        // まずグループを均等な確率で選び(直近のグループは避ける)、次にグループ内の1枚を選ぶ
        MediaFile PickNext(out List<MediaFile> grp)
        {
            grp = null;
            if (groups.Count == 0) return null;
            int recentMax = Math.Min(5, groups.Count - 1);
            List<MediaFile> chosen = null;
            for (int i = 0; i < 30; i++)
            {
                List<MediaFile> c = groups[rnd.Next(groups.Count)];
                if (!recent.Contains(c)) { chosen = c; break; }
            }
            if (chosen == null) chosen = groups[rnd.Next(groups.Count)];
            recent.Add(chosen);
            while (recent.Count > recentMax && recent.Count > 0) recent.RemoveAt(0);
            grp = chosen;
            return chosen[rnd.Next(chosen.Count)];
        }

        void RemoveFile(List<MediaFile> grp, MediaFile f)
        {
            grp.Remove(f);
            if (grp.Count == 0)
            {
                groups.Remove(grp);
                recent.Remove(grp);
            }
        }

        // ---------- 表示の切り替え ----------

        bool Swap()
        {
            for (int tries = 0; tries < 300; tries++)
            {
                List<MediaFile> grp;
                MediaFile f = PickNext(out grp);
                if (f == null) return false;
                if (f.Kind == MediaKind.Image)
                {
                    Bitmap b = null;
                    try { b = ImageLoader.LoadFit(f.Path, ClientSize.Width, ClientSize.Height); }
                    catch (Exception ex) { Logger.Write("表示に失敗: " + f.Path + " : " + ex.Message); }
                    if (b == null)
                    {
                        displayFailed++;
                        RemoveFile(grp, f);
                        continue;
                    }
                    StopVideo();
                    if (current != null) current.Dispose();
                    current = b;
                    isVideo = false;
                    Invalidate();
                    return true;
                }
                else
                {
                    if (wmpFailed)
                    {
                        RemoveFile(grp, f);
                        continue;
                    }
                    try { StartVideo(f.Path); }
                    catch (Exception ex)
                    {
                        Logger.Write("動画を再生できません: " + f.Path + " : " + ex.Message);
                        wmpFailed = true;
                        displayFailed++;
                        StopVideo();
                        RemoveFile(grp, f);
                        continue;
                    }
                    if (current != null) { current.Dispose(); current = null; }
                    isVideo = true;
                    sawPlaying = false;
                    lastVideoPoll = 0;
                    Invalidate();
                    return true;
                }
            }
            return false;
        }

        static object GetProp(object o, string name)
        {
            return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null);
        }

        static void SetProp(object o, string name, object v)
        {
            o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new object[] { v });
        }

        static void Call(object o, string name)
        {
            o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, null);
        }

        void StartVideo(string path)
        {
            if (wmp == null)
            {
                WmpHost host = new WmpHost();
                ISupportInitialize init = (ISupportInitialize)host;
                init.BeginInit();
                host.Dock = DockStyle.Fill;
                Controls.Add(host);
                init.EndInit();
                object o = host.GetOcx();
                if (o == null) throw new InvalidOperationException("Windows Media Player の部品を作れませんでした");
                wmp = host;
                ocx = o;
                SetProp(ocx, "uiMode", "none");
                try { SetProp(ocx, "enableContextMenu", false); } catch (Exception) { }
                try { SetProp(ocx, "stretchToFit", false); } catch (Exception) { }
                wmp.Enabled = false; // クリックはこのアプリ側で受ける
            }
            wmp.Visible = true;
            SetProp(ocx, "URL", path);
            try { Call(GetProp(ocx, "controls"), "play"); } catch (Exception) { }
        }

        void StopVideo()
        {
            if (wmp == null) return;
            try
            {
                Call(GetProp(ocx, "controls"), "stop");
                SetProp(ocx, "URL", "");
            }
            catch (Exception) { }
            try { wmp.Visible = false; } catch (Exception) { }
        }

        // 動画の再生状態を調べる。終わったら true
        bool VideoEnded(long now)
        {
            if (now - lastVideoPoll < 150) return false;
            lastVideoPoll = now;
            try
            {
                int ps = Convert.ToInt32(GetProp(ocx, "playState"));
                if (ps == 3) sawPlaying = true;
                // 8=再生終了 1=停止 10=準備完了(再生後に戻ったとき)
                if (sawPlaying && (ps == 8 || ps == 1 || ps == 10)) return true;
            }
            catch (Exception ex)
            {
                Logger.Write("動画の状態を取得できません: " + ex.Message);
                return true;
            }
            // 20 秒たっても再生が始まらない動画は飛ばす
            if (!sawPlaying && now - phaseStart > 20000)
            {
                Logger.Write("動画の再生が始まらないため飛ばしました");
                displayFailed++;
                return true;
            }
            return false;
        }

        static double Ease(double t)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return t * t * (3 - 2 * t);
        }

        void SetOverlay(double v)
        {
            if (overlay == null) return;
            if (v < 0) v = 0;
            if (v > 0.999) v = 0.999;
            overlay.Opacity = v;
        }

        void GoTo(Phase p)
        {
            phase = p;
            phaseStart = clock.ElapsedMilliseconds;
        }

        // ---------- 定期処理 ----------

        void OnTick(object sender, EventArgs e)
        {
            if (inDialog) return;
            long now = clock.ElapsedMilliseconds;
            PollInput(now);
            if (IsDisposed || inDialog) return;

            double fadeMs = Math.Max(1.0, settings.FadeSeconds * 1000.0);

            switch (phase)
            {
                case Phase.Loading:
                    if (now - phaseStart > 250)
                    {
                        phaseStart = now;
                        Invalidate();
                    }
                    bool isReady;
                    lock (sync) { isReady = ready; }
                    if (isReady) BeginFirst(now);
                    break;

                case Phase.FadingOut:
                    {
                        double t = (now - phaseStart) / fadeMs;
                        SetOverlay(Ease(t));
                        if (t >= 1.0)
                        {
                            SetOverlay(1.0);
                            if (Swap()) GoTo(Phase.FadingIn);
                            else NoMedia();
                        }
                    }
                    break;

                case Phase.FadingIn:
                    {
                        double t = (now - phaseStart) / fadeMs;
                        SetOverlay(1.0 - Ease(t));
                        if (t >= 1.0)
                        {
                            SetOverlay(0.0);
                            GoTo(Phase.Holding);
                        }
                    }
                    break;

                case Phase.Holding:
                    if (isVideo)
                    {
                        if (VideoEnded(now)) GoTo(Phase.FadingOut);
                    }
                    else if (now - phaseStart >= settings.Seconds * 1000L)
                    {
                        GoTo(Phase.FadingOut);
                    }
                    if (summaryUntil != 0 && now > summaryUntil)
                    {
                        summaryUntil = 0;
                        Invalidate();
                    }
                    break;
            }
        }

        void BeginFirst(long now)
        {
            if (groups.Count == 0)
            {
                string msg;
                lock (sync) { msg = status; }
                if (msg == null || msg.Length == 0 || msg.StartsWith("グループ") || msg.StartsWith("似ている") || msg.StartsWith("写真・動画を探"))
                    status = "表示できる写真・動画が見つかりませんでした。S キーで設定、Esc で終了します。(詳細: " + Path.Combine(AppSettings.DataDir, "log.txt") + ")";
                NoMedia();
                return;
            }
            SetOverlay(1.0);
            if (Swap())
            {
                startedOnce = true;
                summaryUntil = now + 15000;
                GoTo(Phase.FadingIn);
            }
            else
            {
                status = "表示できる写真・動画がありませんでした。S キーで設定、Esc で終了します。";
                NoMedia();
            }
        }

        void NoMedia()
        {
            SetOverlay(0.0);
            StopVideo();
            if (current != null) { current.Dispose(); current = null; }
            isVideo = false;
            phase = Phase.Empty;
            Invalidate();
        }

        // ---------- 入力(クリック・キー) ----------

        bool IsOurForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            return pid == (uint)myPid;
        }

        bool KeyEdge(int vk)
        {
            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            bool was;
            prevKeys.TryGetValue(vk, out was);
            prevKeys[vk] = down;
            return down && !was;
        }

        void PollInput(long now)
        {
            bool fg = IsOurForeground();
            bool mouse = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool click = mouse && !prevMouse && Bounds.Contains(Cursor.Position);
            prevMouse = mouse;

            bool esc = KeyEdge(0x1B);
            bool q = KeyEdge(0x51);
            bool space = KeyEdge(0x20);
            bool right = KeyEdge(0x27);
            bool enter = KeyEdge(0x0D);
            bool s = KeyEdge(0x53);
            if (!fg) return;

            if (esc || q) { Close(); return; }
            if (s) { OpenSettings(); return; }
            if (click || space || right || enter)
            {
                if (phase == Phase.Holding) GoTo(Phase.FadingOut);
            }
        }

        void OpenSettings()
        {
            inDialog = true;
            try
            {
                using (SettingsForm f = new SettingsForm(settings))
                {
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        AppSettings n = f.Result;
                        bool restart = n.Folder != settings.Folder || n.Monitor != settings.Monitor;
                        n.Save();
                        settings.Folder = n.Folder;
                        settings.Seconds = n.Seconds;
                        settings.FadeSeconds = n.FadeSeconds;
                        settings.Monitor = n.Monitor;
                        settings.Background = n.Background;
                        BackColor = settings.Background;
                        Invalidate();
                        if (restart)
                        {
                            Process.Start(Application.ExecutablePath);
                            Close();
                        }
                    }
                }
            }
            finally
            {
                inDialog = false;
                if (!IsDisposed)
                {
                    long now = clock.ElapsedMilliseconds;
                    phaseStart = now;
                    Activate();
                }
            }
        }

        // ---------- 描画 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(settings.Background);
            if (current != null && !isVideo)
            {
                int x = (ClientSize.Width - current.Width) / 2;
                int y = (ClientSize.Height - current.Height) / 2;
                g.DrawImage(current, x, y, current.Width, current.Height);
            }

            string text = null;
            lock (sync)
            {
                if (phase == Phase.Loading || phase == Phase.Empty) text = status;
                else if (summaryUntil != 0) text = summary;
            }
            if (!string.IsNullOrEmpty(text))
            {
                string full = text;
                if (displayFailed > 0 && phase != Phase.Loading) full += " / 表示できず飛ばした " + displayFailed + " 件";
                using (Font f = new Font("Yu Gothic UI", 11F))
                using (Brush b = new SolidBrush(Color.FromArgb(150, 150, 150)))
                {
                    RectangleF r = new RectangleF(20, ClientSize.Height - 90, ClientSize.Width - 40, 70);
                    StringFormat sf = new StringFormat();
                    sf.LineAlignment = StringAlignment.Far;
                    g.DrawString(full, f, b, r, sf);
                }
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool wantSettings = false;
            string folderArg = null;
            foreach (string a in args)
            {
                if (string.Equals(a, "/settings", StringComparison.OrdinalIgnoreCase)) wantSettings = true;
                else if (!a.StartsWith("/") && folderArg == null) folderArg = a.Trim('"');
            }

            AppSettings s = AppSettings.Load();
            if (wantSettings || !AppSettings.Exists())
            {
                using (SettingsForm f = new SettingsForm(s))
                {
                    if (f.ShowDialog() != DialogResult.OK) return;
                    s = f.Result;
                    s.Save();
                }
            }
            if (folderArg != null) s.Folder = folderArg; // 引数のフォルダは保存せず、今回だけ使う

            Application.Run(new ViewerForm(s));
        }
    }
}
