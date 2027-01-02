using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GbfRemote
{
    // リモコンのボタン 1 つ分。位置はゲーム画面範囲に対する割合（0〜10000）で持つ。
    public sealed class RemoteButton
    {
        public const string KindClick = "click";
        public const string KindKey = "key";
        public const string KindUrl = "url";

        public string Id = "";
        public string Name = "";
        public string Kind = KindClick;
        public int Rx = -1;
        public int Ry = -1;
        public string Key = "";
        public string Url = "";
        public bool StartsWatch;

        public bool HasPosition
        {
            get { return Rx >= 0 && Rx <= 10000 && Ry >= 0 && Ry <= 10000; }
        }

        static string Esc(string s)
        {
            return Uri.EscapeDataString(s ?? "");
        }

        public string Serialize()
        {
            return string.Join("|", new string[] {
                Esc(Id), Esc(Kind), Esc(Name),
                Rx.ToString(CultureInfo.InvariantCulture), Ry.ToString(CultureInfo.InvariantCulture),
                Esc(Key), Esc(Url), StartsWatch ? "1" : "0" });
        }

        // 新形式: id|kind|name|rx|ry|key|url|watch
        public static RemoteButton Parse(string value)
        {
            string[] f = value.Split('|');
            if (f.Length < 8) return null;
            RemoteButton b = new RemoteButton();
            try
            {
                b.Id = Uri.UnescapeDataString(f[0]);
                b.Kind = Uri.UnescapeDataString(f[1]);
                b.Name = Uri.UnescapeDataString(f[2]);
                b.Rx = int.Parse(f[3], CultureInfo.InvariantCulture);
                b.Ry = int.Parse(f[4], CultureInfo.InvariantCulture);
                b.Key = Uri.UnescapeDataString(f[5]);
                b.Url = Uri.UnescapeDataString(f[6]);
                b.StartsWatch = f[7] == "1";
            }
            catch (Exception) { return null; }
            if (b.Id.Length == 0 || b.Name.Length == 0) return null;
            if (b.Kind != KindClick && b.Kind != KindKey && b.Kind != KindUrl) return null;
            return b;
        }
    }

    public sealed class AppSettings
    {
        public static AppSettings Cur = new AppSettings();

        public const int DefaultPort = 47615;
        public const string GameUrl = "https://game.granbluefantasy.jp/";

        public readonly object Sync = new object();

        public string Token = "";
        public string Topic = "";
        public int Port = DefaultPort;
        public bool AllowLan;
        public int DelayMs = 500;
        public bool LaunchChrome = true;
        public bool AreaAuto = true;
        public string Monitors = "";
        public int Tolerance = 30;
        public int MarkRx = -1;
        public int MarkRy = -1;
        public int MarkR;
        public int MarkG;
        public int MarkB;
        public bool FirstRunDone;
        public int ChromeX = 40;
        public int ChromeY = 20;
        public int ChromeW = 660;
        public int ChromeH = 900;
        public List<RemoteButton> Buttons = new List<RemoteButton>();
        public List<string> LoadNotes = new List<string>();

        Rectangle area = Rectangle.Empty;

        public bool MarkSet
        {
            get { return MarkRx >= 0 && MarkRx <= 10000 && MarkRy >= 0 && MarkRy <= 10000; }
        }

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        public Rectangle GetArea()
        {
            lock (Sync) { return area; }
        }

        public void SetArea(Rectangle r)
        {
            lock (Sync) { area = r; }
        }

        public static bool AreaValid(Rectangle r)
        {
            return r.Width > 0 && r.Height > 0;
        }

        // ---- 割合 <-> 絶対座標 ----
        public static int ToRatio(int v, int origin, int size)
        {
            if (size <= 0) return 0;
            int r = (int)Math.Round((double)(v - origin) * 10000.0 / size);
            if (r < 0) r = 0;
            if (r > 10000) r = 10000;
            return r;
        }

        public static int FromRatio(int ratio, int origin, int size)
        {
            int v = origin + (int)Math.Round((double)ratio * size / 10000.0);
            int max = origin + size - 1;
            if (v > max) v = max;
            if (v < origin) v = origin;
            return v;
        }

        public static Point PointFromRatio(Rectangle a, int rx, int ry)
        {
            return new Point(FromRatio(rx, a.X, a.Width), FromRatio(ry, a.Y, a.Height));
        }

        // ---- ボタン操作（スレッドセーフ） ----
        public RemoteButton FindButton(string id)
        {
            lock (Sync)
            {
                foreach (RemoteButton b in Buttons)
                    if (string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            }
            return null;
        }

        public RemoteButton[] ButtonSnapshot()
        {
            lock (Sync) { return Buttons.ToArray(); }
        }

        public string NewButtonId()
        {
            string id;
            do { id = "b" + RandomString(6).ToLowerInvariant(); }
            while (FindButton(id) != null);
            return id;
        }

        // ---- 乱数（合言葉・通知トピック名） ----
        const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        public static string RandomString(int length)
        {
            StringBuilder sb = new StringBuilder();
            byte[] one = new byte[1];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                while (sb.Length < length)
                {
                    rng.GetBytes(one);
                    if (one[0] >= 248) continue; // 62 の倍数（248）未満だけ使って偏りを避ける
                    sb.Append(Alphabet[one[0] % 62]);
                }
            }
            return sb.ToString();
        }

        public void RegenerateToken() { lock (Sync) { Token = RandomString(32); } }
        public void RegenerateTopic() { lock (Sync) { Topic = RandomString(32); } }

        static readonly Regex TokenRe = new Regex("^[A-Za-z0-9]{16,64}$");
        static readonly Regex TopicRe = new Regex("^[A-Za-z0-9_-]{8,64}$");

        public static void SetDefaultButtons(List<RemoteButton> list)
        {
            list.Clear();
            RemoteButton a = new RemoteButton();
            a.Id = "fullauto"; a.Name = "フルオート"; a.Kind = RemoteButton.KindClick; a.StartsWatch = true;
            RemoteButton b = new RemoteButton();
            b.Id = "next"; b.Name = "次へ"; b.Kind = RemoteButton.KindClick;
            RemoteButton c = new RemoteButton();
            c.Id = "reload"; c.Name = "リロード(F5)"; c.Kind = RemoteButton.KindKey; c.Key = "F5";
            list.Add(a); list.Add(b); list.Add(c);
        }

        static int GetInt(Dictionary<string, string> kv, string key, int def)
        {
            string v;
            int n;
            if (kv.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return def;
        }

        static bool ParseRect(string v, out Rectangle r)
        {
            r = Rectangle.Empty;
            if (string.IsNullOrEmpty(v)) return false;
            string[] p = v.Split(',');
            if (p.Length != 4) return false;
            int x, y, w, h;
            if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x)) return false;
            if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y)) return false;
            if (!int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) return false;
            if (!int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (w <= 0 || h <= 0) return false;
            r = new Rectangle(x, y, w, h);
            return true;
        }

        // 旧形式の絶対座標を、旧 rect があれば割合へ変換する。できなければ -1（未設定）。
        static bool Migrate(Rectangle rect, bool haveRect, int x, int y, out int rx, out int ry)
        {
            rx = -1; ry = -1;
            if (!haveRect) return false;
            if (x < rect.X || y < rect.Y || x > rect.Right || y > rect.Bottom) return false;
            rx = ToRatio(x, rect.X, rect.Width);
            ry = ToRatio(y, rect.Y, rect.Height);
            return true;
        }

        public static void Load()
        {
            AppSettings s = new AppSettings();
            Dictionary<string, string> kv = new Dictionary<string, string>();
            List<string> btnLines = new List<string>();
            List<string> legacyBtnLines = new List<string>();
            bool fileExists = File.Exists(FilePath);

            if (fileExists)
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string val = line.Substring(eq + 1).Trim();
                        if (key == "btn") btnLines.Add(val);
                        else if (key == "button") legacyBtnLines.Add(val);
                        else kv[key] = val;
                    }
                }
                catch (Exception)
                {
                    s.LoadNotes.Add("settings.txt を読めませんでした。初期設定で起動します。");
                    kv.Clear(); btnLines.Clear(); legacyBtnLines.Clear();
                }
            }

            string v;
            if (kv.TryGetValue("token", out v) && TokenRe.IsMatch(v)) s.Token = v; else s.Token = RandomString(32);
            if (kv.TryGetValue("topic", out v) && TopicRe.IsMatch(v)) s.Topic = v; else s.Topic = RandomString(32);

            int port = GetInt(kv, "port", DefaultPort);
            s.Port = (port >= 1024 && port <= 65535) ? port : DefaultPort;
            s.AllowLan = GetInt(kv, "allowlan", 0) == 1;
            int delay = GetInt(kv, "delayms", 500);
            delay = (delay / 100) * 100;
            if (delay < 0) delay = 0;
            if (delay > 5000) delay = 5000;
            s.DelayMs = delay;
            s.LaunchChrome = GetInt(kv, "launchchrome", 1) != 0;
            s.AreaAuto = GetInt(kv, "areaauto", 1) != 0;
            s.FirstRunDone = GetInt(kv, "firstrun", 0) == 1;
            if (kv.TryGetValue("monitors", out v)) s.Monitors = v;
            int tol = GetInt(kv, "tolerance", 30);
            s.Tolerance = Math.Max(0, Math.Min(255, tol));
            s.ChromeX = GetInt(kv, "chromex", 40);
            s.ChromeY = GetInt(kv, "chromey", 20);
            s.ChromeW = Math.Max(300, GetInt(kv, "chromew", 660));
            s.ChromeH = Math.Max(300, GetInt(kv, "chromeh", 900));

            // ゲーム画面範囲（絶対座標）。旧形式のキー名 rect も読む。
            Rectangle rect = Rectangle.Empty;
            bool haveRect = false;
            if (kv.TryGetValue("area", out v) && ParseRect(v, out rect)) haveRect = true;
            else if (kv.TryGetValue("rect", out v) && ParseRect(v, out rect)) haveRect = true;
            if (haveRect) s.area = rect;

            // ボタン
            foreach (string l in btnLines)
            {
                RemoteButton b = RemoteButton.Parse(l);
                if (b != null) s.Buttons.Add(b);
            }
            if (s.Buttons.Count == 0 && legacyBtnLines.Count > 0)
            {
                // 旧形式: id|kind|name|x|y|key|url（x, y は絶対座標）
                int migrated = 0, lost = 0;
                foreach (string l in legacyBtnLines)
                {
                    string[] f = l.Split('|');
                    if (f.Length < 5) { lost++; continue; }
                    RemoteButton b = new RemoteButton();
                    try
                    {
                        b.Id = Uri.UnescapeDataString(f[0]);
                        b.Kind = Uri.UnescapeDataString(f[1]);
                        b.Name = Uri.UnescapeDataString(f[2]);
                        int ax = int.Parse(f[3], CultureInfo.InvariantCulture);
                        int ay = int.Parse(f[4], CultureInfo.InvariantCulture);
                        if (f.Length > 5) b.Key = Uri.UnescapeDataString(f[5]);
                        if (f.Length > 6) b.Url = Uri.UnescapeDataString(f[6]);
                        b.StartsWatch = b.Id == "fullauto";
                        if (b.Id.Length == 0 || b.Name.Length == 0) { lost++; continue; }
                        if (b.Kind != RemoteButton.KindClick && b.Kind != RemoteButton.KindKey && b.Kind != RemoteButton.KindUrl)
                            b.Kind = RemoteButton.KindClick;
                        if (b.Kind == RemoteButton.KindClick)
                        {
                            int rx, ry;
                            if (Migrate(rect, haveRect, ax, ay, out rx, out ry)) { b.Rx = rx; b.Ry = ry; migrated++; }
                            else lost++;
                        }
                    }
                    catch (Exception) { lost++; continue; }
                    s.Buttons.Add(b);
                }
                if (migrated > 0) s.LoadNotes.Add("旧形式のボタン位置 " + migrated + " 件を、ゲーム画面範囲に対する割合へ移行しました。");
                if (lost > 0) s.LoadNotes.Add("旧形式のボタンのうち " + lost + " 件は位置を移行できませんでした。未設定として扱うので、位置を指定し直してください。");
            }
            if (s.Buttons.Count == 0) SetDefaultButtons(s.Buttons);

            // 戦闘終了の目印
            s.MarkRx = GetInt(kv, "markrx", -1);
            s.MarkRy = GetInt(kv, "markry", -1);
            s.MarkR = Math.Max(0, Math.Min(255, GetInt(kv, "markr", 0)));
            s.MarkG = Math.Max(0, Math.Min(255, GetInt(kv, "markg", 0)));
            s.MarkB = Math.Max(0, Math.Min(255, GetInt(kv, "markb", 0)));
            if (!s.MarkSet) { s.MarkRx = -1; s.MarkRy = -1; }
            if (!s.MarkSet && kv.ContainsKey("markx") && kv.ContainsKey("marky"))
            {
                // 旧形式: markx / marky（絶対座標）
                int rx, ry;
                int ax = GetInt(kv, "markx", -1), ay = GetInt(kv, "marky", -1);
                if (Migrate(rect, haveRect, ax, ay, out rx, out ry))
                {
                    s.MarkRx = rx; s.MarkRy = ry;
                    s.LoadNotes.Add("旧形式の戦闘終了の目印を、割合へ移行しました。");
                }
                else
                {
                    s.LoadNotes.Add("旧形式の戦闘終了の目印は移行できませんでした。未設定として扱うので、登録し直してください。");
                }
            }

            Cur = s;
            // 初回起動や移行があったときは、すぐ保存して新形式にそろえる
            if (!fileExists || legacyBtnLines.Count > 0 || kv.ContainsKey("markx") || kv.ContainsKey("rect"))
                s.Save();
        }

        public bool Save()
        {
            StringBuilder sb = new StringBuilder();
            lock (Sync)
            {
                sb.AppendLine("# GbfRemote の設定ファイル。合言葉と通知トピック名が入っているので、他の人に渡さないでください。");
                sb.AppendLine("token=" + Token);
                sb.AppendLine("topic=" + Topic);
                sb.AppendLine("port=" + Port.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("allowlan=" + (AllowLan ? "1" : "0"));
                sb.AppendLine("delayms=" + DelayMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("launchchrome=" + (LaunchChrome ? "1" : "0"));
                sb.AppendLine("areaauto=" + (AreaAuto ? "1" : "0"));
                sb.AppendLine("firstrun=" + (FirstRunDone ? "1" : "0"));
                sb.AppendLine("monitors=" + Monitors);
                sb.AppendLine("tolerance=" + Tolerance.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("chromex=" + ChromeX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("chromey=" + ChromeY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("chromew=" + ChromeW.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("chromeh=" + ChromeH.ToString(CultureInfo.InvariantCulture));
                if (AreaValid(area))
                    sb.AppendLine("area=" + area.X + "," + area.Y + "," + area.Width + "," + area.Height);
                sb.AppendLine("markrx=" + MarkRx.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("markry=" + MarkRy.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("markr=" + MarkR.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("markg=" + MarkG.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("markb=" + MarkB.ToString(CultureInfo.InvariantCulture));
                foreach (RemoteButton b in Buttons) sb.AppendLine("btn=" + b.Serialize());
            }
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log("設定ファイルを保存できませんでした: " + ex.GetType().Name);
                return false;
            }
        }
    }
}
