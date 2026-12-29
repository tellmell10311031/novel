using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    /// <summary>処理を断った理由（HTTPのステータスと、利用者に見せる日本語メッセージ）。</summary>
    class RemoteException : Exception
    {
        public int Status;
        public RemoteException(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>
    /// クリック・キー入力・スクリーンショット。
    /// 1回の呼び出しで操作は1回だけ。繰り返し・タイマー・画面認識による判断は一切行わない。
    /// </summary>
    static class Input
    {
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        const uint MOUSEEVENTF_LEFTUP = 0x0004;
        const byte VK_F5 = 0x74;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const uint GA_ROOT = 2;
        const int SW_RESTORE = 9;

        // 連打・二重タップで意図しない2回クリックにならないようにする最短間隔（ミリ秒）
        const int MinIntervalMs = 400;

        static readonly object ActionLock = new object();
        static DateTime lastAction = DateTime.MinValue;

        /// <summary>座標をピクセルのまま扱うため、最初に1回だけ呼ぶ。</summary>
        public static void EnableDpiAwareness()
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
        }

        static void CheckInterval()
        {
            if ((DateTime.Now - lastAction).TotalMilliseconds < MinIntervalMs)
                throw new RemoteException(429, "操作の間隔が短すぎます。少し待ってからもう一度押してください");
            lastAction = DateTime.Now;
        }

        static IntPtr RootWindowAt(int x, int y)
        {
            POINT p;
            p.X = x;
            p.Y = y;
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return IntPtr.Zero;
            IntPtr root = GetAncestor(h, GA_ROOT);
            return root == IntPtr.Zero ? h : root;
        }

        static void BringToFront(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            IntPtr fg = GetForegroundWindow();
            if (fg != hwnd)
            {
                uint pid;
                uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
                uint me = GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
                SetForegroundWindow(hwnd);
                BringWindowToTop(hwnd);
                if (attached) AttachThreadInput(me, fgThread, false);
                Thread.Sleep(150);
            }
        }

        static void CheckOnScreen(int x, int y)
        {
            if (!SystemInformation.VirtualScreen.Contains(x, y))
                throw new RemoteException(409, "指定位置が画面の外です。モニター構成が変わった可能性があります。PC側で位置を指定し直してください");
        }

        /// <summary>絶対座標を1回だけクリックする。前面化 → クリック → カーソルを元の位置へ。</summary>
        public static void ClickAt(int x, int y)
        {
            lock (ActionLock)
            {
                CheckOnScreen(x, y);
                CheckInterval();
                IntPtr hwnd = RootWindowAt(x, y);
                if (hwnd == IntPtr.Zero) throw new RemoteException(409, "その位置にウィンドウが見つかりません");

                POINT old;
                GetCursorPos(out old);
                try
                {
                    BringToFront(hwnd);
                    SetCursorPos(x, y);
                    Thread.Sleep(30);
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(40);
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(50);
                }
                finally
                {
                    SetCursorPos(old.X, old.Y);
                }
            }
        }

        /// <summary>ゲーム画面範囲の中心にあるウィンドウを前面に出して、F5キーを1回だけ押す。</summary>
        public static void PressF5(Rectangle capture)
        {
            lock (ActionLock)
            {
                int cx = capture.X + capture.Width / 2;
                int cy = capture.Y + capture.Height / 2;
                CheckOnScreen(cx, cy);
                CheckInterval();
                IntPtr hwnd = RootWindowAt(cx, cy);
                if (hwnd == IntPtr.Zero) throw new RemoteException(409, "ゲーム画面のウィンドウが見つかりません");
                BringToFront(hwnd);
                keybd_event(VK_F5, 0, 0, UIntPtr.Zero);
                Thread.Sleep(40);
                keybd_event(VK_F5, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }

        /// <summary>指定範囲だけを切り取ったJPEG。幅が maxWidth を超えるときは縮小する。</summary>
        public static byte[] CaptureJpeg(Rectangle area, int maxWidth)
        {
            Rectangle r = Rectangle.Intersect(area, SystemInformation.VirtualScreen);
            if (r.Width <= 0 || r.Height <= 0)
                throw new RemoteException(409, "範囲が画面の外です。PC側で範囲を指定し直してください");

            using (Bitmap full = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
                }
                Bitmap send = full;
                bool scaled = false;
                if (maxWidth > 0 && full.Width > maxWidth)
                {
                    int h = Math.Max(1, (int)((long)full.Height * maxWidth / full.Width));
                    send = new Bitmap(maxWidth, h, PixelFormat.Format24bppRgb);
                    scaled = true;
                    using (Graphics g2 = Graphics.FromImage(send))
                    {
                        g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g2.DrawImage(full, 0, 0, maxWidth, h);
                    }
                }
                try
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        ImageCodecInfo jpeg = null;
                        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                            if (c.MimeType == "image/jpeg") jpeg = c;
                        using (EncoderParameters ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                            send.Save(ms, jpeg, ep);
                        }
                        return ms.ToArray();
                    }
                }
                finally
                {
                    if (scaled) send.Dispose();
                }
            }
        }
    }
}
