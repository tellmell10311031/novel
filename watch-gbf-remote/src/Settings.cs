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
    public class RemoteButton
    {
        public string Id;
        public string Name;
        public bool IsKey;   // true のとき F5 キーを押す（位置は使わない）
        public bool HasPos;
        public int X;
        public int Y;
    }

    // settings.txt に保存する設定（合言葉が入るのでコミットしない）
    public class AppSettings
    {
        public readonly object Sync = new object();
        public int Port = 47615;
        public string Token = "";
        public bool AllowLan = false;
        public string Target = "";   // 前面に出すウィンドウのタイトル（一部一致）
        public string Screens = "";  // 位置を保存したときのモニター構成
        public bool HasRegion;
        public Rectangle Region;
        public List<RemoteButton> Buttons = new List<RemoteButton>();
        public bool IsFirstRun;

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        public static string CurrentScreens()
        {
            List<string> parts = new List<string>();
            foreach (Screen s in Screen.AllScreens)
            {
                Rectangle b = s.Bounds;
                parts.Add(b.X + "," + b.Y + "," + b.Width + "x" + b.Height);
            }
            return string.Join(";", parts.ToArray());
        }

        public static string NewToken()
        {
            byte[] b = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(b);
            }
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        static int ToInt(string s, int def)
        {
            int v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        public static AppSettings Load()
        {
            AppSettings a = new AppSettings();
            string path = FilePath;
            if (!File.Exists(path))
            {
                a.IsFirstRun = true;
            }
            else
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq);
                        string val = line.Substring(eq + 1);
                        if (key == "port") a.Port = ToInt(val, a.Port);
                        else if (key == "token") a.Token = val;
                        else if (key == "allowlan") a.AllowLan = (val == "1");
                        else if (key == "target") a.Target = val;
                        else if (key == "screens") a.Screens = val;
                        else if (key == "region")
                        {
                            string[] p = val.Split(',');
                            if (p.Length == 4)
                            {
                                a.Region = new Rectangle(ToInt(p[0], 0), ToInt(p[1], 0), ToInt(p[2], 0), ToInt(p[3], 0));
                                a.HasRegion = a.Region.Width > 0 && a.Region.Height > 0;
                            }
                        }
                        else if (key == "btn")
                        {
                            string[] p = val.Split('|');
                            if (p.Length == 6)
                            {
                                RemoteButton b = new RemoteButton();
                                b.Id = p[0];
                                b.Name = p[1];
                                b.IsKey = (p[2] == "key");
                                b.HasPos = (p[3] == "1");
                                b.X = ToInt(p[4], 0);
                                b.Y = ToInt(p[5], 0);
                                a.Buttons.Add(b);
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // 読めない場合は初期値で続ける
                }
            }
            if (a.Port < 1024 || a.Port > 65535) a.Port = 47615;
            if (string.IsNullOrEmpty(a.Token)) a.Token = NewToken();
            if (a.Buttons.Count == 0)
            {
                a.Buttons.Add(Make("fullauto", "フルオート", false));
                a.Buttons.Add(Make("next", "次へ", false));
                a.Buttons.Add(Make("reload", "リロード(F5)", true));
            }
            return a;
        }

        static RemoteButton Make(string id, string name, bool isKey)
        {
            RemoteButton b = new RemoteButton();
            b.Id = id;
            b.Name = name;
            b.IsKey = isKey;
            return b;
        }

        public RemoteButton AddButton(string name)
        {
            lock (Sync)
            {
                int n = 1;
                string id;
                bool dup;
                do
                {
                    id = "b" + n;
                    dup = false;
                    foreach (RemoteButton x in Buttons) if (x.Id == id) dup = true;
                    n++;
                } while (dup);
                RemoteButton b = Make(id, name, false);
                Buttons.Add(b);
                return b;
            }
        }

        public RemoteButton Find(string id)
        {
            lock (Sync)
            {
                foreach (RemoteButton b in Buttons) if (b.Id == id) return b;
            }
            return null;
        }

        // モニター構成が変わっていたら、位置と範囲をリセットする。リセットしたら true
        public bool ResetIfScreensChanged()
        {
            string now = CurrentScreens();
            bool changed = (Screens.Length > 0 && Screens != now);
            lock (Sync)
            {
                if (changed)
                {
                    HasRegion = false;
                    foreach (RemoteButton b in Buttons) b.HasPos = false;
                }
                Screens = now;
            }
            return changed;
        }

        public void Save()
        {
            lock (Sync)
            {
                List<string> lines = new List<string>();
                lines.Add("port=" + Port);
                lines.Add("token=" + Token);
                lines.Add("allowlan=" + (AllowLan ? "1" : "0"));
                lines.Add("target=" + Target);
                lines.Add("screens=" + Screens);
                if (HasRegion)
                    lines.Add("region=" + Region.X + "," + Region.Y + "," + Region.Width + "," + Region.Height);
                foreach (RemoteButton b in Buttons)
                {
                    lines.Add("btn=" + b.Id + "|" + b.Name.Replace("|", " ") + "|" + (b.IsKey ? "key" : "click")
                        + "|" + (b.HasPos ? "1" : "0") + "|" + b.X + "|" + b.Y);
                }
                File.WriteAllLines(FilePath, lines.ToArray(), Encoding.UTF8);
            }
        }
    }
}
