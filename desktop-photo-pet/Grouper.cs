// Perceptual-hash (dHash) grouping of photos. Videos are candidates too (one group each).
// Written in C# 5 syntax so it compiles with Windows PowerShell 5.1 Add-Type.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

public static class Grouper
{
    public static volatile int Done;
    public static volatile int Total;
    public static volatile int FromCache;

    static readonly string[] ImgExt = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
    static readonly string[] VidExt = { ".mp4", ".m4v", ".mov", ".wmv", ".avi" };
    static readonly object saveLock = new object();

    public static bool IsVideo(string path)
    {
        return VidExt.Contains(Path.GetExtension(path).ToLowerInvariant());
    }

    static double Lum(Color c) { return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; }

    static ulong DHash(string path)
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var img = Image.FromStream(fs, false, false))
        using (var mid = new Bitmap(72, 64))
        using (var bmp = new Bitmap(9, 8))
        {
            using (var g = Graphics.FromImage(mid))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, new Rectangle(0, 0, 72, 64));
            }
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(mid, new Rectangle(0, 0, 9, 8));
            }
            ulong h = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    h <<= 1;
                    if (Lum(bmp.GetPixel(x, y)) > Lum(bmp.GetPixel(x + 1, y))) h |= 1UL;
                }
            return h;
        }
    }

    static int Hamming(ulong a, ulong b)
    {
        ulong v = a ^ b;
        int n = 0;
        while (v != 0) { v &= v - 1; n++; }
        return n;
    }

    // cache line: relPath \t size \t lastWriteTicks \t hex hash ("-" = unreadable)
    static void SaveCache(string cachePath, ConcurrentDictionary<string, string> lines)
    {
        lock (saveLock)
        {
            string dir = Path.GetDirectoryName(cachePath);
            Directory.CreateDirectory(dir);
            string tmp = cachePath + ".tmp";
            File.WriteAllLines(tmp, lines.Values.ToArray(), new UTF8Encoding(false));
            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tmp, cachePath);
        }
    }

    // Returns groups; each group is an array of full paths. Pick one group, then one member.
    public static List<string[]> Build(string root, string cachePath, int threshold)
    {
        root = root.TrimEnd('\\', '/');
        Done = 0; Total = 0; FromCache = 0;

        var old = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(cachePath))
        {
            foreach (var line in File.ReadAllLines(cachePath, Encoding.UTF8))
            {
                var p = line.Split('\t');
                if (p.Length == 4) old[p[0]] = p;
            }
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => { string e = Path.GetExtension(f).ToLowerInvariant(); return ImgExt.Contains(e) || VidExt.Contains(e); })
            .ToList();

        var lines = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var hashes = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var todo = new List<string>();

        foreach (var f in files)
        {
            if (IsVideo(f)) continue;
            string rel = f.Substring(root.Length).TrimStart('\\', '/');
            var fi = new FileInfo(f);
            string[] c;
            if (old.TryGetValue(rel, out c) && c[1] == fi.Length.ToString() && c[2] == fi.LastWriteTimeUtc.Ticks.ToString())
            {
                hashes[f] = c[3];
                lines[rel] = string.Join("\t", c);
                FromCache++;
            }
            else todo.Add(f);
        }
        Total = todo.Count;

        int sinceSave = 0;
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.ForEach(todo, opt, f =>
        {
            string hex;
            try { hex = DHash(f).ToString("x16"); } catch { hex = "-"; }
            var fi = new FileInfo(f);
            string rel = f.Substring(root.Length).TrimStart('\\', '/');
            hashes[f] = hex;
            lines[rel] = rel + "\t" + fi.Length + "\t" + fi.LastWriteTimeUtc.Ticks + "\t" + hex;
            System.Threading.Interlocked.Increment(ref Done);
            if (System.Threading.Interlocked.Increment(ref sinceSave) % 2000 == 0)
            {
                try { SaveCache(cachePath, lines); } catch { }
            }
        });
        try { SaveCache(cachePath, lines); } catch { }

        // group within the same folder (same month folder) by Hamming distance (union-find)
        var result = new List<string[]>();
        foreach (var dirGroup in files.GroupBy(f => Path.GetDirectoryName(f), StringComparer.OrdinalIgnoreCase))
        {
            var items = dirGroup.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            int n = items.Count;
            var parent = new int[n];
            var hv = new ulong[n];
            var ok = new bool[n];
            for (int i = 0; i < n; i++)
            {
                parent[i] = i;
                string hex;
                if (!IsVideo(items[i]) && hashes.TryGetValue(items[i], out hex) && hex != "-")
                {
                    hv[i] = Convert.ToUInt64(hex, 16);
                    ok[i] = true;
                }
            }
            Func<int, int> find = null;
            find = x => { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
            for (int i = 0; i < n; i++)
            {
                if (!ok[i]) continue;
                for (int j = i + 1; j < n; j++)
                {
                    if (!ok[j]) continue;
                    if (Hamming(hv[i], hv[j]) <= threshold) parent[find(j)] = find(i);
                }
            }
            foreach (var g in Enumerable.Range(0, n).GroupBy(i => find(i)))
                result.Add(g.Select(i => items[i]).ToArray());
        }
        return result;
    }
}
