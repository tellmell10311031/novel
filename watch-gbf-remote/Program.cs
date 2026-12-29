// Watch GBF Remote
// Apple Watch のショートカットから、PC 上の決めた場所を「1リクエスト＝1回だけ」クリックするリモコン。
// 自動周回・自動繰り返し・タイマー・画面認識による判断は実装しない（手動操作専用）。
// C# 5 構文のみ / .NET Framework 標準のみ。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    // ===== Win32 =====
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const byte VK_MENU = 0x12;
        public const int SW_RESTORE = 9;
        public const uint GA_ROOT = 2;
    }

    // ===== 設定 =====
    class ButtonDef
    {
        public string Id;     // URL に使う半角英数字（例: fullauto）
        public string Name;   // 画面に出す名前
        public int X = -1;    // クリック位置（絶対座標）。-1 は未指定
        public int Y = -1;
        public string Key;    // 空でなければクリックの代わりにこのキーを送る（例: F5）
    }

    class Settings
    {
        public int Port = 38765;
        public string Token = "";
        public string WindowTitle = "グランブルーファンタジー";
        public Rectangle ShotRect = Rectangle.Empty;
        public Rectangle ScreenBounds = Rectangle.Empty; // 位置を指定した時のモニター構成
        public List<ButtonDef> Buttons = new List<ButtonDef>();
        public bool FirstRun;

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            bool loaded = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = raw.Substring(0, eq);
                        string v = raw.Substring(eq + 1);
                        if (k == "port") { int p; if (int.TryParse(v, out p) && p > 0 && p < 65536) s.Port = p; }
                        else if (k == "token") s.Token = v.Trim();
                        else if (k == "window") s.WindowTitle = v;
                        else if (k == "screen") s.ScreenBounds = ParseRect(v);
                        else if (k == "shot") s.ShotRect = ParseRect(v);
                        else if (k == "btn")
                        {
                            string[] f = v.Split('\t');
                            if (f.Length >= 5)
                            {
                                ButtonDef b = new ButtonDef();
                                b.Id = f[0]; b.Name = f[1];
                                int.TryParse(f[2], out b.X);
                                int.TryParse(f[3], out b.Y);
                                b.Key = f[4];
                                s.Buttons.Add(b);
                            }
                        }
                    }
                    loaded = true;
                }
            }
            catch (Exception) { }

            if (!loaded) s.FirstRun = true;
            if (s.Buttons.Count == 0)
            {
                s.Buttons.Add(NewButton("fullauto", "フルオート", ""));
                s.Buttons.Add(NewButton("next", "次へ", ""));
                s.Buttons.Add(NewButton("reload", "リロード(F5)", "F5"));
            }
            if (s.Token.Length < 16) { s.Token = NewToken(); s.FirstRun = true; }
            if (loaded) s.Save();
            return s;
        }

        public static ButtonDef NewButton(string id, string name, string key)
        {
            ButtonDef b = new ButtonDef();
            b.Id = id; b.Name = name; b.Key = key;
            return b;
        }

        static Rectangle ParseRect(string v)
        {
            string[] p = v.Split(',');
            int x, y, w, h;
            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y)
                && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                return new Rectangle(x, y, w, h);
            return Rectangle.Empty;
        }

        static string RectStr(Rectangle r)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        }

        public static string NewToken()
        {
            byte[] b = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) { rng.GetBytes(b); }
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("port=" + Port);
            sb.AppendLine("token=" + Token);
            sb.AppendLine("window=" + WindowTitle);
            sb.AppendLine("screen=" + RectStr(ScreenBounds));
            sb.AppendLine("shot=" + RectStr(ShotRect));
            foreach (ButtonDef b in Buttons)
                sb.AppendLine("btn=" + b.Id + "\t" + b.Name + "\t" + b.X + "\t" + b.Y + "\t" + (b.Key ?? ""));
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }

        public ButtonDef Find(string id)
        {
            foreach (ButtonDef b in Buttons)
                if (string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase)) return b;
            return null;
        }
    }

    // ===== クリック / キー実行（1回呼ばれたら1回だけ実行する） =====
    static class Actions
    {
        static readonly object gate = new object();
        static DateTime last = DateTime.MinValue;

        static IntPtr FindWindowByTitle(string part)
        {
            if (string.IsNullOrEmpty(part)) return IntPtr.Zero;
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h)) return true;
                int len = Native.GetWindowTextLength(h);
                if (len <= 0) return true;
                StringBuilder sb = new StringBuilder(len + 1);
                Native.GetWindowText(h, sb, sb.Capacity);
                if (sb.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static void BringToFront(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
            // Alt を一瞬押すと SetForegroundWindow が通りやすくなる
            Native.keybd_event(Native.VK_MENU, 0, 0, UIntPtr.Zero);
            Native.SetForegroundWindow(h);
            Native.keybd_event(Native.VK_MENU, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(150);
        }

        // 戻り値: null なら成功、文字列ならエラー内容
        public static string Run(Settings s, ButtonDef b)
        {
            lock (gate)
            {
                // 連打・二重送信の保護（自動連続実行のための仕組みではない）
                if ((DateTime.Now - last).TotalMilliseconds < 400) return "busy";
                last = DateTime.Now;

                bool isKey = !string.IsNullOrEmpty(b.Key);
                IntPtr hwnd = FindWindowByTitle(s.WindowTitle);

                if (isKey)
                {
                    if (hwnd == IntPtr.Zero) return "window-not-found";
                    byte vk = KeyToVk(b.Key);
                    if (vk == 0) return "unsupported-key";
                    BringToFront(hwnd);
                    Native.keybd_event(vk, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(30);
                    Native.keybd_event(vk, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                    return null;
                }

                if (b.X < 0 || b.Y < 0) return "position-not-set";
                if (!SystemInformation.VirtualScreen.Contains(b.X, b.Y)) return "position-out-of-screen";

                if (hwnd == IntPtr.Zero)
                {
                    // ウィンドウ名が見つからない時は、指定した位置にあるウィンドウを対象にする
                    Native.POINT pt; pt.X = b.X; pt.Y = b.Y;
                    IntPtr w = Native.WindowFromPoint(pt);
                    if (w != IntPtr.Zero) hwnd = Native.GetAncestor(w, Native.GA_ROOT);
                }
                if (hwnd != IntPtr.Zero) BringToFront(hwnd);

                Native.POINT orig;
                Native.GetCursorPos(out orig);
                Native.SetCursorPos(b.X, b.Y);
                Thread.Sleep(40);
                Native.mouse_event(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(40);
                Native.mouse_event(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(60);
                Native.SetCursorPos(orig.X, orig.Y); // カーソルを元に戻す
                return null;
            }
        }

        static byte KeyToVk(string key)
        {
            string k = key.Trim().ToUpperInvariant();
            if (k.Length >= 2 && k[0] == 'F')
            {
                int n;
                if (int.TryParse(k.Substring(1), out n) && n >= 1 && n <= 12) return (byte)(0x70 + n - 1);
            }
            return 0;
        }

        public static byte[] Screenshot(Rectangle r)
        {
            using (Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                }
                ImageCodecInfo codec = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") codec = c;
                using (MemoryStream ms = new MemoryStream())
                {
                    if (codec != null)
                    {
                        EncoderParameters ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                        bmp.Save(ms, codec, ep);
                    }
                    else bmp.Save(ms, ImageFormat.Jpeg);
                    return ms.ToArray();
                }
            }
        }
    }

    // ===== 簡易 HTTP サーバー（管理者権限・URL 予約が不要なので TcpListener を使う） =====
    class HttpServer
    {
        readonly Settings settings;
        readonly Action<string> log;
        TcpListener listener;
        Thread thread;
        volatile bool stopping;

        public HttpServer(Settings s, Action<string> logger) { settings = s; log = logger; }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, settings.Port);
            listener.Start();
            stopping = false;
            thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (!stopping)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { return; }
                ThreadPool.QueueUserWorkItem(delegate(object o) { Handle((TcpClient)o); }, c);
            }
        }

        void Handle(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = 5000;
                c.SendTimeout = 5000;
                string remote = "?";
                try { remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString(); } catch (Exception) { }
                NetworkStream ns = c.GetStream();

                // ヘッダーを読む
                MemoryStream buf = new MemoryStream();
                byte[] tmp = new byte[2048];
                int headerEnd = -1;
                while (headerEnd < 0 && buf.Length < 16384)
                {
                    int n = ns.Read(tmp, 0, tmp.Length);
                    if (n <= 0) break;
                    buf.Write(tmp, 0, n);
                    headerEnd = FindHeaderEnd(buf.ToArray());
                }
                if (headerEnd < 0) return;

                byte[] all = buf.ToArray();
                string head = Encoding.ASCII.GetString(all, 0, headerEnd);
                string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                string[] rl = lines[0].Split(' ');
                if (rl.Length < 2) { Respond(ns, 400, "application/json", Json(false, "bad-request")); return; }
                string method = rl[0].ToUpperInvariant();
                string target = rl[1];

                Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int ix = lines[i].IndexOf(':');
                    if (ix > 0) headers[lines[i].Substring(0, ix).Trim()] = lines[i].Substring(ix + 1).Trim();
                }

                // 本文は使わないが、読み捨てて接続を綺麗に閉じる
                string cl;
                int clen;
                if (headers.TryGetValue("Content-Length", out cl) && int.TryParse(cl, out clen) && clen > 0 && clen < 65536)
                {
                    int have = all.Length - (headerEnd + 4);
                    while (have < clen)
                    {
                        int n = ns.Read(tmp, 0, tmp.Length);
                        if (n <= 0) break;
                        have += n;
                    }
                }

                string path = target;
                string query = "";
                int q = target.IndexOf('?');
                if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                Dictionary<string, string> qs = ParseQuery(query);

                // 認証（ヘッダー X-Token / Authorization: Bearer / クエリ token）
                string given = "";
                if (!headers.TryGetValue("X-Token", out given))
                {
                    string auth;
                    given = "";
                    if (headers.TryGetValue("Authorization", out auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                        given = auth.Substring(7).Trim();
                }
                if (given == "" && qs.ContainsKey("token")) given = qs["token"];
                if (!TokenEquals(given, settings.Token))
                {
                    log(remote + " から合言葉が違うリクエストを拒否しました");
                    Respond(ns, 401, "application/json", Json(false, "unauthorized"));
                    return;
                }

                if (path == "/ping" && method == "GET")
                {
                    Respond(ns, 200, "application/json", Json(true, "pong"));
                }
                else if (path == "/click")
                {
                    if (method != "POST") { Respond(ns, 405, "application/json", Json(false, "use-post")); return; }
                    string id;
                    qs.TryGetValue("button", out id);
                    ButtonDef b = id == null ? null : settings.Find(id);
                    if (b == null)
                    {
                        log(remote + " 不明なボタン: " + id);
                        Respond(ns, 404, "application/json", Json(false, "unknown-button"));
                        return;
                    }
                    string err = Actions.Run(settings, b);
                    if (err == null)
                    {
                        log(b.Name + " を実行しました (" + remote + ")");
                        Respond(ns, 200, "application/json", Json(true, "clicked"));
                    }
                    else
                    {
                        log(b.Name + " は実行できませんでした: " + ErrorText(err) + " (" + remote + ")");
                        Respond(ns, err == "busy" ? 429 : 409, "application/json", Json(false, err));
                    }
                }
                else if (path == "/screenshot" && method == "GET")
                {
                    Rectangle r = settings.ShotRect;
                    if (r.Width < 10 || r.Height < 10)
                    {
                        log("スクリーンショットの範囲が未指定です (" + remote + ")");
                        Respond(ns, 409, "application/json", Json(false, "shot-rect-not-set"));
                        return;
                    }
                    byte[] jpg = Actions.Screenshot(r);
                    log("スクリーンショットを返しました (" + remote + ")");
                    Respond(ns, 200, "image/jpeg", jpg);
                }
                else
                {
                    Respond(ns, 404, "application/json", Json(false, "not-found"));
                }
            }
            catch (Exception ex)
            {
                try { log("リクエスト処理でエラー: " + ex.Message); } catch (Exception) { }
            }
            finally
            {
                try { c.Close(); } catch (Exception) { }
            }
        }

        public static string ErrorText(string code)
        {
            switch (code)
            {
                case "busy": return "短時間に続けて受け付けたため無視しました";
                case "window-not-found": return "ゲームのウィンドウが見つかりません";
                case "position-not-set": return "クリック位置が未指定です";
                case "position-out-of-screen": return "位置が画面の外です（指定し直してください）";
                case "unsupported-key": return "未対応のキーです";
            }
            return code;
        }

        static int FindHeaderEnd(byte[] d)
        {
            for (int i = 0; i + 3 < d.Length; i++)
                if (d[i] == 13 && d[i + 1] == 10 && d[i + 2] == 13 && d[i + 3] == 10) return i;
            return -1;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = eq < 0 ? part : part.Substring(0, eq);
                string v = eq < 0 ? "" : part.Substring(eq + 1);
                try { d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' ')); }
                catch (Exception) { }
            }
            return d;
        }

        static bool TokenEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length || b.Length == 0) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        static byte[] Json(bool ok, string msg)
        {
            return Encoding.UTF8.GetBytes("{\"ok\":" + (ok ? "true" : "false") + ",\"message\":\"" + msg + "\"}");
        }

        static void Respond(NetworkStream ns, int code, string type, byte[] body)
        {
            string reason = code == 200 ? "OK" : "Error";
            string head = "HTTP/1.1 " + code + " " + reason + "\r\n"
                + "Content-Type: " + type + "\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            ns.Write(h, 0, h.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }

    // ===== 画面全体の半透明オーバーレイ（位置 / 範囲の指定） =====
    class Overlay : Form
    {
        readonly bool rectMode;
        Point start;
        Point current;
        bool dragging;
        public bool Accepted;
        public Rectangle Result = Rectangle.Empty;

        public Overlay(bool rectMode, string hint)
        {
            this.rectMode = rectMode;
            this.hint = hint;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            BackColor = Color.Black;
            Opacity = 0.4;
            TopMost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
        }

        readonly string hint;

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { Close(); return; }
            if (!rectMode)
            {
                Point p = Cursor.Position;
                Result = new Rectangle(p.X, p.Y, 0, 0);
                Accepted = true;
                Close();
                return;
            }
            dragging = true;
            start = e.Location;
            current = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) { current = e.Location; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!rectMode || !dragging) return;
            dragging = false;
            Rectangle r = Normalize(start, current);
            if (r.Width >= 10 && r.Height >= 10)
            {
                r.Offset(Bounds.Location);
                Result = r;
                Accepted = true;
            }
            Close();
        }

        static Rectangle Normalize(Point a, Point b)
        {
            return new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (Font f = new Font("Meiryo UI", 16f))
            {
                e.Graphics.DrawString(hint, f, Brushes.White, 40, 40);
            }
            if (dragging)
            {
                Rectangle r = Normalize(start, current);
                using (Pen p = new Pen(Color.White, 2f)) { e.Graphics.DrawRectangle(p, r); }
            }
        }
    }

    // ===== 小さな入力ダイアログ =====
    class PromptForm : Form
    {
        public TextBox Box1;
        public TextBox Box2;

        public PromptForm(string title, string label1, string value1, string label2, string value2)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = new Font("Meiryo UI", 9f);
            ClientSize = new Size(360, label2 == null ? 110 : 170);
            BackColor = Color.White;

            Label l1 = new Label(); l1.Text = label1; l1.Left = 12; l1.Top = 12; l1.Width = 336;
            Box1 = new TextBox(); Box1.Text = value1; Box1.Left = 12; Box1.Top = 34; Box1.Width = 336;
            Controls.Add(l1); Controls.Add(Box1);
            int y = 70;
            if (label2 != null)
            {
                Label l2 = new Label(); l2.Text = label2; l2.Left = 12; l2.Top = 70; l2.Width = 336;
                Box2 = new TextBox(); Box2.Text = value2; Box2.Left = 12; Box2.Top = 92; Box2.Width = 336;
                Controls.Add(l2); Controls.Add(Box2);
                y = 130;
            }
            Button ok = new Button(); ok.Text = "OK"; ok.Left = 192; ok.Top = y; ok.Width = 75;
            ok.DialogResult = DialogResult.OK; ok.FlatStyle = FlatStyle.Flat;
            Button ng = new Button(); ng.Text = "キャンセル"; ng.Left = 273; ng.Top = y; ng.Width = 75;
            ng.DialogResult = DialogResult.Cancel; ng.FlatStyle = FlatStyle.Flat;
            Controls.Add(ok); Controls.Add(ng);
            AcceptButton = ok; CancelButton = ng;
        }
    }

    // ===== 設定画面 =====
    class MainForm : Form
    {
        static readonly Color Ink = Color.FromArgb(33, 37, 41);
        static readonly Color Muted = Color.FromArgb(108, 117, 125);
        static readonly Color Line = Color.FromArgb(206, 212, 218);
        static readonly Color Warn = Color.FromArgb(176, 42, 55); // 意味のある色: 警告・未設定のみ

        Settings settings;
        HttpServer server;
        Label lblStatus, lblAddr, lblShot;
        TextBox txtToken, txtWindow, txtPort, txtLog;
        ListView list;
        Button btnPick;

        public MainForm(Settings s)
        {
            settings = s;
            Text = "Watch GBF Remote";
            Font = new Font("Meiryo UI", 9f);
            BackColor = Color.White;
            ForeColor = Ink;
            ClientSize = new Size(640, 640);
            MinimumSize = new Size(560, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BuildUi();
            Shown += delegate { OnFirstShown(); };
            FormClosing += delegate { if (server != null) server.Stop(); };
        }

        Button MakeButton(string text, int x, int y, int w, bool primary, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text; b.Left = x; b.Top = y; b.Width = w; b.Height = 28;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            if (primary)
            {
                b.BackColor = Ink; b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Ink;
            }
            else
            {
                b.BackColor = Color.White; b.ForeColor = Ink;
                b.FlatAppearance.BorderColor = Line;
            }
            b.Click += onClick;
            Controls.Add(b);
            return b;
        }

        Label MakeLabel(string text, int x, int y, int w, bool muted)
        {
            Label l = new Label();
            l.Text = text; l.Left = x; l.Top = y; l.Width = w; l.AutoSize = false; l.Height = 20;
            if (muted) l.ForeColor = Muted;
            Controls.Add(l);
            return l;
        }

        TextBox MakeText(int x, int y, int w, bool readOnly)
        {
            TextBox t = new TextBox();
            t.Left = x; t.Top = y; t.Width = w; t.ReadOnly = readOnly;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Color.White;
            Controls.Add(t);
            return t;
        }

        void BuildUi()
        {
            lblStatus = MakeLabel("", 16, 14, 608, false);
            lblStatus.Font = new Font("Meiryo UI", 10f, FontStyle.Bold);
            lblAddr = MakeLabel("", 16, 38, 608, true);

            MakeLabel("合言葉（トークン）", 16, 70, 200, true);
            txtToken = MakeText(16, 92, 400, true);
            txtToken.Text = settings.Token;
            MakeButton("コピー", 426, 90, 80, false, delegate { Clipboard.SetText(settings.Token); Log("合言葉をコピーしました"); });
            MakeButton("再生成", 512, 90, 80, false, delegate { RegenerateToken(); });

            MakeLabel("ゲームのウィンドウ名（一部でOK）", 16, 128, 300, true);
            txtWindow = MakeText(16, 150, 400, false);
            txtWindow.Text = settings.WindowTitle;
            MakeLabel("ポート", 436, 128, 100, true);
            txtPort = MakeText(436, 150, 70, false);
            txtPort.Text = settings.Port.ToString();
            MakeButton("適用", 512, 148, 80, false, delegate { ApplyBasic(); });

            MakeLabel("ボタン（1回の操作 = 1回のクリック）", 16, 190, 400, true);
            list = new ListView();
            list.Left = 16; list.Top = 212; list.Width = 608; list.Height = 130;
            list.View = View.Details; list.FullRowSelect = true; list.MultiSelect = false;
            list.HideSelection = false; list.BorderStyle = BorderStyle.FixedSingle;
            list.Columns.Add("名前", 150);
            list.Columns.Add("ID（URLに使う）", 130);
            list.Columns.Add("動作", 150);
            list.Columns.Add("状態", 160);
            Controls.Add(list);

            btnPick = MakeButton("位置を指定", 16, 350, 110, true, delegate { PickPosition(); });
            MakeButton("名前変更", 134, 350, 90, false, delegate { RenameButton(); });
            MakeButton("追加", 232, 350, 70, false, delegate { AddButton(); });
            MakeButton("削除", 310, 350, 70, false, delegate { DeleteButton(); });

            MakeLabel("スクリーンショットの範囲（ゲーム画面）", 16, 392, 400, true);
            lblShot = MakeLabel("", 16, 414, 400, false);
            MakeButton("範囲を指定", 426, 410, 80, false, delegate { PickShotRect(); });
            MakeButton("確認", 512, 410, 80, false, delegate { PreviewShot(); });

            MakeLabel("ログ", 16, 452, 200, true);
            txtLog = new TextBox();
            txtLog.Left = 16; txtLog.Top = 474; txtLog.Width = 608; txtLog.Height = 150;
            txtLog.Multiline = true; txtLog.ReadOnly = true; txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BorderStyle = BorderStyle.FixedSingle; txtLog.BackColor = Color.White;
            txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtLog);

            list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            RefreshList();
            RefreshShot();
        }

        // ---- ログ（どのスレッドからでも呼べる） ----
        public void Log(string msg)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Log), msg); } catch (Exception) { }
                return;
            }
            txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + msg + "\r\n");
        }

        void OnFirstShown()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            if (settings.ScreenBounds != Rectangle.Empty && settings.ScreenBounds != vs)
            {
                foreach (ButtonDef b in settings.Buttons) { b.X = -1; b.Y = -1; }
                settings.ShotRect = Rectangle.Empty;
                settings.ScreenBounds = vs;
                settings.Save();
                RefreshList(); RefreshShot();
                MessageBox.Show(this,
                    "モニターの構成が前回と変わっていたため、クリック位置とスクリーンショット範囲をリセットしました。\r\nもう一度「位置を指定」「範囲を指定」を行ってください。",
                    "モニター構成が変わりました", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (settings.FirstRun)
            {
                MessageBox.Show(this,
                    "はじめに（Windows ファイアウォールについて）\r\n\r\n" +
                    "この後、Windows から「ネットワークへのアクセスを許可しますか？」と表示されることがあります。\r\n" +
                    "iPhone から接続するには許可が必要です。表示されたら「プライベート ネットワーク」にチェックして許可してください。\r\n" +
                    "（Tailscale 経由の接続が拒否される場合は、READMEの手順で確認してください）\r\n\r\n" +
                    "このアプリは Windows の設定を勝手に変更しません。\r\n" +
                    "インターネットへ直接公開せず、Tailscale 経由でのみ使ってください。",
                    "初回のご案内", MessageBoxButtons.OK, MessageBoxIcon.Information);
                settings.FirstRun = false;
                settings.ScreenBounds = vs;
                settings.Save();
            }
            StartServer();
        }

        void StartServer()
        {
            if (server != null) server.Stop();
            server = new HttpServer(settings, Log);
            try
            {
                server.Start();
                lblStatus.Text = "待ち受け中（ポート " + settings.Port + "）";
                lblStatus.ForeColor = Ink;
                Log("待ち受けを開始しました（ポート " + settings.Port + "）");
            }
            catch (Exception ex)
            {
                lblStatus.Text = "待ち受けを開始できません";
                lblStatus.ForeColor = Warn;
                Log("開始エラー: " + ex.Message + "  ポート番号を変えて「適用」を押してください");
            }
            lblAddr.Text = AddressText();
        }

        string AddressText()
        {
            string ts = null;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] a = ua.Address.GetAddressBytes();
                        if (a[0] == 100 && a[1] >= 64 && a[1] <= 127) ts = ua.Address.ToString();
                    }
                }
            }
            catch (Exception) { }
            if (ts == null) return "Tailscale の IP が見つかりません（Tailscale を起動してログインしてください）";
            return "PC の Tailscale IP: " + ts + "   →   http://" + ts + ":" + settings.Port + "/ping";
        }

        void ApplyBasic()
        {
            int p;
            if (!int.TryParse(txtPort.Text, out p) || p < 1024 || p > 65535)
            {
                MessageBox.Show(this, "ポートは 1024〜65535 の数字で入力してください。", "入力エラー");
                return;
            }
            bool portChanged = p != settings.Port;
            settings.Port = p;
            settings.WindowTitle = txtWindow.Text.Trim();
            settings.Save();
            Log("設定を保存しました");
            if (portChanged || lblStatus.ForeColor == Warn) StartServer();
        }

        void RegenerateToken()
        {
            DialogResult r = MessageBox.Show(this,
                "合言葉を作り直します。iPhone のショートカットの合言葉も、すべて新しいものに書き換える必要があります。\r\nよろしいですか？",
                "合言葉の再生成", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (r != DialogResult.OK) return;
            settings.Token = Settings.NewToken();
            settings.Save();
            txtToken.Text = settings.Token;
            Log("合言葉を再生成しました");
        }

        // ---- ボタン一覧 ----
        void RefreshList()
        {
            list.Items.Clear();
            foreach (ButtonDef b in settings.Buttons)
            {
                bool isKey = !string.IsNullOrEmpty(b.Key);
                ListViewItem it = new ListViewItem(b.Name);
                it.SubItems.Add(b.Id);
                it.SubItems.Add(isKey ? "キー " + b.Key : "クリック");
                string state;
                if (isKey) state = "設定済み";
                else if (b.X < 0) state = "位置が未指定";
                else state = "(" + b.X + ", " + b.Y + ")";
                it.SubItems.Add(state);
                if (!isKey && b.X < 0) it.ForeColor = Warn;
                it.Tag = b;
                list.Items.Add(it);
            }
        }

        ButtonDef Selected()
        {
            if (list.SelectedItems.Count == 0)
            {
                MessageBox.Show(this, "先に一覧からボタンを選んでください。", "選択してください");
                return null;
            }
            return (ButtonDef)list.SelectedItems[0].Tag;
        }

        void PickPosition()
        {
            ButtonDef b = Selected();
            if (b == null) return;
            if (!string.IsNullOrEmpty(b.Key))
            {
                MessageBox.Show(this, "このボタンはキー操作です。位置の指定は不要です。", "位置を指定");
                return;
            }
            Rectangle r;
            if (!RunOverlay(false, "「" + b.Name + "」にしたい場所をクリックしてください（Esc で中止）", out r)) return;
            b.X = r.X; b.Y = r.Y;
            settings.ScreenBounds = SystemInformation.VirtualScreen;
            settings.Save();
            RefreshList();
            Log("「" + b.Name + "」の位置を (" + b.X + ", " + b.Y + ") に設定しました");
        }

        void PickShotRect()
        {
            Rectangle r;
            if (!RunOverlay(true, "ゲーム画面の範囲をドラッグで囲んでください（Esc で中止）", out r)) return;
            settings.ShotRect = r;
            settings.ScreenBounds = SystemInformation.VirtualScreen;
            settings.Save();
            RefreshShot();
            Log("スクリーンショットの範囲を設定しました");
        }

        bool RunOverlay(bool rectMode, string hint, out Rectangle result)
        {
            result = Rectangle.Empty;
            Hide();
            Thread.Sleep(200);
            Overlay o = new Overlay(rectMode, hint);
            try { o.ShowDialog(); }
            finally { Show(); Activate(); }
            result = o.Result;
            bool ok = o.Accepted;
            o.Dispose();
            return ok;
        }

        void RefreshShot()
        {
            Rectangle r = settings.ShotRect;
            if (r.Width < 10)
            {
                lblShot.Text = "未指定";
                lblShot.ForeColor = Warn;
            }
            else
            {
                lblShot.Text = r.Width + " x " + r.Height + "  （左上 " + r.X + ", " + r.Y + "）";
                lblShot.ForeColor = Ink;
            }
        }

        void PreviewShot()
        {
            if (settings.ShotRect.Width < 10) { MessageBox.Show(this, "先に範囲を指定してください。", "確認"); return; }
            Hide();
            Thread.Sleep(250);
            byte[] jpg;
            try { jpg = Actions.Screenshot(settings.ShotRect); }
            finally { Show(); Activate(); }
            Form f = new Form();
            f.Text = "スクリーンショットの確認";
            f.StartPosition = FormStartPosition.CenterParent;
            f.ClientSize = new Size(Math.Min(settings.ShotRect.Width, 900), Math.Min(settings.ShotRect.Height, 600));
            PictureBox pb = new PictureBox();
            pb.Dock = DockStyle.Fill;
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            pb.Image = Image.FromStream(new MemoryStream(jpg));
            f.Controls.Add(pb);
            f.ShowDialog(this);
            f.Dispose();
        }

        void RenameButton()
        {
            ButtonDef b = Selected();
            if (b == null) return;
            PromptForm f = new PromptForm("名前変更", "表示する名前", b.Name, null, null);
            if (f.ShowDialog(this) == DialogResult.OK && f.Box1.Text.Trim().Length > 0)
            {
                b.Name = f.Box1.Text.Trim().Replace("\t", " ");
                settings.Save();
                RefreshList();
            }
            f.Dispose();
        }

        void AddButton()
        {
            PromptForm f = new PromptForm("ボタンを追加", "表示する名前", "", "ID（半角英数字。URL の button= に使います）", "");
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                string name = f.Box1.Text.Trim().Replace("\t", " ");
                string id = f.Box2.Text.Trim().ToLowerInvariant();
                bool valid = id.Length > 0;
                foreach (char ch in id)
                    if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-')) valid = false;
                if (name.Length == 0 || !valid)
                    MessageBox.Show(this, "名前を入力し、ID は半角英数字（a-z 0-9 _ -）で入力してください。", "入力エラー");
                else if (settings.Find(id) != null)
                    MessageBox.Show(this, "その ID は既に使われています。", "入力エラー");
                else
                {
                    settings.Buttons.Add(Settings.NewButton(id, name, ""));
                    settings.Save();
                    RefreshList();
                }
            }
            f.Dispose();
        }

        void DeleteButton()
        {
            ButtonDef b = Selected();
            if (b == null) return;
            if (MessageBox.Show(this, "「" + b.Name + "」を削除しますか？", "削除", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            settings.Buttons.Remove(b);
            settings.Save();
            RefreshList();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            // 座標を実ピクセルで扱うため、DPI 拡大の影響を受けないようにする
            try { Native.SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool created;
            using (Mutex m = new Mutex(true, "WatchGbfRemote_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("すでに起動しています。", "Watch GBF Remote");
                    return;
                }
                Settings s = Settings.Load();
                Application.Run(new MainForm(s));
            }
        }
    }
}
