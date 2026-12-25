using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TekkenCorpseKick
{
    /// <summary>ID の正規化と時刻の共通処理。</summary>
    public static class Norm
    {
        /// <summary>空白・制御文字を取り除き、64文字までにする。</summary>
        public static string Id(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c)) continue;
                sb.Append(c);
            }
            string r = sb.ToString();
            if (r.Length > 64) r = r.Substring(0, 64);
            return r;
        }

        /// <summary>同じ相手かどうかの比較用キー（大文字小文字を区別しない）。</summary>
        public static string Key(string s)
        {
            return Id(s).ToLowerInvariant();
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string Rate(int games, int kicks)
        {
            if (games <= 0) return "-";
            return (kicks * 100.0 / games).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }
    }

    /// <summary>設定。%APPDATA%\TekkenCorpseKick\settings.txt に key=value 形式で保存する。</summary>
    public class AppSettings
    {
        public string ShareUrl = "";
        public string ShareKey = "";
        // 読み取り範囲（画面全体に対する % ）。初期値は仮の値。
        public double RegionX = 55.0;
        public double RegionY = 70.0;
        public double RegionW = 40.0;
        public double RegionH = 8.0;
        public int AutoIntervalSec = 3;
        public bool AutoRead = false;
        public int CooldownSec = 60;
        public string ClientId = "";

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TekkenCorpseKick");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
        }

        static string FilePath
        {
            get { return Path.Combine(DataDir, "settings.txt"); }
        }

        static double D(string s, double def)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        static int I(string s, int def)
        {
            int v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int p = line.IndexOf('=');
                        if (p <= 0) continue;
                        string k = line.Substring(0, p).Trim();
                        string v = line.Substring(p + 1).Trim();
                        switch (k)
                        {
                            case "ShareUrl": s.ShareUrl = v; break;
                            case "ShareKey": s.ShareKey = v; break;
                            case "RegionX": s.RegionX = D(v, s.RegionX); break;
                            case "RegionY": s.RegionY = D(v, s.RegionY); break;
                            case "RegionW": s.RegionW = D(v, s.RegionW); break;
                            case "RegionH": s.RegionH = D(v, s.RegionH); break;
                            case "AutoIntervalSec": s.AutoIntervalSec = I(v, s.AutoIntervalSec); break;
                            case "AutoRead": s.AutoRead = (v == "1"); break;
                            case "CooldownSec": s.CooldownSec = I(v, s.CooldownSec); break;
                            case "ClientId": s.ClientId = v; break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 壊れていたら既定値で続行
            }
            if (s.AutoIntervalSec < 1) s.AutoIntervalSec = 1;
            if (s.CooldownSec < 0) s.CooldownSec = 0;
            if (string.IsNullOrEmpty(s.ClientId))
            {
                s.ClientId = Guid.NewGuid().ToString("N");
                s.Save();
            }
            return s;
        }

        public void Save()
        {
            try
            {
                CultureInfo ic = CultureInfo.InvariantCulture;
                List<string> lines = new List<string>();
                lines.Add("ShareUrl=" + (ShareUrl ?? "").Trim());
                lines.Add("ShareKey=" + (ShareKey ?? "").Trim());
                lines.Add("RegionX=" + RegionX.ToString("0.###", ic));
                lines.Add("RegionY=" + RegionY.ToString("0.###", ic));
                lines.Add("RegionW=" + RegionW.ToString("0.###", ic));
                lines.Add("RegionH=" + RegionH.ToString("0.###", ic));
                lines.Add("AutoIntervalSec=" + AutoIntervalSec.ToString(ic));
                lines.Add("AutoRead=" + (AutoRead ? "1" : "0"));
                lines.Add("CooldownSec=" + CooldownSec.ToString(ic));
                lines.Add("ClientId=" + ClientId);
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 保存できなくてもアプリは続行
            }
        }
    }

    public class Rec
    {
        public string Rid;
        public long TimeMs;
        public string Id;
        public bool Kicked;
        public bool Sent;
    }

    /// <summary>自分の記録（ローカル）。records.tsv に保存する。</summary>
    public class LocalStore
    {
        readonly object gate = new object();
        readonly List<Rec> recs = new List<Rec>();
        readonly string path;

        public LocalStore(string dir)
        {
            path = Path.Combine(dir, "records.tsv");
            try
            {
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 5) continue;
                        long t;
                        if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                        Rec r = new Rec();
                        r.Rid = f[0];
                        r.TimeMs = t;
                        r.Id = f[2];
                        r.Kicked = (f[3] == "1");
                        r.Sent = (f[4] == "1");
                        recs.Add(r);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        static string ToLine(Rec r)
        {
            return r.Rid + "\t" + r.TimeMs.ToString(CultureInfo.InvariantCulture) + "\t" + r.Id + "\t" + (r.Kicked ? "1" : "0") + "\t" + (r.Sent ? "1" : "0");
        }

        void SaveAllLocked()
        {
            try
            {
                List<string> lines = new List<string>();
                foreach (Rec r in recs) lines.Add(ToLine(r));
                File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// 記録を追加する。同じ相手に cooldownSec 秒以内の記録があれば追加せず false を返す（連打制限）。
        /// </summary>
        public bool TryAdd(string id, bool kicked, int cooldownSec, out Rec added)
        {
            added = null;
            string key = Norm.Key(id);
            if (key.Length == 0) return false;
            lock (gate)
            {
                long now = Norm.NowMs();
                for (int i = recs.Count - 1; i >= 0; i--)
                {
                    if (Norm.Key(recs[i].Id) != key) continue;
                    if (now - recs[i].TimeMs < (long)cooldownSec * 1000L) return false;
                    break; // 同じ相手の最新の記録だけ見ればよい
                }
                Rec r = new Rec();
                r.Rid = Guid.NewGuid().ToString("N");
                r.TimeMs = now;
                r.Id = Norm.Id(id);
                r.Kicked = kicked;
                r.Sent = false;
                recs.Add(r);
                try
                {
                    File.AppendAllText(path, ToLine(r) + "\r\n", new UTF8Encoding(false));
                }
                catch (Exception)
                {
                }
                added = r;
                return true;
            }
        }

        public void Stats(string id, out int games, out int kicks)
        {
            string key = Norm.Key(id);
            games = 0;
            kicks = 0;
            lock (gate)
            {
                foreach (Rec r in recs)
                {
                    if (Norm.Key(r.Id) != key) continue;
                    games++;
                    if (r.Kicked) kicks++;
                }
            }
        }

        public List<Rec> GetUnsent()
        {
            List<Rec> list = new List<Rec>();
            lock (gate)
            {
                foreach (Rec r in recs)
                {
                    if (!r.Sent) list.Add(r);
                }
            }
            return list;
        }

        public void MarkSent(string rid)
        {
            lock (gate)
            {
                foreach (Rec r in recs)
                {
                    if (r.Rid == rid) { r.Sent = true; break; }
                }
                SaveAllLocked();
            }
        }

        public int UnsentCount()
        {
            int n = 0;
            lock (gate)
            {
                foreach (Rec r in recs)
                {
                    if (!r.Sent) n++;
                }
            }
            return n;
        }
    }
}
