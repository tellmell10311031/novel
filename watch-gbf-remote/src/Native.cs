using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // Windows API と、1回分の操作（前面化 → 1回クリック or F5 → カーソルを戻す）
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        const uint LEFTDOWN = 0x0002;
        const uint LEFTUP = 0x0004;
        const uint KEYUP = 0x0002;
        const byte VK_MENU = 0x12;
        const byte VK_F5 = 0x74;

        static string TitleOf(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(256);
            GetWindowText(h, sb, 256);
            return sb.ToString();
        }

        // 画面上の指定した場所にあるウィンドウのタイトル（なければ空）
        public static string TitleAt(int x, int y)
        {
            POINT p = new POINT();
            p.X = x;
            p.Y = y;
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return "";
            IntPtr root = GetAncestor(h, 2); // GA_ROOT
            if (root != IntPtr.Zero) h = root;
            return TitleOf(h);
        }

        static IntPtr FindWindow(string part)
        {
            if (string.IsNullOrEmpty(part)) return IntPtr.Zero;
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                string t = TitleOf(h);
                if (t.Length > 0 && t.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static void BringToFront(string target)
        {
            IntPtr h = FindWindow(target);
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
            // Alt を一瞬押すと、前面化が拒否されにくくなる
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);
            SetForegroundWindow(h);
            Thread.Sleep(150);
        }

        // 前面化 → 1回だけクリック → カーソルを元の位置に戻す
        public static void ClickOnce(string target, int x, int y)
        {
            POINT old;
            GetCursorPos(out old);
            BringToFront(target);
            SetCursorPos(x, y);
            Thread.Sleep(60);
            mouse_event(LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            mouse_event(LEFTUP, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            SetCursorPos(old.X, old.Y);
        }

        // 前面化 → F5 を1回押す
        public static void PressF5(string target)
        {
            BringToFront(target);
            keybd_event(VK_F5, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            keybd_event(VK_F5, 0, KEYUP, UIntPtr.Zero);
        }
    }
}
