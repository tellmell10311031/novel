// C# 5 互換(Windows PowerShell 5.1 の Add-Type で読み込まれます)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public class ScanResult
{
    public List<string> Photos = new List<string>();
    public List<string> Videos = new List<string>();
    // 拡張子ごとの「対象外にしたファイル数」(拡張子なしは "(なし)")
    public Dictionary<string, int> Skipped = new Dictionary<string, int>();
    public int DirErrors;
}

public class GroupResult
{
    public List<string[]> Groups = new List<string[]>();
    public HashSet<string> VideoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int HashFailed;      // 似ているかの計算に失敗した枚数(1枚ずつ別グループで続行)
    public int Computed;        // 今回新しく計算した枚数
    public int Reused;          // キャッシュを再利用した枚数
}

public class HashEntry
{
    public long Size;
    public long Ticks;
    public ulong Hash;
    public bool Ok;
}

public static class Grouper
{
    public static volatile int Done;
    public static volatile int Total;

    static readonly HashSet<string> ImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff",
        ".heic", ".heif", ".avif", ".dng" };
    static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".mkv", ".webm", ".3gp", ".3g2", ".mts", ".m2ts",
        ".mpg", ".mpeg", ".asf", ".flv" };

    // ---------- フォルダの走査 ----------
    public static ScanResult Scan(string root)
    {
        ScanResult r = new ScanResult();
        Stack<string> stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            try
            {
                foreach (string sub in Directory.EnumerateDirectories(dir)) stack.Push(sub);
            }
            catch (Exception) { r.DirErrors++; }
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir)) Classify(f, r);
            }
            catch (Exception) { r.DirErrors++; }
        }
        r.Photos.Sort(StringComparer.OrdinalIgnoreCase);
        r.Videos.Sort(StringComparer.OrdinalIgnoreCase);
        return r;
    }

    static void Classify(string path, ScanResult r)
    {
        string ext = Path.GetExtension(path);
        if (ImageExt.Contains(ext)) { r.Photos.Add(path); return; }
        if (VideoExt.Contains(ext)) { r.Videos.Add(path); return; }
        // 拡張子がない/未知のファイルは、中身の先頭バイトで判定する
        int kind = Sniff(path);
        if (kind == 1) { r.Photos.Add(path); return; }
        if (kind == 2) { r.Videos.Add(path); return; }
        string key = string.IsNullOrEmpty(ext) ? "(なし)" : ext.ToLowerInvariant();
        int n;
        r.Skipped.TryGetValue(key, out n);
        r.Skipped[key] = n + 1;
    }

    // 0=不明 1=写真 2=動画
    static int Sniff(string path)
    {
        byte[] b = new byte[16];
        int len = 0;
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                len = fs.Read(b, 0, 16);
        }
        catch (Exception) { return 0; }
        if (len < 12) return 0;
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return 1;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return 1;
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return 1;
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return 1;
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'A' && b[9] == 'V' && b[10] == 'I') return 2;
        if (b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p')
        {
            string brand = Encoding.ASCII.GetString(b, 8, 4);
            if (brand == "heic" || brand == "heix" || brand == "mif1" || brand == "msf1" || brand == "heif" || brand == "avif") return 1;
            return 2;
        }
        if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return 2; // mkv/webm
        return 0;
    }

    // ---------- 知覚ハッシュ(dHash 64bit) ----------
    static ulong DHash(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (Image img = Image.FromStream(fs, false, false))
        using (Bitmap bmp = new Bitmap(9, 8, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, new Rectangle(0, 0, 9, 8));
            }
            int[] gray = new int[72];
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 9; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    gray[y * 9 + x] = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                }
            ulong h = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    h <<= 1;
                    if (gray[y * 9 + x] > gray[y * 9 + x + 1]) h |= 1UL;
                }
            return h;
        }
    }

    static int Hamming(ulong a, ulong b)
    {
        ulong v = a ^ b;
        int c = 0;
        while (v != 0) { v &= v - 1; c++; }
        return c;
    }

    // ---------- キャッシュ ----------
    static Dictionary<string, HashEntry> LoadCache(string cachePath)
    {
        Dictionary<string, HashEntry> d = new Dictionary<string, HashEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(cachePath)) return d;
            foreach (string line in File.ReadAllLines(cachePath, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length != 4) continue;
                HashEntry e = new HashEntry();
                long.TryParse(p[1], out e.Size);
                long.TryParse(p[2], out e.Ticks);
                if (p[3] == "F") e.Ok = false;
                else
                {
                    e.Ok = ulong.TryParse(p[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out e.Hash);
                }
                d[p[0]] = e;
            }
        }
        catch (Exception) { d.Clear(); } // 壊れたキャッシュは捨てて作り直す
        return d;
    }

    static void SaveCache(string cachePath, IDictionary<string, HashEntry> d)
    {
        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = cachePath + ".tmp";
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, HashEntry> kv in d)
            {
                if (kv.Key.IndexOf('\t') >= 0) continue;
                sb.Append(kv.Key).Append('\t').Append(kv.Value.Size).Append('\t').Append(kv.Value.Ticks).Append('\t')
                  .Append(kv.Value.Ok ? kv.Value.Hash.ToString("x16", CultureInfo.InvariantCulture) : "F").Append('\n');
            }
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tmp, cachePath);
        }
        catch (Exception) { /* 保存できなくても動作は続ける */ }
    }

    // ---------- グループ化 ----------
    public static Task<GroupResult> BuildAsync(List<string> photos, List<string> videos, string cachePath, int threshold)
    {
        return Task.Run(() => Build(photos, videos, cachePath, threshold));
    }

    public static GroupResult Build(List<string> photos, List<string> videos, string cachePath, int threshold)
    {
        GroupResult res = new GroupResult();
        Dictionary<string, HashEntry> old = LoadCache(cachePath);
        ConcurrentDictionary<string, HashEntry> cur = new ConcurrentDictionary<string, HashEntry>(StringComparer.OrdinalIgnoreCase);
        List<string> todo = new List<string>();
        Dictionary<string, long[]> info = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);

        foreach (string p in photos)
        {
            long size = 0, ticks = 0;
            try { FileInfo fi = new FileInfo(p); size = fi.Length; ticks = fi.LastWriteTimeUtc.Ticks; } catch (Exception) { }
            info[p] = new long[] { size, ticks };
            HashEntry e;
            if (old.TryGetValue(p, out e) && e.Size == size && e.Ticks == ticks) { cur[p] = e; res.Reused++; }
            else todo.Add(p);
        }
        Total = todo.Count;
        Done = 0;

        ParallelOptions po = new ParallelOptions();
        po.MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1);
        int batch = 2000;
        for (int i = 0; i < todo.Count; i += batch)
        {
            List<string> part = todo.GetRange(i, Math.Min(batch, todo.Count - i));
            Parallel.ForEach(part, po, delegate(string p)
            {
                HashEntry e = new HashEntry();
                e.Size = info[p][0];
                e.Ticks = info[p][1];
                try { e.Hash = DHash(p); e.Ok = true; }
                catch (Exception) { e.Ok = false; }   // 1枚の失敗では止めない
                cur[p] = e;
                Interlocked.Increment(ref Done);
            });
            res.Computed += part.Count;
            SaveCache(cachePath, cur);                 // 途中で止めても続きから再開できる
        }
        if (todo.Count == 0 || old.Count != cur.Count) SaveCache(cachePath, cur);

        // フォルダ(撮影月)ごとに、似ているものを連結してグループ化
        Dictionary<string, List<string>> byDir = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string p in photos)
        {
            string d = Path.GetDirectoryName(p) ?? "";
            List<string> l;
            if (!byDir.TryGetValue(d, out l)) { l = new List<string>(); byDir[d] = l; }
            l.Add(p);
        }
        foreach (KeyValuePair<string, List<string>> kv in byDir)
        {
            List<string> files = kv.Value;
            List<string> ok = new List<string>();
            foreach (string p in files)
            {
                if (cur[p].Ok) ok.Add(p);
                else { res.HashFailed++; res.Groups.Add(new string[] { p }); }
            }
            int n = ok.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            ulong[] h = new ulong[n];
            for (int i = 0; i < n; i++) h[i] = cur[ok[i]].Hash;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (Hamming(h[i], h[j]) <= threshold)
                    {
                        int a = Find(parent, i), b = Find(parent, j);
                        if (a != b) parent[b] = a;
                    }
            Dictionary<int, List<string>> gs = new Dictionary<int, List<string>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                List<string> l;
                if (!gs.TryGetValue(root, out l)) { l = new List<string>(); gs[root] = l; }
                l.Add(ok[i]);
            }
            foreach (List<string> l in gs.Values) res.Groups.Add(l.ToArray());
        }

        // 動画は中身を比べず、1本ずつ別グループ
        foreach (string v in videos)
        {
            res.Groups.Add(new string[] { v });
            res.VideoSet.Add(v);
        }
        return res;
    }

    static int Find(int[] parent, int x)
    {
        while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
        return x;
    }
}
