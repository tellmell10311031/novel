using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // Windows API まわり。ここにある「クリック」「キー送信」は 1 回の呼び出しで 1 回だけ実行する。
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        const int SW_RESTORE = 9;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_SHOWWINDOW = 0x0040;
        const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        const uint MOUSEEVENTF_LEFTUP = 0x0004;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const byte VK_MENU = 0x12;

        public static string GetTitle(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetClass(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        // ウィンドウのクライアント領域（画面の絶対座標）。最小化中などで取れないときは false。
        public static bool TryGetClientArea(IntPtr h, out Rectangle area)
        {
            area = Rectangle.Empty;
            if (h == IntPtr.Zero || !IsWindow(h) || IsIconic(h)) return false;
            RECT r;
            if (!GetClientRect(h, out r)) return false;
            POINT p = new POINT();
            if (!ClientToScreen(h, ref p)) return false;
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w < 50 || ht < 50) return false;
            area = new Rectangle(p.X, p.Y, w, ht);
            return true;
        }

        // 最大化・最小化を解除して、決まった位置と大きさにそろえる。
        public static void RestoreAndMove(IntPtr h, int x, int y, int w, int ht)
        {
            ShowWindow(h, SW_RESTORE);
            SetWindowPos(h, IntPtr.Zero, x, y, w, ht, SWP_NOZORDER | SWP_SHOWWINDOW);
        }

        public static void BringToFront(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
            if (GetForegroundWindow() != h)
            {
                SetForegroundWindow(h);
                if (GetForegroundWindow() != h)
                {
                    // Windows の制限で前面にできないときは、Alt キーを一瞬押してから再試行する
                    keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
                    keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                    SetForegroundWindow(h);
                }
            }
            Thread.Sleep(150);
        }

        // 指定した画面上の点にあるウィンドウ（最上位）
        public static IntPtr RootWindowAt(int x, int y)
        {
            POINT p = new POINT();
            p.X = x; p.Y = y;
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return IntPtr.Zero;
            IntPtr root = GetAncestor(h, 2); // GA_ROOT
            return root != IntPtr.Zero ? root : h;
        }

        // 1 回だけクリックして、マウスカーソルを元の位置に戻す。
        public static void ClickOnce(IntPtr window, int x, int y)
        {
            POINT old;
            GetCursorPos(out old);
            try
            {
                BringToFront(window);
                SetCursorPos(x, y);
                Thread.Sleep(50);
                mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(30);
                mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(50);
            }
            finally
            {
                SetCursorPos(old.X, old.Y);
            }
        }

        // キーを 1 回だけ押す。
        public static void PressKeyOnce(IntPtr window, byte vk)
        {
            BringToFront(window);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        // ---- 画面の取得 ----
        public static Bitmap Capture(Rectangle r)
        {
            Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        public static Color GetPixel(int x, int y)
        {
            using (Bitmap bmp = new Bitmap(1, 1, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(x, y, 0, 0, new Size(1, 1), CopyPixelOperation.SourceCopy);
                }
                return bmp.GetPixel(0, 0);
            }
        }

        public static byte[] ToJpeg(Bitmap src, int maxWidth, long quality)
        {
            Bitmap use = src;
            bool own = false;
            try
            {
                if (src.Width > maxWidth)
                {
                    int h = (int)Math.Round((double)src.Height * maxWidth / src.Width);
                    use = new Bitmap(maxWidth, Math.Max(1, h), PixelFormat.Format24bppRgb);
                    own = true;
                    using (Graphics g = Graphics.FromImage(use))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, use.Width, use.Height);
                    }
                }
                ImageCodecInfo jpg = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") { jpg = c; break; }
                using (MemoryStream ms = new MemoryStream())
                {
                    if (jpg == null) { use.Save(ms, ImageFormat.Jpeg); }
                    else
                    {
                        EncoderParameters ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                        use.Save(ms, jpg, ep);
                    }
                    return ms.ToArray();
                }
            }
            finally
            {
                if (own) use.Dispose();
            }
        }
    }
}
