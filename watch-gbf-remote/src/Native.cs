using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace GbfRemote
{
    // Windows の API を呼ぶ部品。1回の呼び出しでクリックは1回だけ。繰り返しや待ち受けはしない。
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int x;
            public int y;
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

        const uint LEFTDOWN = 0x0002;
        const uint LEFTUP = 0x0004;
        const uint KEYUP = 0x0002;
        const byte VK_MENU = 0x12;
        const byte VK_F5 = 0x74;
        const uint GA_ROOT = 2;
        const int SW_RESTORE = 9;

        public static void EnableDpiAwareness()
        {
            try { SetProcessDPIAware(); }
            catch (EntryPointNotFoundException) { }
        }

        // 指定した画面座標にあるウィンドウを前面に出す
        static void BringToFront(int x, int y)
        {
            POINT p = new POINT();
            p.x = x;
            p.y = y;
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return;
            IntPtr root = GetAncestor(h, GA_ROOT);
            if (root != IntPtr.Zero) h = root;
            if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
            // Windows の制限で前面化に失敗することがあるので、Alt を一瞬押して許可を得る
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            SetForegroundWindow(h);
            keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);
            Thread.Sleep(150);
        }

        // 前面化 → 1回クリック → カーソルを元の位置に戻す
        public static void ClickOnce(int x, int y)
        {
            POINT old;
            GetCursorPos(out old);
            BringToFront(x, y);
            SetCursorPos(x, y);
            Thread.Sleep(40);
            mouse_event(LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            mouse_event(LEFTUP, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(60);
            SetCursorPos(old.x, old.y);
        }

        // 指定位置のウィンドウを前面にして F5 を1回押す
        public static void PressF5At(int x, int y)
        {
            BringToFront(x, y);
            keybd_event(VK_F5, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            keybd_event(VK_F5, 0, KEYUP, UIntPtr.Zero);
        }

        public static Bitmap Capture(Rectangle r)
        {
            Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
            }
            return bmp;
        }

        public static byte[] CaptureJpeg(Rectangle r)
        {
            using (Bitmap bmp = Capture(r))
            using (MemoryStream ms = new MemoryStream())
            {
                ImageCodecInfo jpeg = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                {
                    if (c.MimeType == "image/jpeg") jpeg = c;
                }
                if (jpeg == null)
                {
                    bmp.Save(ms, ImageFormat.Jpeg);
                }
                else
                {
                    using (EncoderParameters ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                        bmp.Save(ms, jpeg, ep);
                    }
                }
                return ms.ToArray();
            }
        }
    }
}
