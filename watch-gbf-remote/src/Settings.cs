using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace GbfRemote
{
    public class ButtonDef
    {
        public const string KindClick = "click";
        public const string KindKey = "key";
        public const string KindUrl = "url";

        public string Id;
        public string Name;
        public string Kind;
        public bool HasPos;
        public int X;
        public int Y;
        public string Url;

        public ButtonDef Clone()
        {
            return (ButtonDef)MemberwiseClone();
        }
    }

    public class AppSettings
    {
        // サーバー（別スレッド）と画面の両方から触るので、読み書きの前に lock(Sync) する
        public readonly object Sync = new object();

        public string Token = "";
        public int Port = 47615;
        public bool AllowLan;
        public bool FirewallShown;
        public bool HasRegion;
        public Rectangle Region;
        public List<ButtonDef> Buttons = new List<ButtonDef>();
        // 起動時にモニター構成が前回と違っていたら true（位置と範囲はリセット済み）
        public bool MonitorChanged;

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        public static string MakeToken()
        {
            byte[] b = new byte[16];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(b);
            }
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static string NewButtonId()
        {
            return "b" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        static string CurrentMonitors()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle r = sc.Bounds;
                sb.Append(r.X + "," + r.Y + "," + r.Width + "," + r.Height + ";");
            }
            return sb.ToString();
        }

        static string Esc(string s)
        {
            return Uri.EscapeDataString(s ?? "");
        }

        static string Unesc(string s)
        {
            try { return Uri.UnescapeDataString(s); }
            catch (UriFormatException) { return s; }
        }

        void AddDefaults()
        {
            Buttons.Add(new ButtonDef { Id = "fullauto", Name = "フルオート", Kind = ButtonDef.KindClick, Url = "" });
            Buttons.Add(new ButtonDef { Id = "next", Name = "次へ", Kind = ButtonDef.KindClick, Url = "" });
            Buttons.Add(new ButtonDef { Id = "reload", Name = "リロード(F5)", Kind = ButtonDef.KindKey, Url = "" });
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            string savedMonitors = "";
            bool found = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (line.Length == 0 || line[0] == '#' || eq < 1) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        found = true;
                        int n;
                        if (key == "token") s.Token = val;
                        else if (key == "port") { if (int.TryParse(val, out n) && n > 0 && n < 65536) s.Port = n; }
                        else if (key == "allowlan") s.AllowLan = (val == "1");
                        else if (key == "firewall_shown") s.FirewallShown = (val == "1");
                        else if (key == "monitors") savedMonitors = val;
                        else if (key == "region") s.ParseRegion(val);
                        else if (key == "button") s.ParseButton(val);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            if (s.Buttons.Count == 0) s.AddDefaults();
            if (s.Token.Length < 16) s.Token = MakeToken();

            string now = CurrentMonitors();
            if (found && savedMonitors != now)
            {
                bool any = s.HasRegion;
                foreach (ButtonDef b in s.Buttons) if (b.HasPos) any = true;
                if (any)
                {
                    s.HasRegion = false;
                    foreach (ButtonDef b in s.Buttons) b.HasPos = false;
                    s.MonitorChanged = true;
                }
            }
            s.Save();
            return s;
        }

        void ParseRegion(string val)
        {
            string[] p = val.Split(',');
            int x, y, w, h;
            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y)
                && int.TryParse(p[2], out w) && int.TryParse(p[3], out h) && w > 0 && h > 0)
            {
                Region = new Rectangle(x, y, w, h);
                HasRegion = true;
            }
        }

        void ParseButton(string val)
        {
            string[] p = val.Split('\t');
            if (p.Length < 6) return;
            ButtonDef b = new ButtonDef();
            b.Id = Unesc(p[0]);
            b.Kind = Unesc(p[1]);
            b.Name = Unesc(p[2]);
            int x, y;
            if (int.TryParse(p[3], out x) && int.TryParse(p[4], out y))
            {
                b.HasPos = true;
                b.X = x;
                b.Y = y;
            }
            b.Url = Unesc(p[5]);
            if (b.Id.Length == 0 || b.Name.Length == 0) return;
            if (b.Kind != ButtonDef.KindClick && b.Kind != ButtonDef.KindKey && b.Kind != ButtonDef.KindUrl) return;
            Buttons.Add(b);
        }

        public bool Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                lock (Sync)
                {
                    sb.AppendLine("# watch-gbf-remote の設定です。token は他人に見せないでください。");
                    sb.AppendLine("token=" + Token);
                    sb.AppendLine("port=" + Port.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("allowlan=" + (AllowLan ? "1" : "0"));
                    sb.AppendLine("firewall_shown=" + (FirewallShown ? "1" : "0"));
                    sb.AppendLine("monitors=" + CurrentMonitors());
                    if (HasRegion)
                        sb.AppendLine("region=" + Region.X + "," + Region.Y + "," + Region.Width + "," + Region.Height);
                    foreach (ButtonDef b in Buttons)
                    {
                        sb.AppendLine("button=" + Esc(b.Id) + "\t" + Esc(b.Kind) + "\t" + Esc(b.Name) + "\t"
                            + (b.HasPos ? b.X.ToString(CultureInfo.InvariantCulture) : "") + "\t"
                            + (b.HasPos ? b.Y.ToString(CultureInfo.InvariantCulture) : "") + "\t" + Esc(b.Url));
                    }
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
