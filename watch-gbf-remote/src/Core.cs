using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GbfRemote
{
    /// <summary>Chrome 連携、ボタンの実行、操作の受付制限。</summary>
    public static class Core
    {
        public static Settings S;
        public const string GameUrl = "https://game.granbluefantasy.jp/";

        // Chrome を開くときの位置と大きさ（外枠。画面の実ピクセル）
        const int WinX = 40, WinY = 40, WinW = 520, WinH = 940;

        public static string ChromeStatus = "";

        // ---- 操作の受付制限（1リクエスト1操作、0.4秒以内の続けての操作は断る）----
        static readonly object GateLock = new object();
        static bool busy;
        static bool hasOp;
        static int lastOp;

        public static bool TryBeginOp()
        {
            lock (GateLock)
            {
                int now = Environment.TickCount;
                if (busy) return false;
                if (hasOp && unchecked(now - lastOp) < 400) return false;
                busy = true;
                return true;
            }
        }

        public static void EndOp()
        {
            lock (GateLock)
            {
                busy = false;
                hasOp = true;
                lastOp = Environment.TickCount;
            }
        }

        // ---- Chrome ----
        public static string FindChromeExe()
        {
            string[] subKeys = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe"
            };
            RegistryKey[] roots = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey root in roots)
            {
                foreach (string sub in subKeys)
                {
                    try
                    {
                        using (RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string v = k.GetValue("") as string;
                            if (!string.IsNullOrEmpty(v) && File.Exists(v)) return v;
                        }
                    }
                    catch (Exception) { }
                }
            }
            string[] dirs = new string[]
            {
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("LocalAppData")
            };
            foreach (string d in dirs)
            {
                if (string.IsNullOrEmpty(d)) continue;
                string p = Path.Combine(d, @"Google\Chrome\Application\chrome.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        /// <summary>Chrome のウィンドウの現在位置から、ゲーム画面の範囲を更新する。見つからなければ保存済みの範囲を使う。</summary>
        public static bool RefreshRect()
        {
            if (!S.AutoRect) return false;
            IntPtr h = Native.FindGameWindow();
            Rectangle r;
            if (!Native.GetClientScreenRect(h, out r)) return false;
            if (r.Width < 100 || r.Height < 100) return false;
            bool changed = false;
            lock (S.Sync)
            {
                if (!S.HasRect || S.Rect != r)
                {
                    S.Rect = r;
                    S.HasRect = true;
                    changed = true;
                }
            }
            if (changed) S.Save();
            return true;
        }

        /// <summary>「Chromeに合わせる」。成功なら null、失敗なら理由を返す。</summary>
        public static string FitToChrome()
        {
            IntPtr h = Native.FindGameWindow();
            if (h == IntPtr.Zero)
                return "グラブルを開いた Chrome のウィンドウが見つかりません。「Chromeを開く」を押すか、Chrome でグラブルを開いてください。";
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int x = work.Left + WinX, y = work.Top + WinY;
            int w = Math.Min(WinW, work.Width - WinX);
            int hh = Math.Min(WinH, work.Height - WinY);
            Native.PlaceWindow(h, x, y, w, hh);
            Thread.Sleep(300);
            Rectangle r;
            if (!Native.GetClientScreenRect(h, out r) || r.Width < 100 || r.Height < 100)
                return "Chrome のウィンドウの大きさを取得できませんでした。もう一度試すか、「範囲を指定」で手動で指定してください。";
            lock (S.Sync)
            {
                S.AutoRect = true;
                S.Rect = r;
                S.HasRect = true;
            }
            S.Save();
            return null;
        }

        /// <summary>Chrome をアプリモードで開き、出てきたら合わせる。すでに開いていればそのウィンドウを使う。</summary>
        public static void LaunchChromeAsync(bool fit)
        {
            Thread t = new Thread(delegate()
            {
                try { LaunchChrome(fit); }
                catch (Exception ex) { Log.Write("Chrome の起動処理でエラー: " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        static void LaunchChrome(bool fit)
        {
            if (Native.FindGameWindow() != IntPtr.Zero)
            {
                ChromeStatus = "グラブルの Chrome ウィンドウを使っています。";
                Log.Write("グラブルの Chrome ウィンドウが見つかりました。二重には開かず、そのウィンドウを使います。");
                if (fit) RefreshRect();
                return;
            }
            string exe = FindChromeExe();
            if (exe == null)
            {
                ChromeStatus = "Chrome が見つかりません。Chrome を入れるか、手動で範囲を指定してください。";
                Log.Write("Chrome が見つかりませんでした。Google Chrome をインストールするか、「範囲を指定」で手動設定してください。");
                return;
            }
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int x = work.Left + WinX, y = work.Top + WinY;
            int w = Math.Min(WinW, work.Width - WinX);
            int hh = Math.Min(WinH, work.Height - WinY);
            string args = "--app=" + GameUrl + " --window-size=" + w.ToString(CultureInfo.InvariantCulture) + "," + hh.ToString(CultureInfo.InvariantCulture)
                + " --window-position=" + x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture);
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            Process.Start(psi);
            ChromeStatus = "Chrome を起動しています…";
            Log.Write("Chrome でグラブルを開きます。");

            IntPtr h = IntPtr.Zero;
            for (int i = 0; i < 40 && h == IntPtr.Zero; i++)
            {
                Thread.Sleep(500);
                h = Native.FindGameWindow();
            }
            if (h == IntPtr.Zero)
            {
                ChromeStatus = "Chrome のウィンドウを確認できませんでした。開いたら「Chromeに合わせる」を押してください。";
                Log.Write("Chrome のウィンドウを確認できませんでした。開いたあとに「Chromeに合わせる」を押してください。");
                return;
            }
            Thread.Sleep(1500);
            string err = FitToChrome();
            if (err == null)
            {
                ChromeStatus = "Chrome に合わせました。";
                Log.Write("Chrome に合わせました。");
            }
            else
            {
                ChromeStatus = err;
                Log.Write(err);
            }
        }

        // ---- 操作 ----
        static bool IsHttpUrl(string u)
        {
            Uri uri;
            if (!Uri.TryCreate(u, UriKind.Absolute, out uri)) return false;
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
        }

        public static bool ValidUrl(string u) { return IsHttpUrl(u); }

        /// <summary>ボタンを1回だけ実行する。</summary>
        public static bool ExecuteButton(BtnDef b, out string msg)
        {
            msg = "";
            if (b.Type == "url")
            {
                if (!IsHttpUrl(b.Arg)) { msg = "URL が正しくありません。"; return false; }
                if (Native.NavigateGameWindow(b.Arg))
                {
                    Log.Write("ボタン: " + b.Name + "（今のグラブルのウィンドウでURLを開きました）");
                    return true;
                }
                string exe = FindChromeExe();
                if (exe != null)
                {
                    ProcessStartInfo psi = new ProcessStartInfo(exe, "--app=" + b.Arg);
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                else
                {
                    Process.Start(new ProcessStartInfo(b.Arg) { UseShellExecute = true });
                }
                Log.Write("ボタン: " + b.Name + "（グラブルのウィンドウがなかったためURLを開きました）");
                return true;
            }

            RefreshRect();
            if (!S.HasRect) { msg = "ゲーム画面の範囲が未設定です。設定画面で「Chromeに合わせる」か「範囲を指定」を行ってください。"; return false; }
            Point center = S.ToAbs(5000, 5000);

            if (b.Type == "key")
            {
                if (!Native.SendKey(b.Arg, center)) { msg = "キーの指定が正しくありません。"; return false; }
                Log.Write("ボタン: " + b.Name + "（キー " + b.Arg + "）");
            }
            else
            {
                if (!b.HasPos) { msg = "「" + b.Name + "」のクリック位置が未設定です。設定画面で「位置を指定」してください。"; return false; }
                Native.ClickAt(S.ToAbs(b.Rx, b.Ry));
                Log.Write("ボタン: " + b.Name);
            }
            if (b.Watch || b.Id == "fullauto")
            {
                string err;
                if (!Watcher.Start(out err)) Log.Write("終了通知の監視は始めませんでした: " + err);
            }
            return true;
        }

        public static bool Tap(double fx, double fy, out string msg)
        {
            msg = "";
            RefreshRect();
            if (!S.HasRect) { msg = "ゲーム画面の範囲が未設定です。"; return false; }
            if (fx < 0 || fx > 1 || fy < 0 || fy > 1) { msg = "座標は 0〜1 で指定してください。"; return false; }
            Rectangle r = S.Rect;
            Point p = new Point(r.Left + (int)(fx * (r.Width - 1)), r.Top + (int)(fy * (r.Height - 1)));
            Native.ClickAt(p);
            Log.Write("タップ (" + fx.ToString("0.000", CultureInfo.InvariantCulture) + ", " + fy.ToString("0.000", CultureInfo.InvariantCulture) + ")");
            return true;
        }
    }

    /// <summary>ntfy への通知送信。</summary>
    public static class Notifier
    {
        static string EncodeHeader(string s)
        {
            return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";
        }

        /// <summary>通知を送る。失敗したら最大2回まで送り直す。</summary>
        public static bool Send(string title, string body)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)(3072 | 768 | 192); }
            catch (Exception) { }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://ntfy.sh/" + Uri.EscapeDataString(Core.S.Topic));
                    req.Method = "POST";
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.ContentType = "text/plain; charset=utf-8";
                    req.Headers["Title"] = EncodeHeader(title);
                    if (Core.ValidUrl(Core.S.ViewUrl))
                    {
                        string click = Core.S.ViewUrl;
                        if (click.IndexOf("token=", StringComparison.OrdinalIgnoreCase) < 0)
                            click += (click.IndexOf('?') >= 0 ? "&" : "?") + "token=" + Uri.EscapeDataString(Core.S.Token);
                        req.Headers["Click"] = click;
                    }
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) { s.Write(data, 0, data.Length); }
                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse()) { }
                    return true;
                }
                catch (Exception ex)
                {
                    string more = (attempt < 2) ? "。2秒後にもう一度送ります" : "。送信をあきらめました";
                    Log.Write("通知の送信に失敗しました（" + (attempt + 1) + "回目）: " + ex.Message + more);
                    if (attempt < 2) Thread.Sleep(2000);
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 戦闘終了の監視。通知のためだけに使い、検知しても画面の操作は一切しない。
    /// 開始はユーザーの操作（フルオートのボタン、または監視開始ボタン）のときだけ。
    /// </summary>
    public static class Watcher
    {
        public const int IntervalMs = 4000;
        public const int IgnoreMs = 10000;
        public const int TimeoutMs = 30 * 60 * 1000;

        static readonly object L = new object();
        static ManualResetEvent current;
        static int startTick;

        public static bool Running { get { lock (L) { return current != null; } } }

        public static int RemainingSec
        {
            get
            {
                lock (L)
                {
                    if (current == null) return 0;
                    int rem = TimeoutMs - unchecked(Environment.TickCount - startTick);
                    return rem < 0 ? 0 : rem / 1000;
                }
            }
        }

        public static bool Start(out string err)
        {
            err = null;
            if (!Core.S.HasMark)
            {
                err = "戦闘終了の目印が未登録です。設定画面で「目印を登録」してください。";
                return false;
            }
            int st;
            ManualResetEvent ev = new ManualResetEvent(false);
            lock (L)
            {
                if (current != null) current.Set();
                current = ev;
                st = Environment.TickCount;
                startTick = st;
            }
            Thread t = new Thread(delegate() { Loop(ev, st); });
            t.IsBackground = true;
            t.Start();
            Log.Write("終了通知の監視を開始しました（最長30分）");
            return true;
        }

        public static void Cancel()
        {
            lock (L)
            {
                if (current == null) return;
                current.Set();
                current = null;
            }
            Log.Write("終了通知の監視を取り消しました");
        }

        static bool Finish(ManualResetEvent ev)
        {
            lock (L)
            {
                if (current != ev) return false;
                current = null;
                return true;
            }
        }

        /// <summary>目印の点の今の色を調べる。</summary>
        public static bool CheckMark(out bool match, out string info)
        {
            match = false;
            info = "";
            Core.RefreshRect();
            if (!Core.S.HasRect || !Core.S.HasMark) { info = "範囲か目印が未設定です"; return false; }
            try
            {
                Point p = Core.S.ToAbs(Core.S.MarkRx, Core.S.MarkRy);
                Color c;
                using (Bitmap bmp = Native.Capture(new Rectangle(p.X, p.Y, 1, 1))) { c = bmp.GetPixel(0, 0); }
                int tol = Core.S.Tol;
                match = Math.Abs(c.R - Core.S.MarkR) <= tol && Math.Abs(c.G - Core.S.MarkG) <= tol && Math.Abs(c.B - Core.S.MarkB) <= tol;
                info = "今の色 (" + c.R + ", " + c.G + ", " + c.B + ") / 登録した色 (" + Core.S.MarkR + ", " + Core.S.MarkG + ", " + Core.S.MarkB + ") / 許容誤差 " + tol;
                return true;
            }
            catch (Exception ex)
            {
                info = "色を読み取れませんでした: " + ex.Message;
                return false;
            }
        }

        static void Loop(ManualResetEvent ev, int st)
        {
            int matches = 0;
            while (true)
            {
                if (ev.WaitOne(IntervalMs)) return;   // 取り消された
                int el = unchecked(Environment.TickCount - st);
                if (el >= TimeoutMs)
                {
                    if (Finish(ev)) Log.Write("30分たっても戦闘終了を検知できなかったため、監視を止めました（通知は送っていません）");
                    return;
                }
                if (el < IgnoreMs) continue;   // 開始直後は判定しない

                bool m;
                string info;
                if (!CheckMark(out m, out info)) { matches = 0; continue; }
                if (m) matches++; else matches = 0;
                if (matches >= 2)
                {
                    if (!Finish(ev)) return;
                    Log.Write("戦闘終了を検知しました。通知を送ります。");
                    if (Notifier.Send("グラブル", "グラブル：戦闘が終わりました")) Log.Write("通知を送りました。");
                    return;   // 通知のみ。画面の操作はしない
                }
            }
        }
    }
}
