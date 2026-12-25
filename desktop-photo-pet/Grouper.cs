// Grouper.cs - scan media files, compute dHash, group similar shots.
// Must compile with Add-Type on Windows PowerShell 5.1 (C# 5): no ?. / $"" / nameof / expression-bodied members.
// NOTE: no volatile fields are used, so Interlocked.Increment(ref ...) never hits CS0420.
// Keep this file ASCII-only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

public class ScanResult
{
    public List<string> Images = new List<string>();
    public List<string> Videos = new List<string>();
    public Dictionary<string, int> Skipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    public int DirErrors;
    public int FileErrors;
}

public class GroupResult
{
    public List<string[]> Groups = new List<string[]>();
    public int ImageGroups;
    public int Singletons;
}

public static class Grouper
{
    static readonly HashSet<string> ImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".webp", ".tif", ".tiff",
        ".heic", ".heif", ".hif", ".avif", ".ico", ".jxr", ".wdp"
    };

    static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".qt", ".avi", ".wmv", ".asf", ".mkv", ".webm", ".3gp", ".3g2",
        ".mts", ".m2ts", ".ts", ".mpg", ".mpeg", ".flv", ".f4v", ".ogv", ".vob"
    };

    public static ScanResult Scan(string root)
    {
        ScanResult r = new ScanResult();
        Stack<string> stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            string[] files = null;
            try { files = Directory.GetFiles(dir); }
            catch (Exception) { r.DirErrors++; }
            if (files != null)
            {
                foreach (string f in files)
                {
                    string kind = null;
                    string ext = "";
                    try
                    {
                        ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ImageExt.Contains(ext)) kind = "i";
                        else if (VideoExt.Contains(ext)) kind = "v";
                        else kind = Sniff(f);
                    }
                    catch (Exception) { r.FileErrors++; continue; }

                    if (kind == "i") r.Images.Add(f);
                    else if (kind == "v") r.Videos.Add(f);
                    else
                    {
                        int c;
                        r.Skipped.TryGetValue(ext, out c);
                        r.Skipped[ext] = c + 1;
                    }
                }
            }
            string[] subs = null;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception) { r.DirErrors++; }
            if (subs != null)
            {
                foreach (string s in subs) stack.Push(s);
            }
        }
        r.Images.Sort(StringComparer.OrdinalIgnoreCase);
        r.Videos.Sort(StringComparer.OrdinalIgnoreCase);
        return r;
    }

    static bool At(byte[] b, int off, string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (b[off + i] != (byte)s[i]) return false;
        }
        return true;
    }

    // Decide by file header: "i" image, "v" video, null = not media.
    static string Sniff(string path)
    {
        byte[] b = new byte[16];
        int n;
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            n = fs.Read(b, 0, 16);
        }
        if (n < 12) return null;
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "i";
        if (b[0] == 0x89 && At(b, 1, "PNG")) return "i";
        if (At(b, 0, "GIF8")) return "i";
        if (At(b, 0, "BM") && b[6] == 0 && b[7] == 0) return "i";
        if (At(b, 0, "II*") && b[3] == 0) return "i";
        if (At(b, 0, "MM") && b[2] == 0 && b[3] == 0x2A) return "i";
        if (At(b, 0, "RIFF"))
        {
            if (At(b, 8, "WEBP")) return "i";
            if (At(b, 8, "AVI ")) return "v";
            return null;
        }
        if (At(b, 4, "ftyp"))
        {
            string brand = Encoding.ASCII.GetString(b, 8, 4);
            switch (brand)
            {
                case "heic": case "heix": case "hevc": case "heim": case "heis":
                case "hevx": case "mif1": case "msf1": case "avif": case "avis":
                    return "i";
            }
            return "v";
        }
        if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return "v";
        if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) return "v";
        if (At(b, 0, "FLV")) return "v";
        if (b[0] == 0 && b[1] == 0 && b[2] == 1 && (b[3] == 0xBA || b[3] == 0xB3)) return "v";
        return null;
    }

    public static HashJob CreateJob(ScanResult scan, string cachePath)
    {
        return new HashJob(scan.Images, scan.Videos, cachePath);
    }

    public static int Distance(ulong a, ulong b)
    {
        ulong x = a ^ b;
        int c = 0;
        while (x != 0) { x &= x - 1; c++; }
        return c;
    }

    // 64-bit difference hash (9x8 grayscale).
    public static ulong DHash(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (Image img = Image.FromStream(fs, false, false))
        using (Bitmap bmp = new Bitmap(9, 8, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.White);
                g.DrawImage(img, new Rectangle(0, 0, 9, 8));
            }
            int[,] gray = new int[9, 8];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    gray[x, y] = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                }
            }
            ulong h = 0;
            int bit = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    if (gray[x, y] > gray[x + 1, y]) h |= (1UL << bit);
                    bit++;
                }
            }
            return h;
        }
    }
}

// Computes hashes with several threads, reusing cached results.
public class HashJob
{
    const int StPending = 0;
    const int StOk = 1;
    const int StFail = 2;

    string[] paths;
    long[] sizes;
    long[] ticks;
    ulong[] hashes;
    int[] status;
    int[] pending;
    List<string> videos;
    string cachePath;
    List<Thread> threads = new List<Thread>();
    List<string> errorSamples = new List<string>();
    int next = -1;
    int done;
    int failed;
    int fromCache;
    object saveLock = new object();

    public int Total { get { return pending.Length; } }
    public int Done { get { return done; } }
    public int Failed { get { return failed; } }
    public int FromCache { get { return fromCache; } }
    public int ImageCount { get { return paths.Length; } }
    public string[] ErrorSamples
    {
        get { lock (errorSamples) { return errorSamples.ToArray(); } }
    }

    public bool Running
    {
        get
        {
            for (int i = 0; i < threads.Count; i++)
            {
                if (threads[i].IsAlive) return true;
            }
            return false;
        }
    }

    public HashJob(List<string> images, List<string> videoList, string cache)
    {
        paths = images.ToArray();
        videos = videoList;
        cachePath = cache;
        int n = paths.Length;
        sizes = new long[n];
        ticks = new long[n];
        hashes = new ulong[n];
        status = new int[n];

        Dictionary<string, string[]> old = LoadCache();
        List<int> todo = new List<int>();
        for (int i = 0; i < n; i++)
        {
            sizes[i] = -1;
            try
            {
                FileInfo fi = new FileInfo(paths[i]);
                sizes[i] = fi.Length;
                ticks[i] = fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception)
            {
                status[i] = StFail;
                failed++;
                continue;
            }
            string[] e;
            if (old.TryGetValue(paths[i], out e)
                && e[1] == sizes[i].ToString(CultureInfo.InvariantCulture)
                && e[2] == ticks[i].ToString(CultureInfo.InvariantCulture))
            {
                if (e[3] == "FAIL")
                {
                    status[i] = StFail;
                    failed++;
                    fromCache++;
                    continue;
                }
                ulong hv;
                if (ulong.TryParse(e[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hv))
                {
                    hashes[i] = hv;
                    status[i] = StOk;
                    fromCache++;
                    continue;
                }
            }
            todo.Add(i);
        }
        pending = todo.ToArray();
    }

    Dictionary<string, string[]> LoadCache()
    {
        Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(cachePath)) return d;
            foreach (string line in File.ReadAllLines(cachePath, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length != 4) continue;
                d[p[0]] = p;
            }
        }
        catch (Exception) { }
        return d;
    }

    public void Start()
    {
        int count = Environment.ProcessorCount;
        if (count < 1) count = 1;
        if (count > 8) count = 8;
        for (int i = 0; i < count; i++)
        {
            Thread t = new Thread(Worker);
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            threads.Add(t);
            t.Start();
        }
    }

    void Worker()
    {
        while (true)
        {
            int k = Interlocked.Increment(ref next);
            if (k >= pending.Length) break;
            int i = pending[k];
            try
            {
                hashes[i] = Grouper.DHash(paths[i]);
                Interlocked.Exchange(ref status[i], StOk);
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref status[i], StFail);
                Interlocked.Increment(ref failed);
                lock (errorSamples)
                {
                    if (errorSamples.Count < 5)
                        errorSamples.Add(Path.GetFileName(paths[i]) + " : " + ex.GetType().Name);
                }
            }
            Interlocked.Increment(ref done);
        }
    }

    // Write all known results (also failures) to the cache file.
    public void Save()
    {
        lock (saveLock)
        {
            try
            {
                string dir = Path.GetDirectoryName(cachePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < paths.Length; i++)
                {
                    int st = status[i];
                    if (sizes[i] < 0 || st == StPending) continue;
                    sb.Append(paths[i]).Append('\t')
                      .Append(sizes[i].ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(ticks[i].ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(st == StOk ? hashes[i].ToString("x16", CultureInfo.InvariantCulture) : "FAIL")
                      .Append('\n');
                }
                string tmp = cachePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                File.Copy(tmp, cachePath, true);
                File.Delete(tmp);
            }
            catch (Exception) { }
        }
    }

    // Images in the same folder whose hashes are within the threshold (compared with the
    // first image of the group, so chains of slowly changing shots do not merge) form one group.
    // Videos and images whose hash failed are one group each.
    public GroupResult GetGroups(int threshold)
    {
        GroupResult r = new GroupResult();
        Dictionary<string, List<int>> byDir = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < paths.Length; i++)
        {
            if (status[i] != StOk)
            {
                r.Groups.Add(new string[] { paths[i] });
                r.Singletons++;
                continue;
            }
            string d = Path.GetDirectoryName(paths[i]);
            List<int> l;
            if (!byDir.TryGetValue(d, out l))
            {
                l = new List<int>();
                byDir[d] = l;
            }
            l.Add(i);
        }
        foreach (KeyValuePair<string, List<int>> kv in byDir)
        {
            List<int> reps = new List<int>();
            List<List<string>> members = new List<List<string>>();
            foreach (int i in kv.Value)
            {
                int found = -1;
                for (int g = 0; g < reps.Count; g++)
                {
                    if (Grouper.Distance(hashes[reps[g]], hashes[i]) <= threshold) { found = g; break; }
                }
                if (found < 0)
                {
                    reps.Add(i);
                    List<string> m = new List<string>();
                    m.Add(paths[i]);
                    members.Add(m);
                }
                else
                {
                    members[found].Add(paths[i]);
                }
            }
            foreach (List<string> m in members) r.Groups.Add(m.ToArray());
            r.ImageGroups += members.Count;
        }
        foreach (string v in videos) r.Groups.Add(new string[] { v });
        return r;
    }
}
