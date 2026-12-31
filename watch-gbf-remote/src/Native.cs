using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace GbfRemote
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public int X;
        public int Y;
    }

    // Windows の API をまとめたもの。クリックは ClickAt() の中で必ず 1 回だけ。
    internal static class Native
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint p);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint p);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int cmd);

        private const uint LEFTDOWN = 0x0002;
        private const uint LEFTUP = 0x0004;
        private const uint KEYUP = 0x0002;
        private const byte VK_MENU = 0x12;
        private const uint GA_ROOT = 2;
        private const int SW_RESTORE = 9;

        public static void EnableDpiAwareness()
        {
            try
            {
                SetProcessDPIAware();
            }
            catch (Exception)
            {
            }
        }

        // 指定した座標にあるウィンドウを前面に出す
        public static void BringToFront(int x, int y)
        {
            NativePoint p = new NativePoint();
            p.X = x;
            p.Y = y;
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return;
            IntPtr root = GetAncestor(h, GA_ROOT);
            if (root == IntPtr.Zero) root = h;
            if (IsIconic(root)) ShowWindow(root, SW_RESTORE);
            if (GetForegroundWindow() == root) return;
            // Alt を一瞬押すと、前面化が拒否されにくくなる
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);
            SetForegroundWindow(root);
            Thread.Sleep(150);
        }

        // 前面化 → 1回クリック → カーソルを元に戻す
        public static void ClickAt(int x, int y)
        {
            NativePoint old;
            GetCursorPos(out old);
            BringToFront(x, y);
            SetCursorPos(x, y);
            Thread.Sleep(40);
            mouse_event(LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            mouse_event(LEFTUP, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(60);
            SetCursorPos(old.X, old.Y);
        }

        // 前面化 → キーを 1 回押す（F1〜F12 のみ）
        public static bool PressFunctionKey(string key, int x, int y)
        {
            int n;
            if (key == null || key.Length < 2 || key[0] != 'F' || !int.TryParse(key.Substring(1), out n) || n < 1 || n > 12)
            {
                return false;
            }
            byte vk = (byte)(0x70 + n - 1);
            BringToFront(x, y);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            keybd_event(vk, 0, KEYUP, UIntPtr.Zero);
            return true;
        }

        public static Bitmap Capture(Rectangle r)
        {
            Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            }
            return b;
        }

        public static byte[] ToJpeg(Bitmap bmp, int maxWidth)
        {
            Bitmap work = bmp;
            bool own = false;
            if (bmp.Width > maxWidth)
            {
                int h = (int)Math.Round(bmp.Height * (double)maxWidth / bmp.Width);
                work = new Bitmap(maxWidth, Math.Max(1, h), PixelFormat.Format24bppRgb);
                own = true;
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bmp, 0, 0, work.Width, work.Height);
                }
            }
            try
            {
                ImageCodecInfo codec = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                {
                    if (c.MimeType == "image/jpeg")
                    {
                        codec = c;
                        break;
                    }
                }
                using (MemoryStream ms = new MemoryStream())
                using (EncoderParameters ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 75L);
                    work.Save(ms, codec, ep);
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
