using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    /// <summary>Windows の API 呼び出しと、画面キャプチャ・クリック・キー送信。</summary>
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct NRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct NPoint { public int X, Y; }

        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out NRect r);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out NRect r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref NPoint p);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out NPoint p);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NPoint p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        const int SW_RESTORE = 9;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        const uint MOUSEEVENTF_LEFTUP = 0x0004;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const byte VK_MENU = 0x12;

        // 1回の操作が重ならないようにする
        static readonly object InputLock = new object();

        /// <summary>グラブルを開いている Chrome のウィンドウを探す。見つからなければ IntPtr.Zero。</summary>
        public static IntPtr FindGameWindow()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                StringBuilder cls = new StringBuilder(256);
                GetClassName(h, cls, 256);
                if (cls.ToString() != "Chrome_WidgetWin_1") return true;
                StringBuilder t = new StringBuilder(512);
                GetWindowText(h, t, 512);
                string title = t.ToString();
                if (title.IndexOf("グランブルーファンタジー", StringComparison.Ordinal) >= 0
                    || title.IndexOf("granblue", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>ウィンドウのクライアント領域（ページが表示される部分）を、画面の絶対座標で返す。</summary>
        public static bool GetClientScreenRect(IntPtr h, out Rectangle r)
        {
            r = Rectangle.Empty;
            if (h == IntPtr.Zero || IsIconic(h)) return false;
            NRect c;
            if (!GetClientRect(h, out c)) return false;
            NPoint p = new NPoint();
            if (!ClientToScreen(h, ref p)) return false;
            r = new Rectangle(p.X, p.Y, c.Right, c.Bottom);
            return r.Width > 0 && r.Height > 0;
        }

        /// <summary>最大化を解除して、決まった位置・大きさにそろえる。</summary>
        public static void PlaceWindow(IntPtr h, int x, int y, int w, int hgt)
        {
            if (IsIconic(h) || IsZoomed(h)) ShowWindow(h, SW_RESTORE);
            Thread.Sleep(200);
            SetWindowPos(h, IntPtr.Zero, x, y, w, hgt, SWP_NOZORDER | SWP_NOACTIVATE);
        }

        public static void BringToFront(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
            // Alt キーを一瞬押すと、前面化が許可されやすくなる
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            Thread.Sleep(150);
        }

        static IntPtr RootAt(Point pt)
        {
            NPoint p = new NPoint();
            p.X = pt.X;
            p.Y = pt.Y;
            IntPtr w = WindowFromPoint(p);
            if (w == IntPtr.Zero) return IntPtr.Zero;
            return GetAncestor(w, 2);   // GA_ROOT
        }

        /// <summary>操作の対象ウィンドウ。グラブルの Chrome があればそれ、なければその位置にあるウィンドウ。</summary>
        public static IntPtr TargetWindow(Point pt)
        {
            IntPtr h = FindGameWindow();
            if (h != IntPtr.Zero) return h;
            return RootAt(pt);
        }

        /// <summary>前面に出して、1回だけクリックし、マウスカーソルを元の位置に戻す。</summary>
        public static void ClickAt(Point pt)
        {
            lock (InputLock)
            {
                NPoint old = new NPoint();
                GetCursorPos(out old);
                try
                {
                    BringToFront(TargetWindow(pt));
                    SetCursorPos(pt.X, pt.Y);
                    Thread.Sleep(60);
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(40);
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(60);
                }
                finally
                {
                    SetCursorPos(old.X, old.Y);
                }
            }
        }

        /// <summary>キー名（例: F5, Enter, Ctrl+R）を調べる。</summary>
        public static bool ParseKey(string spec, List<byte> mods, out byte vk)
        {
            vk = 0;
            if (string.IsNullOrEmpty(spec)) return false;
            string[] parts = spec.Split(new char[] { '+' });
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) return false;
                bool last = (i == parts.Length - 1);
                string lower = t.ToLowerInvariant();
                if (!last)
                {
                    if (lower == "ctrl" || lower == "control") mods.Add(0x11);
                    else if (lower == "shift") mods.Add(0x10);
                    else if (lower == "alt") mods.Add(0x12);
                    else return false;
                    continue;
                }
                if (t.Length == 1 && t[0] >= '0' && t[0] <= '9') t = "D" + t;
                if (t.Length > 1 && char.IsDigit(t[0])) return false;
                try
                {
                    object o = Enum.Parse(typeof(Keys), t, true);
                    int code = (int)(Keys)o;
                    if (code <= 0 || code > 254) return false;
                    vk = (byte)code;
                    return true;
                }
                catch (ArgumentException) { return false; }
            }
            return false;
        }

        /// <summary>前面に出して、キーを1回だけ送る。</summary>
        public static bool SendKey(string spec, Point where)
        {
            List<byte> mods = new List<byte>();
            byte vk;
            if (!ParseKey(spec, mods, out vk)) return false;
            lock (InputLock)
            {
                BringToFront(TargetWindow(where));
                foreach (byte m in mods) keybd_event(m, 0, 0, UIntPtr.Zero);
                keybd_event(vk, 0, 0, UIntPtr.Zero);
                Thread.Sleep(40);
                keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                for (int i = mods.Count - 1; i >= 0; i--) keybd_event(mods[i], 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(60);
            }
            return true;
        }

        /// <summary>グラブルを開いている Chrome ウィンドウの中で、指定URLへ移動する。</summary>
        public static bool NavigateGameWindow(string url)
        {
            IntPtr h = FindGameWindow();
            if (h == IntPtr.Zero) return false;
            lock (InputLock)
            {
                BringToFront(h);
                // アドレス欄へ移動してURLを貼り付ける（新しいウィンドウは開かない）
                keybd_event(0x11, 0, 0, UIntPtr.Zero);       // Ctrl
                keybd_event(0x4C, 0, 0, UIntPtr.Zero);       // L
                Thread.Sleep(40);
                keybd_event(0x4C, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(0x11, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(250);

                string oldText = null;
                bool hadText = false;
                Thread clip = new Thread(delegate()
                {
                    try
                    {
                        if (Clipboard.ContainsText()) { oldText = Clipboard.GetText(); hadText = true; }
                        Clipboard.SetText(url);
                    }
                    catch (Exception) { }
                });
                clip.SetApartmentState(ApartmentState.STA);
                clip.Start();
                clip.Join();

                keybd_event(0x11, 0, 0, UIntPtr.Zero);       // Ctrl
                keybd_event(0x56, 0, 0, UIntPtr.Zero);       // V
                Thread.Sleep(40);
                keybd_event(0x56, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(0x11, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(150);
                keybd_event(0x0D, 0, 0, UIntPtr.Zero);       // Enter
                Thread.Sleep(40);
                keybd_event(0x0D, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(300);

                if (hadText)
                {
                    Thread restore = new Thread(delegate()
                    {
                        try { Clipboard.SetText(oldText); }
                        catch (Exception) { }
                    });
                    restore.SetApartmentState(ApartmentState.STA);
                    restore.Start();
                    restore.Join();
                }
            }
            return true;
        }

        public static Bitmap Capture(Rectangle r)
        {
            Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        public static byte[] EncodeJpeg(Bitmap src, int maxWidth)
        {
            Bitmap work = src;
            bool own = false;
            if (src.Width > maxWidth)
            {
                int h = (int)((long)src.Height * maxWidth / src.Width);
                work = new Bitmap(maxWidth, h, PixelFormat.Format24bppRgb);
                own = true;
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, maxWidth, h);
                }
            }
            try
            {
                ImageCodecInfo codec = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") codec = c;
                using (MemoryStream ms = new MemoryStream())
                {
                    if (codec != null)
                    {
                        EncoderParameters ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                        work.Save(ms, codec, ep);
                    }
                    else
                    {
                        work.Save(ms, ImageFormat.Jpeg);
                    }
                    return ms.ToArray();
                }
            }
            finally
            {
                if (own) work.Dispose();
            }
        }
    }
}
