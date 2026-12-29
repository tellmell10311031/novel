using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    /// <summary>リモコンの1ボタン。click = 指定位置を1回クリック、key = F5キーを1回押す。</summary>
    class ButtonDef
    {
        public string Id;
        public string Name;
        public string Kind; // "click" or "key"
        public bool HasPos;
        public int X;
        public int Y;

        public string PosText()
        {
            if (Kind == "key") return "F5キー（位置の指定は不要）";
            return HasPos ? (X + ", " + Y) : "未設定";
        }
    }

    /// <summary>設定。exe と同じフォルダの settings.txt に保存する（合言葉入りなのでコミット禁止）。</summary>
    class Settings
    {
        public const int DefaultPort = 47615;

        public readonly object Sync = new object();
        public int Port = DefaultPort;
        public string Token;
        public bool AllowLan; // settings.txt に allowlan=1 と書いたときだけ、同じLANからの接続も許可
        public bool HasCapture;
        public Rectangle Capture;
        public string ScreenSig;
        public List<ButtonDef> Buttons = new List<ButtonDef>();

        public bool IsFirstRun;
        public bool ScreenChanged;

        static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        public static string CurrentScreenSig()
        {
            Rectangle v = SystemInformation.VirtualScreen;
            return v.X + "," + v.Y + "," + v.Width + "," + v.Height + "," + Screen.AllScreens.Length;
        }

        public static string NewToken()
        {
            byte[] b = new byte[16];
            using (RNGCryptoServiceProvider r = new RNGCryptoServiceProvider())
            {
                r.GetBytes(b);
            }
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            string path = FilePath;
            if (File.Exists(path))
            {
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    if (key == "port")
                    {
                        int p;
                        if (int.TryParse(val, out p) && p >= 1024 && p <= 65535) s.Port = p;
                    }
                    else if (key == "token") s.Token = val;
                    else if (key == "allowlan") s.AllowLan = (val == "1");
                    else if (key == "screen") s.ScreenSig = val;
                    else if (key == "capture")
                    {
                        string[] a = val.Split(',');
                        int x, y, w, h;
                        if (a.Length == 4 && int.TryParse(a[0], out x) && int.TryParse(a[1], out y)
                            && int.TryParse(a[2], out w) && int.TryParse(a[3], out h) && w > 0 && h > 0)
                        {
                            s.HasCapture = true;
                            s.Capture = new Rectangle(x, y, w, h);
                        }
                    }
                    else if (key == "button")
                    {
                        string[] a = val.Split('|');
                        if (a.Length >= 3 && IsValidId(a[0]))
                        {
                            ButtonDef b = new ButtonDef();
                            b.Id = a[0];
                            b.Name = a[1];
                            b.Kind = a[2] == "key" ? "key" : "click";
                            int x, y;
                            if (a.Length >= 5 && int.TryParse(a[3], out x) && int.TryParse(a[4], out y))
                            {
                                b.HasPos = true;
                                b.X = x;
                                b.Y = y;
                            }
                            s.Buttons.Add(b);
                        }
                    }
                }
            }
            else
            {
                s.IsFirstRun = true;
                s.AddDefaultButtons();
            }

            if (string.IsNullOrEmpty(s.Token) || s.Token.Length < 16) s.Token = NewToken();

            string now = CurrentScreenSig();
            bool hasAnyPos = s.HasCapture || s.Buttons.Exists(delegate(ButtonDef b) { return b.HasPos; });
            if (!s.IsFirstRun && s.ScreenSig != now && hasAnyPos) s.ScreenChanged = true;
            s.ScreenSig = now;
            s.Save();
            return s;
        }

        /// <summary>ボタンIDはURLに入るので、英小文字・数字・_ だけに限る。</summary>
        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 20) return false;
            foreach (char c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        void AddDefaultButtons()
        {
            Buttons.Add(new ButtonDef { Id = "fullauto", Name = "フルオート", Kind = "click" });
            Buttons.Add(new ButtonDef { Id = "next", Name = "次へ", Kind = "click" });
            Buttons.Add(new ButtonDef { Id = "reload", Name = "リロード(F5)", Kind = "key" });
        }

        public ButtonDef Find(string id)
        {
            lock (Sync)
            {
                foreach (ButtonDef b in Buttons) if (b.Id == id) return b;
            }
            return null;
        }

        public string NewButtonId()
        {
            lock (Sync)
            {
                for (int i = 1; ; i++)
                {
                    string id = "b" + i;
                    if (Find(id) == null) return id;
                }
            }
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            lock (Sync)
            {
                sb.AppendLine("# watch-gbf-remote の設定です。合言葉が入っているので他人に見せないでください。");
                sb.AppendLine("port=" + Port);
                sb.AppendLine("token=" + Token);
                sb.AppendLine("allowlan=" + (AllowLan ? "1" : "0"));
                sb.AppendLine("screen=" + ScreenSig);
                if (HasCapture)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "capture={0},{1},{2},{3}",
                        Capture.X, Capture.Y, Capture.Width, Capture.Height));
                foreach (ButtonDef b in Buttons)
                {
                    string line = "button=" + b.Id + "|" + b.Name.Replace("|", "") + "|" + b.Kind;
                    if (b.HasPos) line += "|" + b.X + "|" + b.Y;
                    sb.AppendLine(line);
                }
            }
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
