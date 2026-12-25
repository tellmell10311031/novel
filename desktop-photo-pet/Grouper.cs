// Grouper.cs - scan media files, compute dHash (perceptual hash), group similar shots.
// C# 5 syntax only (compiled by Add-Type on PowerShell 5.1). ASCII only on purpose.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Threading;

public static class Grouper
{
    static readonly HashSet<string> PhotoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".webp",
        ".tif", ".tiff", ".heic", ".heif", ".hif", ".avif", ".ico", ".jxr", ".wdp" };

    static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".mp4", ".m4v", ".mov", ".qt", ".avi", ".wmv", ".asf", ".mkv", ".webm",
        ".3gp", ".3g2", ".mts", ".m2ts", ".ts", ".mpg", ".mpeg", ".flv", ".mod" };

    // ---- scan results (read from PowerShell) ----
    public static List<string> PhotoFiles = new List<string>();
    public static List<string> VideoFiles = new List<string>();
    public static HashSet<string> VideoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public static Dictionary<string, int> SkippedByExt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    public static int UnreadableDirs;
    public static int SniffedFiles;

    // ---- build results ----
    public static int Failed;
    public static int CacheHits;
    public static List<string> FailedExamples = new List<string>();
    public static int FailedTotal;
    public static int Done;

    static int nextIdx;
    static string[] wPaths;
    static string[] wValues;
    static int[] wTodo;

    public static bool IsVideo(string path) { return VideoSet.Contains(path); }

    public static void Scan(string root)
    {
        PhotoFiles.Clear(); VideoFiles.Clear(); VideoSet.Clear(); SkippedByExt.Clear();
        UnreadableDirs = 0; SniffedFiles = 0;
        Stack<string> stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            string[] files = null;
            string[] subs = null;
            bool bad = false;
            try { files = Directory.GetFiles(dir); } catch (Exception) { bad = true; }
            try { subs = Directory.GetDirectories(dir); } catch (Exception) { bad = true; }
            if (bad) UnreadableDirs++;
            if (subs != null) foreach (string s in subs) stack.Push(s);
            if (files == null) continue;
            foreach (string f in files)
            {
                int kind = Classify(f);
                if (kind == 1) PhotoFiles.Add(f);
                else if (kind == 2) { VideoFiles.Add(f); VideoSet.Add(f); }
                else
                {
                    string ext = Path.GetExtension(f);
                    if (string.IsNullOrEmpty(ext)) ext = "(none)";
                    int c;
                    SkippedByExt.TryGetValue(ext, out c);
                    SkippedByExt[ext] = c + 1;
                }
            }
        }
    }

    // 0 = other, 1 = photo, 2 = video
    static int Classify(string path)
    {
        string ext = Path.GetExtension(path);
        if (PhotoExt.Contains(ext)) return 1;
        if (VideoExt.Contains(ext)) return 2;
        // unknown or missing extension: look at the first bytes
        SniffedFiles++;
        byte[] h = new byte[16];
        int n = 0;
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                n = fs.Read(h, 0, 16);
        }
        catch (Exception) { return 0; }
        if (n < 8) return 0;
        if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return 1;                                  // JPEG
        if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return 1;                  // PNG
        if (h[0] == 'G' && h[1] == 'I' && h[2] == 'F' && h[3] == '8') return 1;                      // GIF
        if (h[0] == 'B' && h[1] == 'M') return 1;                                                    // BMP
        if (h[0] == 'I' && h[1] == 'I' && h[2] == 0x2A && h[3] == 0) return 1;                       // TIFF
        if (h[0] == 'M' && h[1] == 'M' && h[2] == 0 && h[3] == 0x2A) return 1;                       // TIFF
        if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F')
        {
            if (h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return 1;                // WEBP
            if (h[8] == 'A' && h[9] == 'V' && h[10] == 'I') return 2;                                // AVI
        }
        if (n >= 12 && h[4] == 'f' && h[5] == 't' && h[6] == 'y' && h[7] == 'p')                     // ISO base media
        {
            string brand = ("" + (char)h[8] + (char)h[9] + (char)h[10] + (char)h[11]).ToLowerInvariant();
            if (brand == "heic" || brand == "heix" || brand == "hevc" || brand == "hevx" ||
                brand == "mif1" || brand == "msf1" || brand == "heif" || brand == "avif") return 1;
            return 2;
        }
        if (h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3) return 2;                  // MKV / WEBM
        if (h[0] == 0x30 && h[1] == 0x26 && h[2] == 0xB2 && h[3] == 0x75) return 2;                  // ASF / WMV
        return 0;
    }

    // ---------------- hashing ----------------

    static int Gray(Bitmap b, int x, int y)
    {
        Color c = b.GetPixel(x, y);
        return c.R * 299 + c.G * 587 + c.B * 114;
    }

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
            ulong hash = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    hash <<= 1;
                    if (Gray(bmp, x, y) > Gray(bmp, x + 1, y)) hash |= 1UL;
                }
            return hash;
        }
    }

    static int Hamming(ulong a, ulong b)
    {
        ulong v = a ^ b;
        int c = 0;
        while (v != 0) { v &= v - 1; c++; }
        return c;
    }

    static void Worker()
    {
        while (true)
        {
            int k = Interlocked.Increment(ref nextIdx) - 1;
            if (k >= wTodo.Length) return;
            int i = wTodo[k];
            try
            {
                ulong h = DHash(wPaths[i]);
                wValues[i] = h.ToString("x16", CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                wValues[i] = "FAIL";
                Interlocked.Increment(ref Failed);
                lock (FailedExamples)
                {
                    if (FailedExamples.Count < 5)
                    {
                        string m = ex.Message;
                        if (m != null) m = m.Replace("\r", " ").Replace("\n", " ");
                        FailedExamples.Add(wPaths[i] + " : " + m);
                    }
                }
            }
            finally
            {
                Interlocked.Increment(ref Done);
            }
        }
    }

    static bool AnyAlive(Thread[] ts)
    {
        foreach (Thread t in ts) if (t.IsAlive) return true;
        return false;
    }

    // ---------------- cache ----------------
    // line: path <TAB> size <TAB> lastWriteTicks <TAB> hex16 | FAIL

    static Dictionary<string, string[]> LoadCache(string cachePath)
    {
        Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(cachePath)) return d;
            foreach (string line in File.ReadAllLines(cachePath))
            {
                string[] p = line.Split('\t');
                if (p.Length == 4) d[p[0]] = new string[] { p[1], p[2], p[3] };
            }
        }
        catch (Exception) { }
        return d;
    }

    static void SaveCache(string cachePath, string[] paths, long[] sizes, long[] ticks, string[] values)
    {
        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = cachePath + ".tmp";
            using (StreamWriter w = new StreamWriter(tmp, false, new System.Text.UTF8Encoding(false)))
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    string v = values[i];
                    if (v == null || sizes[i] < 0) continue;
                    w.Write(paths[i]); w.Write('\t');
                    w.Write(sizes[i].ToString(CultureInfo.InvariantCulture)); w.Write('\t');
                    w.Write(ticks[i].ToString(CultureInfo.InvariantCulture)); w.Write('\t');
                    w.WriteLine(v);
                }
            }
            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tmp, cachePath);
        }
        catch (Exception) { }
    }

    // ---------------- grouping ----------------

    static int Find(int[] parent, int x)
    {
        while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
        return x;
    }

    // Returns groups (each is an array of file paths).
    // Photos: similar shots in the same folder are merged. Failed photos and videos: one group each.
    public static List<string[]> Build(string cachePath, int threshold)
    {
        Failed = 0; Done = 0; CacheHits = 0; nextIdx = 0;
        FailedExamples.Clear();

        int n = PhotoFiles.Count;
        string[] paths = PhotoFiles.ToArray();
        long[] sizes = new long[n];
        long[] ticks = new long[n];
        string[] values = new string[n];
        Dictionary<string, string[]> cache = LoadCache(cachePath);
        List<int> todo = new List<int>();
        for (int i = 0; i < n; i++)
        {
            try
            {
                FileInfo fi = new FileInfo(paths[i]);
                sizes[i] = fi.Length;
                ticks[i] = fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception) { sizes[i] = -1; ticks[i] = 0; }
            string[] e;
            if (sizes[i] >= 0 && cache.TryGetValue(paths[i], out e) &&
                e[0] == sizes[i].ToString(CultureInfo.InvariantCulture) &&
                e[1] == ticks[i].ToString(CultureInfo.InvariantCulture))
            {
                values[i] = e[2];
                CacheHits++;
            }
            else todo.Add(i);
        }

        wPaths = paths; wValues = values; wTodo = todo.ToArray();
        int count = Math.Max(1, Environment.ProcessorCount);
        Thread[] threads = new Thread[count];
        for (int t = 0; t < count; t++)
        {
            threads[t] = new Thread(Worker);
            threads[t].IsBackground = true;
            threads[t].Start();
        }
        DateTime lastSave = DateTime.UtcNow;
        while (AnyAlive(threads))
        {
            Thread.Sleep(500);
            Console.Write("\r  " + Thread.VolatileRead(ref Done) + " / " + wTodo.Length +
                          "  (failed: " + Thread.VolatileRead(ref Failed) + ")      ");
            if ((DateTime.UtcNow - lastSave).TotalSeconds >= 60)
            {
                SaveCache(cachePath, paths, sizes, ticks, values);
                lastSave = DateTime.UtcNow;
            }
        }
        foreach (Thread t in threads) t.Join();
        if (wTodo.Length > 0) Console.WriteLine();
        SaveCache(cachePath, paths, sizes, ticks, values);

        // count failures including cached ones
        int failedAll = 0;
        for (int i = 0; i < n; i++) if (values[i] == "FAIL" || values[i] == null) failedAll++;
        FailedTotal = failedAll;

        List<string[]> groups = new List<string[]>();
        Dictionary<string, List<int>> byDir = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < n; i++)
        {
            if (values[i] == null || values[i] == "FAIL")
            {
                groups.Add(new string[] { paths[i] });
                continue;
            }
            string dir = Path.GetDirectoryName(paths[i]);
            if (dir == null) dir = "";
            List<int> l;
            if (!byDir.TryGetValue(dir, out l)) { l = new List<int>(); byDir[dir] = l; }
            l.Add(i);
        }

        foreach (KeyValuePair<string, List<int>> kv in byDir)
        {
            List<int> m = kv.Value;
            int cnt = m.Count;
            ulong[] hs = new ulong[cnt];
            for (int a = 0; a < cnt; a++)
            {
                ulong hv;
                if (!ulong.TryParse(values[m[a]], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hv)) hv = 0;
                hs[a] = hv;
            }
            int[] parent = new int[cnt];
            for (int a = 0; a < cnt; a++) parent[a] = a;
            for (int a = 0; a < cnt; a++)
                for (int b = a + 1; b < cnt; b++)
                    if (Hamming(hs[a], hs[b]) <= threshold)
                    {
                        int ra = Find(parent, a), rb = Find(parent, b);
                        if (ra != rb) parent[rb] = ra;
                    }
            Dictionary<int, List<string>> clusters = new Dictionary<int, List<string>>();
            for (int a = 0; a < cnt; a++)
            {
                int r = Find(parent, a);
                List<string> cl;
                if (!clusters.TryGetValue(r, out cl)) { cl = new List<string>(); clusters[r] = cl; }
                cl.Add(paths[m[a]]);
            }
            foreach (KeyValuePair<int, List<string>> c in clusters) groups.Add(c.Value.ToArray());
        }

        foreach (string v in VideoFiles) groups.Add(new string[] { v });
        return groups;
    }
}
