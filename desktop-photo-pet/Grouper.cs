// 似たカットのグループ化(知覚ハッシュ dHash)。
// Windows PowerShell 5.1 の Add-Type でコンパイルされるため、C# 5 の文法だけを使うこと。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

public static class Grouper
{
    static readonly string[] PhotoExt = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
    static readonly string[] VideoExt = { ".mp4", ".mov", ".wmv", ".avi", ".m4v" };

    public static bool IsVideo(string path)
    {
        return Array.IndexOf(VideoExt, Path.GetExtension(path).ToLowerInvariant()) >= 0;
    }

    static bool IsPhoto(string path)
    {
        return Array.IndexOf(PhotoExt, Path.GetExtension(path).ToLowerInvariant()) >= 0;
    }

    class Entry
    {
        public string Path;
        public long Len;
        public long Ticks;
        public ulong Hash;
        public bool HasHash;
    }

    // 戻り値: グループの一覧(各グループはファイルパスの一覧)
    public static List<List<string>> Build(string root, string cacheDir, int threshold, Action<string> log)
    {
        Directory.CreateDirectory(cacheDir);
        log("フォルダを調べています...");
        List<Entry> entries = new List<Entry>();
        foreach (string p in EnumerateSafe(root))
        {
            if (!IsPhoto(p) && !IsVideo(p)) continue;
            FileInfo fi = new FileInfo(p);
            Entry e = new Entry();
            e.Path = p;
            e.Len = fi.Length;
            e.Ticks = fi.LastWriteTimeUtc.Ticks;
            entries.Add(e);
        }
        entries.Sort(delegate(Entry a, Entry b) { return string.CompareOrdinal(a.Path, b.Path); });
        log("写真・動画: " + entries.Count + " 件");

        // 1) グループ化結果のキャッシュ(ファイル構成としきい値が同じなら再利用)
        string sig = Signature(entries, threshold);
        string groupsFile = System.IO.Path.Combine(cacheDir, "groups.tsv");
        List<List<string>> cached = LoadGroups(groupsFile, sig);
        if (cached != null)
        {
            log("グループ化の保存結果を再利用しました(" + cached.Count + " グループ)");
            return cached;
        }

        // 2) ハッシュのキャッシュ(新しい・変更されたファイルだけ計算)
        string hashFile = System.IO.Path.Combine(cacheDir, "hashes.tsv");
        Dictionary<string, string[]> old = LoadHashes(hashFile);
        List<Entry> todo = new List<Entry>();
        foreach (Entry e in entries)
        {
            if (IsVideo(e.Path)) continue;
            string[] v;
            if (old.TryGetValue(e.Path, out v) && v[0] == e.Len.ToString() && v[1] == e.Ticks.ToString())
            {
                ulong h;
                if (v[2].Length > 0 && ulong.TryParse(v[2], out h)) { e.Hash = h; e.HasHash = true; }
                // v[2] が空 = 以前読めなかったファイル。再計算しない
            }
            else
            {
                todo.Add(e);
            }
        }
        if (todo.Count > 0)
        {
            log("似ているか調べるための計算: " + todo.Count + " 枚(初回は時間がかかります)");
            int done = 0;
            int step = Math.Max(500, todo.Count / 20);
            Parallel.For(0, todo.Count, delegate(int i)
            {
                Entry e = todo[i];
                try { e.Hash = DHash(e.Path); e.HasHash = true; }
                catch (Exception) { e.HasHash = false; }
                int n = System.Threading.Interlocked.Increment(ref done);
                if (n % step == 0) log("  " + n + " / " + todo.Count);
            });
            SaveHashes(hashFile, entries);
        }

        // 3) グループ化
        List<List<string>> groups = new List<List<string>>();
        Dictionary<string, List<Entry>> byDir = new Dictionary<string, List<Entry>>();
        foreach (Entry e in entries)
        {
            if (IsVideo(e.Path) || !e.HasHash)
            {
                // 動画・読めない写真は1件ずつ別グループ
                List<string> single = new List<string>();
                single.Add(e.Path);
                groups.Add(single);
                continue;
            }
            string dir = System.IO.Path.GetDirectoryName(e.Path);
            List<Entry> list;
            if (!byDir.TryGetValue(dir, out list)) { list = new List<Entry>(); byDir[dir] = list; }
            list.Add(e);
        }
        foreach (KeyValuePair<string, List<Entry>> kv in byDir)
        {
            groups.AddRange(GroupFolder(kv.Value, threshold));
        }
        SaveGroups(groupsFile, sig, groups);
        log("グループ数: " + groups.Count);
        return groups;
    }

    // 同じ月フォルダの中で、ハッシュが近いものを連鎖的にまとめる
    static List<List<string>> GroupFolder(List<Entry> list, int threshold)
    {
        int n = list.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                if (Hamming(list[i].Hash, list[j].Hash) <= threshold)
                {
                    int a = Find(parent, i), b = Find(parent, j);
                    if (a != b) parent[b] = a;
                }
            }
        }
        Dictionary<int, List<string>> map = new Dictionary<int, List<string>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(parent, i);
            List<string> g;
            if (!map.TryGetValue(r, out g)) { g = new List<string>(); map[r] = g; }
            g.Add(list[i].Path);
        }
        return new List<List<string>>(map.Values);
    }

    static int Find(int[] parent, int x)
    {
        while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
        return x;
    }

    static int Hamming(ulong a, ulong b)
    {
        ulong x = a ^ b;
        int c = 0;
        while (x != 0) { x &= x - 1; c++; }
        return c;
    }

    // 9x8 のグレー画像で、左右の明るさの比較を 64bit にする
    static ulong DHash(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (Image img = Image.FromStream(fs, false, false))
        using (Bitmap small = new Bitmap(9, 8))
        {
            using (Graphics g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(img, new Rectangle(0, 0, 9, 8));
            }
            ulong hash = 0;
            int bit = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    Color l = small.GetPixel(x, y), r = small.GetPixel(x + 1, y);
                    int gl = l.R * 299 + l.G * 587 + l.B * 114;
                    int gr = r.R * 299 + r.G * 587 + r.B * 114;
                    if (gl > gr) hash |= (1UL << bit);
                    bit++;
                }
            }
            return hash;
        }
    }

    static IEnumerable<string> EnumerateSafe(string dir)
    {
        List<string> result = new List<string>();
        Stack<string> stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            string d = stack.Pop();
            try
            {
                result.AddRange(Directory.GetFiles(d));
                foreach (string sub in Directory.GetDirectories(d)) stack.Push(sub);
            }
            catch (Exception) { }
        }
        return result;
    }

    static string Signature(List<Entry> entries, int threshold)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("v1|").Append(threshold).Append('\n');
        foreach (Entry e in entries)
            sb.Append(e.Path).Append('|').Append(e.Len).Append('|').Append(e.Ticks).Append('\n');
        using (SHA1 sha = SHA1.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    static List<List<string>> LoadGroups(string file, string sig)
    {
        try
        {
            if (!File.Exists(file)) return null;
            string[] lines = File.ReadAllLines(file, Encoding.UTF8);
            if (lines.Length == 0 || lines[0] != sig) return null;
            List<List<string>> groups = new List<List<string>>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                groups.Add(new List<string>(lines[i].Split('\t')));
            }
            return groups;
        }
        catch (Exception) { return null; }
    }

    static void SaveGroups(string file, string sig, List<List<string>> groups)
    {
        try
        {
            List<string> lines = new List<string>();
            lines.Add(sig);
            foreach (List<string> g in groups) lines.Add(string.Join("\t", g.ToArray()));
            File.WriteAllLines(file, lines.ToArray(), Encoding.UTF8);
        }
        catch (Exception) { }
    }

    static Dictionary<string, string[]> LoadHashes(string file)
    {
        Dictionary<string, string[]> d = new Dictionary<string, string[]>();
        try
        {
            if (!File.Exists(file)) return d;
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length == 4) d[p[0]] = new string[] { p[1], p[2], p[3] };
            }
        }
        catch (Exception) { }
        return d;
    }

    static void SaveHashes(string file, List<Entry> entries)
    {
        try
        {
            List<string> lines = new List<string>();
            foreach (Entry e in entries)
            {
                if (IsVideo(e.Path)) continue;
                lines.Add(e.Path + "\t" + e.Len + "\t" + e.Ticks + "\t" + (e.HasHash ? e.Hash.ToString() : ""));
            }
            File.WriteAllLines(file, lines.ToArray(), Encoding.UTF8);
        }
        catch (Exception) { }
    }
}
