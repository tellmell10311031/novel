// Grouper.cs - Windows PowerShell 5.1 (Add-Type, C# 5) only. ASCII only on purpose.
// Scans a folder for photos/videos, computes dHash for photos, and groups similar shots.
// Notes for C# 5: no ?., no string interpolation, no nameof, no expression-bodied members.
// Counters are plain static int fields used with Interlocked (never volatile -> no CS0420).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public sealed class MediaEntry
{
    public string Path;
    public bool IsVideo;
    public long Size;
    public long Ticks;
    public bool HasHash;
    public ulong Hash;
    public bool HashFailed;
}

public sealed class ScanResult
{
    public List<MediaEntry> Entries = new List<MediaEntry>();
    public Dictionary<string, int> SkippedByExt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    public int TotalFiles;
    public int UnreadableDirs;
    public int UnreadableFiles;
    public int PhotoCount;
    public int VideoCount;
    public int SniffedCount;
}

public static class NativeWin
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public static void EnableDpiAware()
    {
        try { SetProcessDPIAware(); } catch (Exception) { }
    }

    // Places the window at exact pixel bounds, topmost, shown.
    public static void PlaceTopmost(IntPtr hwnd, int x, int y, int w, int h)
    {
        SetWindowPos(hwnd, new IntPtr(-1), x, y, w, h, 0x0040);
    }
}

public static class Grouper
{
    private static readonly HashSet<string> PhotoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".webp",
        ".tif", ".tiff", ".heic", ".heif", ".hif", ".avif"
    };

    private static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".qt", ".avi", ".wmv", ".asf", ".mkv", ".webm",
        ".3gp", ".3g2", ".mpg", ".mpeg", ".mpe", ".mts", ".m2ts", ".flv", ".vob"
    };

    // progress counters (plain fields, touched only through Interlocked / Thread.Volatile*)
    private static int total;
    private static int done;
    private static int newFailed;
    private static int cacheHits;
    private static int finished;
    private static int failedTotal;
    private static string error = "";
    private static readonly object sync = new object();
    private static readonly List<string> failedExamples = new List<string>();
    private static int lastSaveTick;
    private static List<MediaEntry[]> groups = new List<MediaEntry[]>();

    public static int Total { get { return Thread.VolatileRead(ref total); } }
    public static int Done { get { return Thread.VolatileRead(ref done); } }
    public static int NewFailed { get { return Thread.VolatileRead(ref newFailed); } }
    public static int CacheHits { get { return Thread.VolatileRead(ref cacheHits); } }
    public static int FailedTotal { get { return Thread.VolatileRead(ref failedTotal); } }
    public static bool Finished { get { return Thread.VolatileRead(ref finished) != 0; } }
    public static string Error { get { lock (sync) { return error; } } }
    public static List<MediaEntry[]> Groups { get { lock (sync) { return groups; } } }
    public static string[] FailedExamples { get { lock (sync) { return failedExamples.ToArray(); } } }

    // ---------------------------------------------------------------- scan
    public static ScanResult Scan(string root)
    {
        ScanResult r = new ScanResult();
        Stack<string> stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            string[] files;
            string[] subs;
            try
            {
                files = Directory.GetFiles(dir);
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception)
            {
                r.UnreadableDirs++;
                continue;
            }
            foreach (string s in subs) { stack.Push(s); }
            foreach (string file in files)
            {
                r.TotalFiles++;
                try
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    int kind = 0;
                    if (PhotoExt.Contains(ext)) { kind = 1; }
                    else if (VideoExt.Contains(ext)) { kind = 2; }
                    else
                    {
                        kind = Sniff(file);
                        if (kind != 0) { r.SniffedCount++; }
                    }
                    if (kind == 0)
                    {
                        string key = ext.Length == 0 ? "(none)" : ext;
                        int c;
                        r.SkippedByExt.TryGetValue(key, out c);
                        r.SkippedByExt[key] = c + 1;
                        continue;
                    }
                    FileInfo fi = new FileInfo(file);
                    MediaEntry e = new MediaEntry();
                    e.Path = file;
                    e.IsVideo = (kind == 2);
                    e.Size = fi.Length;
                    e.Ticks = fi.LastWriteTimeUtc.Ticks;
                    r.Entries.Add(e);
                    if (e.IsVideo) { r.VideoCount++; } else { r.PhotoCount++; }
                }
                catch (Exception)
                {
                    r.UnreadableFiles++;
                }
            }
        }
        return r;
    }

    // 0 = not media, 1 = photo, 2 = video (judged from the first bytes)
    private static int Sniff(string path)
    {
        byte[] b = new byte[16];
        int n = 0;
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                n = fs.Read(b, 0, 16);
            }
        }
        catch (Exception) { return 0; }
        if (n < 4) { return 0; }
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) { return 1; }
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) { return 1; }
        if (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) { return 1; }
        if (b[0] == 0x42 && b[1] == 0x4D && n >= 14) { return 1; }
        if (b[0] == 0x49 && b[1] == 0x49 && b[2] == 0x2A && b[3] == 0x00) { return 1; }
        if (b[0] == 0x4D && b[1] == 0x4D && b[2] == 0x00 && b[3] == 0x2A) { return 1; }
        if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) { return 2; }
        if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) { return 2; }
        if (b[0] == 0x46 && b[1] == 0x4C && b[2] == 0x56 && b[3] == 0x01) { return 2; }
        if (b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0xBA) { return 2; }
        if (n >= 12)
        {
            string head = Encoding.ASCII.GetString(b, 0, 12);
            if (head.StartsWith("RIFF", StringComparison.Ordinal))
            {
                string kindStr = head.Substring(8, 4);
                if (kindStr == "WEBP") { return 1; }
                if (kindStr == "AVI ") { return 2; }
                return 0;
            }
            if (head.Substring(4, 4) == "ftyp")
            {
                string brand = head.Substring(8, 4).ToLowerInvariant();
                if (brand == "heic" || brand == "heix" || brand == "heim" || brand == "heis" ||
                    brand == "mif1" || brand == "msf1" || brand == "avif" || brand == "avis")
                {
                    return 1;
                }
                return 2;
            }
        }
        return 0;
    }

    // ---------------------------------------------------------------- hash + group (background thread)
    public static void Start(List<MediaEntry> entries, string cacheFile, int threshold)
    {
        Interlocked.Exchange(ref total, 0);
        Interlocked.Exchange(ref done, 0);
        Interlocked.Exchange(ref newFailed, 0);
        Interlocked.Exchange(ref cacheHits, 0);
        Interlocked.Exchange(ref failedTotal, 0);
        Interlocked.Exchange(ref finished, 0);
        lastSaveTick = Environment.TickCount;

        Thread t = new Thread(delegate ()
        {
            try
            {
                Work(entries, cacheFile, threshold);
            }
            catch (Exception ex)
            {
                lock (sync) { error = ex.Message; }
            }
            Interlocked.Exchange(ref finished, 1);
        });
        t.IsBackground = true;
        t.Start();
    }

    private static void Work(List<MediaEntry> entries, string cacheFile, int threshold)
    {
        Dictionary<string, string[]> cache = LoadCache(cacheFile);
        List<MediaEntry> todo = new List<MediaEntry>();
        foreach (MediaEntry e in entries)
        {
            if (e.IsVideo) { continue; }
            string[] c;
            if (cache.TryGetValue(e.Path, out c) &&
                c[1] == e.Size.ToString(CultureInfo.InvariantCulture) &&
                c[2] == e.Ticks.ToString(CultureInfo.InvariantCulture))
            {
                if (c[3] == "F")
                {
                    e.HashFailed = true;
                    Interlocked.Increment(ref cacheHits);
                    continue;
                }
                ulong h;
                if (ulong.TryParse(c[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h))
                {
                    e.Hash = h;
                    e.HasHash = true;
                    Interlocked.Increment(ref cacheHits);
                    continue;
                }
            }
            todo.Add(e);
        }
        Interlocked.Exchange(ref total, todo.Count);

        ParallelOptions opt = new ParallelOptions();
        opt.MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount);
        Parallel.ForEach(todo, opt, delegate (MediaEntry e)
        {
            try
            {
                e.Hash = DHash(e.Path);
                e.HasHash = true;
            }
            catch (Exception ex)
            {
                e.HashFailed = true;
                Interlocked.Increment(ref newFailed);
                lock (sync)
                {
                    if (failedExamples.Count < 5)
                    {
                        failedExamples.Add(e.Path + " : " + ex.GetType().Name);
                    }
                }
            }
            Interlocked.Increment(ref done);
            MaybeSave(entries, cacheFile);
        });

        SaveCache(entries, cacheFile);

        int failed = 0;
        foreach (MediaEntry e in entries)
        {
            if (!e.IsVideo && e.HashFailed) { failed++; }
        }
        Interlocked.Exchange(ref failedTotal, failed);

        List<MediaEntry[]> result = BuildGroups(entries, threshold);
        lock (sync) { groups = result; }
    }

    private static void MaybeSave(List<MediaEntry> entries, string cacheFile)
    {
        if (Environment.TickCount - lastSaveTick < 60000) { return; }
        lock (sync)
        {
            if (Environment.TickCount - lastSaveTick < 60000) { return; }
            lastSaveTick = Environment.TickCount;
        }
        SaveCache(entries, cacheFile);
    }

    private static ulong DHash(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (Image img = Image.FromStream(fs, false, false))
        using (Bitmap bmp = new Bitmap(9, 8, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(img, new Rectangle(0, 0, 9, 8));
            }
            int[,] gray = new int[9, 8];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    gray[x, y] = c.R * 299 + c.G * 587 + c.B * 114;
                }
            }
            ulong hash = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    hash <<= 1;
                    if (gray[x, y] > gray[x + 1, y]) { hash |= 1UL; }
                }
            }
            return hash;
        }
    }

    private static int Popcount(ulong x)
    {
        int c = 0;
        while (x != 0) { x &= x - 1; c++; }
        return c;
    }

    private static int Find(int[] p, int i)
    {
        while (p[i] != i)
        {
            p[i] = p[p[i]];
            i = p[i];
        }
        return i;
    }

    // Similar photos in the same folder -> one group. Videos / failed photos -> one group each.
    private static List<MediaEntry[]> BuildGroups(List<MediaEntry> entries, int threshold)
    {
        List<MediaEntry[]> result = new List<MediaEntry[]>();
        Dictionary<string, List<MediaEntry>> byDir = new Dictionary<string, List<MediaEntry>>();
        foreach (MediaEntry e in entries)
        {
            if (e.IsVideo || !e.HasHash)
            {
                result.Add(new MediaEntry[] { e });
                continue;
            }
            string dir = (Path.GetDirectoryName(e.Path) ?? "").ToLowerInvariant();
            List<MediaEntry> list;
            if (!byDir.TryGetValue(dir, out list))
            {
                list = new List<MediaEntry>();
                byDir[dir] = list;
            }
            list.Add(e);
        }
        foreach (KeyValuePair<string, List<MediaEntry>> kv in byDir)
        {
            List<MediaEntry> list = kv.Value;
            int n = list.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) { parent[i] = i; }
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (Popcount(list[i].Hash ^ list[j].Hash) <= threshold)
                    {
                        int a = Find(parent, i);
                        int b = Find(parent, j);
                        if (a != b) { parent[b] = a; }
                    }
                }
            }
            Dictionary<int, List<MediaEntry>> members = new Dictionary<int, List<MediaEntry>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                List<MediaEntry> m;
                if (!members.TryGetValue(root, out m))
                {
                    m = new List<MediaEntry>();
                    members[root] = m;
                }
                m.Add(list[i]);
            }
            foreach (KeyValuePair<int, List<MediaEntry>> g in members)
            {
                result.Add(g.Value.ToArray());
            }
        }
        return result;
    }

    // ---------------------------------------------------------------- cache (TSV: path, size, ticks, hex|F)
    private static Dictionary<string, string[]> LoadCache(string file)
    {
        Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(file)) { return d; }
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length == 4) { d[p[0]] = p; }
            }
        }
        catch (Exception) { }
        return d;
    }

    private static void SaveCache(List<MediaEntry> entries, string file)
    {
        try
        {
            lock (sync)
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
                string tmp = file + ".tmp";
                using (StreamWriter w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    foreach (MediaEntry e in entries)
                    {
                        if (e.IsVideo) { continue; }
                        string v = null;
                        if (e.HasHash) { v = e.Hash.ToString("x16", CultureInfo.InvariantCulture); }
                        else if (e.HashFailed) { v = "F"; }
                        if (v == null) { continue; }
                        w.Write(e.Path);
                        w.Write('\t');
                        w.Write(e.Size.ToString(CultureInfo.InvariantCulture));
                        w.Write('\t');
                        w.Write(e.Ticks.ToString(CultureInfo.InvariantCulture));
                        w.Write('\t');
                        w.WriteLine(v);
                    }
                }
                if (File.Exists(file)) { File.Delete(file); }
                File.Move(tmp, file);
            }
        }
        catch (Exception) { }
    }
}
