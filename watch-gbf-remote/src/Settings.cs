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
    /// <summary>ボタン1つ分の定義。種類は click / key / url のどれか。</summary>
    public class BtnDef
    {
        public string Id = "";
        public string Name = "";
        public string Type = "click";
        // クリック位置。ゲーム画面範囲に対する割合（0〜10000）。-1 は未設定。
        public int Rx = -1;
        public int Ry = -1;
        public string Arg = "";      // key: キー名 / url: URL
        public bool Watch;           // 押したら終了通知の監視を始める

        public bool HasPos { get { return Rx >= 0 && Ry >= 0; } }

        public BtnDef Clone() { return (BtnDef)MemberwiseClone(); }
    }

    public static class Log
    {
        public static event Action<string> Line;
        public static Settings Secrets;

        public static void Write(string message)
        {
            string m = message;
            Settings s = Secrets;
            if (s != null)
            {
                // 合言葉と通知トピック名は、ログに出さない
                if (!string.IsNullOrEmpty(s.Token)) m = m.Replace(s.Token, "***");
                if (!string.IsNullOrEmpty(s.Topic)) m = m.Replace(s.Topic, "***");
            }
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + m;
            Action<string> h = Line;
            if (h != null) h(text);
        }
    }

    public class Settings
    {
        public const int DefaultPort = 47615;

        public readonly object Sync = new object();
        public string Token = "";
        public string Topic = "";
        public string ViewUrl = "";
        public int Port = DefaultPort;
        public bool AllowLan;
        public bool LaunchChrome = true;
        public int DelayMs = 500;
        public bool AutoRect = true;      // true: Chrome のウィンドウに追従 / false: 手動で指定した範囲
        public bool HasRect;
        public Rectangle Rect;            // ゲーム画面の範囲（画面の絶対座標）
        public int MarkRx = -1;           // 戦闘終了の目印（割合 0〜10000）
        public int MarkRy = -1;
        public int MarkR, MarkG, MarkB;
        public int Tol = 30;
        public bool FirstRunDone;
        public string Monitors = "";
        public List<BtnDef> Buttons = new List<BtnDef>();
        public List<string> Notes = new List<string>();   // 起動時にログへ出す案内

        public bool HasMark { get { return MarkRx >= 0 && MarkRy >= 0; } }

        static string PathOf()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
        }

        static string I(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        static int ParseInt(string s, int def)
        {
            int v;
            if (int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        public static string RandomString(int n)
        {
            const string cs = "abcdefghijklmnopqrstuvwxyz0123456789";
            byte[] b = new byte[n];
            using (RNGCryptoServiceProvider g = new RNGCryptoServiceProvider()) { g.GetBytes(b); }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n; i++) sb.Append(cs[b[i] % cs.Length]);
            return sb.ToString();
        }

        public static string MonitorSignature()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle r = sc.Bounds;
                sb.Append(I(r.Left) + "," + I(r.Top) + "," + I(r.Width) + "x" + I(r.Height) + ";");
            }
            return sb.ToString();
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            List<string[]> legacyButtons = new List<string[]>();
            int[] legacyMark = null;
            bool anyButton = false;
            string path = PathOf();

            if (File.Exists(path))
            {
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    try
                    {
                        string[] f = v.Split(new char[] { ',' });
                        string[] p = v.Split(new char[] { '|' });
                        switch (k)
                        {
                            case "token": s.Token = v; break;
                            case "topic": s.Topic = v; break;
                            case "viewurl": s.ViewUrl = v; break;
                            case "port": s.Port = ParseInt(v, DefaultPort); break;
                            case "allowlan": s.AllowLan = (v == "1"); break;
                            case "launchchrome": s.LaunchChrome = (v != "0"); break;
                            case "delayms": s.DelayMs = ParseInt(v, 500); break;
                            case "autorect": s.AutoRect = (v != "0"); break;
                            case "tol": s.Tol = ParseInt(v, 30); break;
                            case "firstrun": s.FirstRunDone = (v == "1"); break;
                            case "monitors": s.Monitors = v; break;
                            case "rect":
                                // rect=左,上,幅,高さ
                                if (f.Length == 4)
                                {
                                    s.Rect = new Rectangle(ParseInt(f[0], 0), ParseInt(f[1], 0), ParseInt(f[2], 0), ParseInt(f[3], 0));
                                    s.HasRect = s.Rect.Width > 0 && s.Rect.Height > 0;
                                }
                                break;
                            case "mark2":
                                // mark2=x割合,y割合,R,G,B
                                if (f.Length == 5)
                                {
                                    s.MarkRx = ParseInt(f[0], -1);
                                    s.MarkRy = ParseInt(f[1], -1);
                                    s.MarkR = ParseInt(f[2], 0);
                                    s.MarkG = ParseInt(f[3], 0);
                                    s.MarkB = ParseInt(f[4], 0);
                                }
                                break;
                            case "mark":
                                // 旧形式: mark=X,Y,R,G,B（絶対座標）
                                if (f.Length == 5)
                                    legacyMark = new int[] { ParseInt(f[0], -1), ParseInt(f[1], -1), ParseInt(f[2], 0), ParseInt(f[3], 0), ParseInt(f[4], 0) };
                                break;
                            case "btn":
                                // btn=ID|種類|名前|x割合|y割合|引数|監視
                                if (p.Length >= 7)
                                {
                                    BtnDef b = new BtnDef();
                                    b.Id = p[0];
                                    b.Type = p[1];
                                    b.Name = Uri.UnescapeDataString(p[2]);
                                    b.Rx = ParseInt(p[3], -1);
                                    b.Ry = ParseInt(p[4], -1);
                                    b.Arg = Uri.UnescapeDataString(p[5]);
                                    b.Watch = (p[6] == "1");
                                    s.Buttons.Add(b);
                                    anyButton = true;
                                }
                                break;
                            case "button":
                                // 旧形式: button=ID|名前|X|Y（絶対座標）
                                legacyButtons.Add(p);
                                break;
                        }
                    }
                    catch (Exception) { }
                }
            }

            // 旧形式（絶対座標）の移行。旧 rect があるときだけ割合へ変換できる。
            if (legacyButtons.Count > 0 && !anyButton)
            {
                foreach (string[] lp in legacyButtons)
                {
                    if (lp.Length < 4) continue;
                    BtnDef b = new BtnDef();
                    b.Id = lp[0];
                    b.Name = lp[1];
                    b.Type = "click";
                    b.Watch = (lp[0] == "fullauto");
                    int x = ParseInt(lp[2], -1), y = ParseInt(lp[3], -1);
                    if (s.HasRect && x >= 0 && y >= 0 && s.Rect.Contains(x, y))
                    {
                        b.Rx = (x - s.Rect.Left) * 10000 / s.Rect.Width;
                        b.Ry = (y - s.Rect.Top) * 10000 / s.Rect.Height;
                    }
                    else
                    {
                        s.Notes.Add("ボタン「" + b.Name + "」は古い形式のため位置を引き継げませんでした。「位置を指定」でもう一度指定してください。");
                    }
                    s.Buttons.Add(b);
                    anyButton = true;
                }
            }
            if (legacyMark != null && !s.HasMark)
            {
                int x = legacyMark[0], y = legacyMark[1];
                if (s.HasRect && s.Rect.Contains(x, y))
                {
                    s.MarkRx = (x - s.Rect.Left) * 10000 / s.Rect.Width;
                    s.MarkRy = (y - s.Rect.Top) * 10000 / s.Rect.Height;
                    s.MarkR = legacyMark[2];
                    s.MarkG = legacyMark[3];
                    s.MarkB = legacyMark[4];
                }
                else
                {
                    s.Notes.Add("戦闘終了の目印は古い形式のため引き継げませんでした。「目印を登録」でもう一度登録してください。");
                }
            }

            if (!anyButton) s.AddDefaultButtons();

            bool hasUrlButton = false;
            foreach (BtnDef b in s.Buttons) if (b.Type == "url") hasUrlButton = true;
            bool addedUrlButton = false;
            if (!hasUrlButton)
            {
                BtnDef u = new BtnDef();
                u.Id = "url"; u.Name = "URL"; u.Type = "url"; u.Arg = "https://game.granbluefantasy.jp/";
                s.Buttons.Add(u);
                addedUrlButton = true;
            }

            if (s.Port < 1 || s.Port > 65535) s.Port = DefaultPort;
            if (s.DelayMs < 0) s.DelayMs = 0;
            if (s.DelayMs > 5000) s.DelayMs = 5000;
            s.DelayMs = (s.DelayMs / 100) * 100;
            if (s.Tol < 0) s.Tol = 0;
            if (s.Tol > 255) s.Tol = 255;

            bool save = !File.Exists(path) || legacyButtons.Count > 0 || legacyMark != null || addedUrlButton;
            if (string.IsNullOrEmpty(s.Token)) { s.Token = RandomString(32); save = true; }
            if (string.IsNullOrEmpty(s.Topic)) { s.Topic = RandomString(32); save = true; }
            if (save) s.Save();
            return s;
        }

        void AddDefaultButtons()
        {
            BtnDef a = new BtnDef();
            a.Id = "fullauto"; a.Name = "フルオート"; a.Type = "click"; a.Watch = true;
            BtnDef n = new BtnDef();
            n.Id = "next"; n.Name = "次へ"; n.Type = "click";
            BtnDef r = new BtnDef();
            r.Id = "reload"; r.Name = "リロード(F5)"; r.Type = "key"; r.Arg = "F5";
            BtnDef u = new BtnDef();
            u.Id = "url"; u.Name = "URL"; u.Type = "url"; u.Arg = "https://game.granbluefantasy.jp/";
            Buttons.Add(a);
            Buttons.Add(n);
            Buttons.Add(r);
            Buttons.Add(u);
        }

        public BtnDef FindButton(string key)
        {
            lock (Sync)
            {
                foreach (BtnDef b in Buttons) if (b.Id == key) return b.Clone();
                foreach (BtnDef b in Buttons) if (b.Name == key) return b.Clone();
            }
            return null;
        }

        public void Save()
        {
            try
            {
                List<string> l = new List<string>();
                lock (Sync)
                {
                    l.Add("# GbfRemote の設定。合言葉と通知トピック名が入っているので、他人に渡さないでください。");
                    l.Add("token=" + Token);
                    l.Add("topic=" + Topic);
                    l.Add("viewurl=" + ViewUrl);
                    l.Add("port=" + I(Port));
                    l.Add("allowlan=" + (AllowLan ? "1" : "0"));
                    l.Add("launchchrome=" + (LaunchChrome ? "1" : "0"));
                    l.Add("delayms=" + I(DelayMs));
                    l.Add("autorect=" + (AutoRect ? "1" : "0"));
                    if (HasRect) l.Add("rect=" + I(Rect.Left) + "," + I(Rect.Top) + "," + I(Rect.Width) + "," + I(Rect.Height));
                    if (HasMark) l.Add("mark2=" + I(MarkRx) + "," + I(MarkRy) + "," + I(MarkR) + "," + I(MarkG) + "," + I(MarkB));
                    l.Add("tol=" + I(Tol));
                    l.Add("firstrun=" + (FirstRunDone ? "1" : "0"));
                    l.Add("monitors=" + Monitors);
                    foreach (BtnDef b in Buttons)
                    {
                        l.Add("btn=" + b.Id + "|" + b.Type + "|" + Uri.EscapeDataString(b.Name) + "|" + I(b.Rx) + "|" + I(b.Ry)
                            + "|" + Uri.EscapeDataString(b.Arg) + "|" + (b.Watch ? "1" : "0"));
                    }
                }
                File.WriteAllLines(PathOf(), l.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Write("設定の保存に失敗しました: " + ex.Message);
            }
        }

        // 割合 → 画面の絶対座標
        public Point ToAbs(int rx, int ry)
        {
            Rectangle r = Rect;
            return new Point(r.Left + (int)((long)rx * r.Width / 10000), r.Top + (int)((long)ry * r.Height / 10000));
        }
    }
}
