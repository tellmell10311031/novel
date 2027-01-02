using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace GbfRemote
{
    // Chrome（アプリモード）との連携。起動・ウィンドウ探し・位置合わせ・ゲーム画面範囲の追従。
    public static class ChromeLink
    {
        static readonly object gate = new object();

        public static string Status = "未確認";
        public static bool StatusIsError;

        static void SetStatus(string text, bool error)
        {
            Status = text;
            StatusIsError = error;
            AppEvents.RaiseChanged();
        }

        // ---- chrome.exe を探す（レジストリの App Paths → 一般的なインストール先） ----
        public static string FindChromePath()
        {
            string[] keys = new string[] {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe" };
            RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            foreach (RegistryKey root in roots)
            {
                foreach (string k in keys)
                {
                    try
                    {
                        using (RegistryKey sub = root.OpenSubKey(k))
                        {
                            if (sub == null) continue;
                            string p = sub.GetValue(null) as string;
                            if (!string.IsNullOrEmpty(p))
                            {
                                p = p.Trim('"');
                                if (File.Exists(p)) return p;
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }
            string[] bases = new string[] {
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("LocalAppData") };
            foreach (string b in bases)
            {
                if (string.IsNullOrEmpty(b)) continue;
                string p = Path.Combine(b, @"Google\Chrome\Application\chrome.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        // ---- グラブルを開いている Chrome ウィンドウ ----
        static bool IsGameTitle(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            return t.IndexOf("グランブルーファンタジー", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("GRANBLUE", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("granbluefantasy", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static IntPtr FindGameWindow()
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h)) return true;
                if (Native.GetClass(h) != "Chrome_WidgetWin_1") return true;
                if (!IsGameTitle(Native.GetTitle(h))) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        // Chrome ウィンドウの今の位置からゲーム画面範囲を更新する（メモリ上のみ）。
        // 手動指定モードのとき、または見つからないときは何もせず、最後に保存した範囲をそのまま使う。
        public static bool RefreshArea()
        {
            AppSettings s = AppSettings.Cur;
            if (!s.AreaAuto) return false;
            IntPtr h = FindGameWindow();
            if (h == IntPtr.Zero) return false;
            Rectangle r;
            if (!Native.TryGetClientArea(h, out r)) return false;
            s.SetArea(r);
            return true;
        }

        // 操作の対象にするウィンドウ（Chrome が見つからなければ、ゲーム画面範囲の中央にあるウィンドウ）
        public static IntPtr TargetWindow()
        {
            IntPtr h = FindGameWindow();
            if (h != IntPtr.Zero) return h;
            Rectangle a = AppSettings.Cur.GetArea();
            if (AppSettings.AreaValid(a)) return Native.RootWindowAt(a.X + a.Width / 2, a.Y + a.Height / 2);
            return IntPtr.Zero;
        }

        // 「Chromeに合わせる」：最大化を解除して決まった位置・大きさにそろえ、ゲーム画面範囲を設定する。
        public static bool Fit(out string message)
        {
            lock (gate)
            {
                AppSettings s = AppSettings.Cur;
                IntPtr h = FindGameWindow();
                if (h == IntPtr.Zero)
                {
                    message = "グラブルを開いた Chrome のウィンドウが見つかりません。";
                    SetStatus(message, true);
                    return false;
                }
                Native.RestoreAndMove(h, s.ChromeX, s.ChromeY, s.ChromeW, s.ChromeH);
                Thread.Sleep(400);
                Rectangle r;
                if (!Native.TryGetClientArea(h, out r))
                {
                    message = "Chrome のウィンドウの大きさを取得できませんでした。";
                    SetStatus(message, true);
                    return false;
                }
                s.SetArea(r);
                s.AreaAuto = true;
                s.Save();
                message = "Chrome に合わせました。ゲーム画面の範囲: " + r.X + "," + r.Y + " " + r.Width + "x" + r.Height;
                SetStatus("Chrome に合わせました（ゲーム画面の範囲は Chrome に追従します）", false);
                return true;
            }
        }

        // ---- 起動 ----
        public static void LaunchAsync(bool fitAfterLaunch)
        {
            Thread t = new Thread(delegate() { LaunchWorker(fitAfterLaunch); });
            t.IsBackground = true;
            t.Start();
        }

        static void LaunchWorker(bool fitAfterLaunch)
        {
            try
            {
                AppSettings s = AppSettings.Cur;
                if (FindGameWindow() != IntPtr.Zero)
                {
                    Logger.Log("グラブルを開いた Chrome がすでにあるので、そのウィンドウを使います。");
                    if (RefreshArea()) SetStatus("すでに開いている Chrome を使っています", false);
                    else SetStatus("すでに開いている Chrome を使っています（範囲は手動指定のままです）", false);
                    return;
                }

                string path = FindChromePath();
                if (path == null)
                {
                    string msg = "Chrome が見つかりません。Chrome をインストールするか、手動でゲーム画面を開いて「範囲を手動で指定」を使ってください。";
                    Logger.Log(msg);
                    SetStatus(msg, true);
                    return;
                }

                string args = "--app=" + AppSettings.GameUrl
                    + " --window-size=" + s.ChromeW + "," + s.ChromeH
                    + " --window-position=" + s.ChromeX + "," + s.ChromeY;
                ProcessStartInfo psi = new ProcessStartInfo(path, args);
                psi.UseShellExecute = false;
                Process.Start(psi);
                Logger.Log("Chrome をアプリモードで起動しました。");
                SetStatus("Chrome を起動しています…", false);

                // ウィンドウが出るまで待つ（最大 30 秒）
                IntPtr h = IntPtr.Zero;
                for (int i = 0; i < 60 && h == IntPtr.Zero; i++)
                {
                    Thread.Sleep(500);
                    h = FindGameWindow();
                }
                if (h == IntPtr.Zero)
                {
                    string msg = "Chrome のウィンドウが見つかりませんでした。「Chromeに合わせる」で、もう一度試せます。";
                    Logger.Log(msg);
                    SetStatus(msg, true);
                    return;
                }
                if (!fitAfterLaunch) return;
                Thread.Sleep(1000);
                string result;
                bool ok = Fit(out result);
                Logger.Log(ok ? result : result + " 「Chromeに合わせる」で、もう一度試せます。");
            }
            catch (Exception ex)
            {
                string msg = "Chrome の起動に失敗しました（" + ex.GetType().Name + "）。";
                Logger.Log(msg);
                SetStatus(msg, true);
            }
        }
    }
}
