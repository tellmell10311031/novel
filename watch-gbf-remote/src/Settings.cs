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
    // 1つのボタン。Kind は "click"（位置をクリック）/ "key"（キー送信）/ "url"（URLを開く）
    public class ButtonDef
    {
        public string Id = "";
        public string Name = "";
        public string Kind = "click";
        public bool PosSet;
        public int X;
        public int Y;
        public string Url = "";
        public string Key = "";

        public ButtonDef Copy()
        {
            return (ButtonDef)MemberwiseClone();
        }
    }

    // 設定ファイル settings.txt（合言葉と通知トピック名が入っているので公開しない）
    public class Settings
    {
        public readonly object Sync = new object();

        public string Token = "";
        public string Topic = "";
        public int Port = 47615;
        public bool AllowLan;
        public bool FirstRunDone;
        public string MonitorSig = "";
        public bool RectSet;
        public Rectangle Rect;
        public bool MarkSet;
        public Point MarkPos;
        public Color MarkColor = Color.White;
        public int Tolerance = 30;
        public int ClickDelayMs = 500;

        private readonly List<ButtonDef> buttons = new List<ButtonDef>();
        private string path;

        public static string RandomString(int length, string alphabet)
        {
            byte[] bytes = new byte[length];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                sb.Append(alphabet[bytes[i] % alphabet.Length]);
            }
            return sb.ToString();
        }

        public static string NewToken()
        {
            return RandomString(32, "0123456789abcdef");
        }

        public static string NewTopic()
        {
            return RandomString(32, "abcdefghijklmnopqrstuvwxyz0123456789");
        }

        private static ButtonDef Make(string id, string name, string kind, string key)
        {
            ButtonDef b = new ButtonDef();
            b.Id = id;
            b.Name = name;
            b.Kind = kind;
            b.Key = key;
            return b;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            s.path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
            bool buttonsLoaded = false;
            if (File.Exists(s.path))
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(s.path, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string val = line.Substring(eq + 1).Trim();
                        s.Apply(key, val, ref buttonsLoaded);
                    }
                }
                catch (Exception)
                {
                }
            }
            if (s.Token.Length < 16) s.Token = NewToken();
            if (s.Topic.Length < 16) s.Topic = NewTopic();
            if (!buttonsLoaded)
            {
                s.buttons.Add(Make("fullauto", "フルオート", "click", ""));
                s.buttons.Add(Make("next", "次へ", "click", ""));
                s.buttons.Add(Make("reload", "リロード(F5)", "key", "F5"));
            }
            s.Save();
            return s;
        }

        private static int ToInt(string v, int def)
        {
            int n;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return def;
        }

        private void Apply(string key, string val, ref bool buttonsLoaded)
        {
            switch (key)
            {
                case "token": Token = val; break;
                case "topic": Topic = val; break;
                case "port":
                    int p = ToInt(val, 47615);
                    if (p >= 1024 && p <= 65535) Port = p;
                    break;
                case "allowlan": AllowLan = (val == "1"); break;
                case "firstrun": FirstRunDone = (val == "1"); break;
                case "monitors": MonitorSig = val; break;
                case "tolerance": Tolerance = Math.Max(0, Math.Min(255, ToInt(val, 30))); break;
                case "delayms": ClickDelayMs = Math.Max(0, Math.Min(5000, ToInt(val, 500))); break;
                case "rect":
                    {
                        string[] a = val.Split(',');
                        if (a.Length == 4)
                        {
                            Rect = new Rectangle(ToInt(a[0], 0), ToInt(a[1], 0), ToInt(a[2], 0), ToInt(a[3], 0));
                            RectSet = Rect.Width > 0 && Rect.Height > 0;
                        }
                        break;
                    }
                case "mark":
                    {
                        string[] a = val.Split(',');
                        if (a.Length == 5)
                        {
                            MarkPos = new Point(ToInt(a[0], 0), ToInt(a[1], 0));
                            MarkColor = Color.FromArgb(ToInt(a[2], 0), ToInt(a[3], 0), ToInt(a[4], 0));
                            MarkSet = true;
                        }
                        break;
                    }
                case "btn":
                    {
                        // id|kind|name|posSet|x|y|url|key （名前とURLは URL エンコード）
                        string[] a = val.Split('|');
                        if (a.Length == 8)
                        {
                            ButtonDef b = new ButtonDef();
                            b.Id = a[0];
                            b.Kind = a[1];
                            b.Name = Uri.UnescapeDataString(a[2]);
                            b.PosSet = (a[3] == "1");
                            b.X = ToInt(a[4], 0);
                            b.Y = ToInt(a[5], 0);
                            b.Url = Uri.UnescapeDataString(a[6]);
                            b.Key = a[7];
                            if (b.Id.Length > 0 && (b.Kind == "click" || b.Kind == "key" || b.Kind == "url"))
                            {
                                buttons.Add(b);
                                buttonsLoaded = true;
                            }
                        }
                        break;
                    }
            }
        }

        // 呼び出し側で lock(Sync) すること
        public bool Save()
        {
            try
            {
                List<string> lines = new List<string>();
                lines.Add("# グラブル リモコンの設定。token と topic は他人に見せないでください。");
                lines.Add("token=" + Token);
                lines.Add("topic=" + Topic);
                lines.Add("port=" + Port.ToString(CultureInfo.InvariantCulture));
                lines.Add("allowlan=" + (AllowLan ? "1" : "0"));
                lines.Add("firstrun=" + (FirstRunDone ? "1" : "0"));
                lines.Add("monitors=" + MonitorSig);
                lines.Add("tolerance=" + Tolerance.ToString(CultureInfo.InvariantCulture));
                lines.Add("delayms=" + ClickDelayMs.ToString(CultureInfo.InvariantCulture));
                if (RectSet)
                {
                    lines.Add("rect=" + Rect.X + "," + Rect.Y + "," + Rect.Width + "," + Rect.Height);
                }
                if (MarkSet)
                {
                    lines.Add("mark=" + MarkPos.X + "," + MarkPos.Y + "," + MarkColor.R + "," + MarkColor.G + "," + MarkColor.B);
                }
                foreach (ButtonDef b in buttons)
                {
                    lines.Add("btn=" + b.Id + "|" + b.Kind + "|" + Uri.EscapeDataString(b.Name) + "|" + (b.PosSet ? "1" : "0")
                        + "|" + b.X + "|" + b.Y + "|" + Uri.EscapeDataString(b.Url) + "|" + b.Key);
                }
                File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void SaveLocked()
        {
            lock (Sync)
            {
                Save();
            }
        }

        // ---- ボタン操作（すべてスレッドセーフ）----

        public List<ButtonDef> GetButtons()
        {
            lock (Sync)
            {
                List<ButtonDef> list = new List<ButtonDef>();
                foreach (ButtonDef b in buttons) list.Add(b.Copy());
                return list;
            }
        }

        public ButtonDef FindButton(string id)
        {
            lock (Sync)
            {
                foreach (ButtonDef b in buttons)
                {
                    if (b.Id == id) return b.Copy();
                }
                return null;
            }
        }

        public void AddButton(string name, string kind, string url)
        {
            lock (Sync)
            {
                ButtonDef b = new ButtonDef();
                b.Id = "b" + RandomString(6, "0123456789abcdef");
                b.Name = name;
                b.Kind = kind;
                b.Url = url;
                buttons.Add(b);
                Save();
            }
        }

        public void UpdateButton(string id, string name, string url)
        {
            lock (Sync)
            {
                foreach (ButtonDef b in buttons)
                {
                    if (b.Id == id)
                    {
                        b.Name = name;
                        if (b.Kind == "url") b.Url = url;
                    }
                }
                Save();
            }
        }

        public void SetButtonPos(string id, int x, int y)
        {
            lock (Sync)
            {
                foreach (ButtonDef b in buttons)
                {
                    if (b.Id == id)
                    {
                        b.PosSet = true;
                        b.X = x;
                        b.Y = y;
                    }
                }
                Save();
            }
        }

        public void RemoveButton(string id)
        {
            lock (Sync)
            {
                buttons.RemoveAll(delegate (ButtonDef b) { return b.Id == id; });
                Save();
            }
        }

        // ---- 範囲・目印 ----

        public bool GetRect(out Rectangle r)
        {
            lock (Sync)
            {
                r = Rect;
                return RectSet;
            }
        }

        public bool GetMark(out Point p, out Color c, out int tol)
        {
            lock (Sync)
            {
                p = MarkPos;
                c = MarkColor;
                tol = Tolerance;
                return MarkSet;
            }
        }

        // ---- モニター構成 ----

        public static string CurrentMonitorSig()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle b = sc.Bounds;
                sb.Append(b.X).Append(',').Append(b.Y).Append(',').Append(b.Width).Append(',').Append(b.Height).Append(';');
            }
            return sb.ToString();
        }

        // モニター構成が前回と違えば、保存済みの座標をすべて消して true を返す
        public bool ResetIfMonitorsChanged()
        {
            lock (Sync)
            {
                string now = CurrentMonitorSig();
                bool changed = (MonitorSig.Length > 0 && MonitorSig != now);
                if (changed)
                {
                    RectSet = false;
                    MarkSet = false;
                    foreach (ButtonDef b in buttons) b.PosSet = false;
                }
                MonitorSig = now;
                Save();
                return changed;
            }
        }
    }
}
