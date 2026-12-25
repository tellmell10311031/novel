// 写真・動画の探索、似たカットのグループ化(知覚ハッシュ dHash)、キャッシュ。
// C# 5 の構文だけで書いています(csc.exe 4.x でコンパイルできます)。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;

namespace PhotoViewer
{
    public enum MediaKind { Image, Video }

    public class MediaFile
    {
        public string Path;
        public long Length;
        public long Ticks;
        public MediaKind Kind;
        public bool Done;      // ハッシュ計算が済んだか(失敗も含む)
        public bool Failed;    // 計算に失敗した(壊れた画像など)
        public ulong Hash;
        public string Error;
    }

    public class ScanResult
    {
        public List<MediaFile> Files = new List<MediaFile>();
        public int UnreadableDirs;
        public int UnreadableFiles;
        public SortedDictionary<string, int> Skipped = new SortedDictionary<string, int>();
        public List<string> Problems = new List<string>();
    }

    public static class Logger
    {
        static readonly object sync = new object();
        static string path;

        public static void Init()
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                path = System.IO.Path.Combine(AppSettings.DataDir, "log.txt");
                File.WriteAllText(path, "", Encoding.UTF8);
            }
            catch (Exception) { path = null; }
        }

        public static void Write(string text)
        {
            lock (sync)
            {
                if (path == null) return;
                try { File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss") + " " + text + "\r\n", Encoding.UTF8); }
                catch (Exception) { }
            }
        }
    }

    public static class Scanner
    {
        static readonly HashSet<string> ImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".webp",
            ".tif", ".tiff", ".heic", ".heif", ".hif", ".avif", ".ico"
        };

        static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".m4v", ".mov", ".qt", ".avi", ".wmv", ".asf", ".mkv", ".webm", ".3gp", ".3g2",
            ".mpg", ".mpeg", ".mpe", ".m2ts", ".mts", ".ts", ".flv", ".vob", ".divx"
        };

        // 明らかに写真・動画ではないもの(中身は調べない)
        static readonly HashSet<string> OtherExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".json", ".txt", ".db", ".ini", ".xml", ".log", ".csv", ".html", ".htm", ".url", ".lnk",
            ".zip", ".md", ".tmp", ".aae", ".xmp", ".srt", ".pdf", ".doc", ".docx", ".xls", ".xlsx",
            ".exe", ".dll"
        };

        public static ScanResult Scan(string root, Action<int> progress)
        {
            ScanResult r = new ScanResult();
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            int lastReport = 0;
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); }
                catch (Exception ex)
                {
                    r.UnreadableDirs++;
                    if (r.Problems.Count < 20) r.Problems.Add("フォルダを読めません: " + dir + " (" + ex.Message + ")");
                }
                if (files != null)
                {
                    foreach (string f in files)
                    {
                        try { Classify(f, r); }
                        catch (Exception ex)
                        {
                            r.UnreadableFiles++;
                            if (r.Problems.Count < 20) r.Problems.Add("ファイルを読めません: " + f + " (" + ex.Message + ")");
                        }
                    }
                }
                if (progress != null && r.Files.Count - lastReport >= 500)
                {
                    lastReport = r.Files.Count;
                    progress(r.Files.Count);
                }
                string[] subs = null;
                try { subs = Directory.GetDirectories(dir); }
                catch (Exception ex)
                {
                    r.UnreadableDirs++;
                    if (r.Problems.Count < 20) r.Problems.Add("フォルダを読めません: " + dir + " (" + ex.Message + ")");
                }
                if (subs != null)
                {
                    foreach (string s in subs) stack.Push(s);
                }
            }
            r.Files.Sort(delegate(MediaFile a, MediaFile b) { return string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase); });
            return r;
        }

        static void AddSkipped(ScanResult r, string label)
        {
            int n;
            r.Skipped.TryGetValue(label, out n);
            r.Skipped[label] = n + 1;
        }

        static void Classify(string path, ScanResult r)
        {
            FileInfo fi = new FileInfo(path);
            string ext = fi.Extension;
            string label = ext.Length == 0 ? "(拡張子なし)" : ext.ToLowerInvariant();
            if (fi.Length == 0) { AddSkipped(r, "(空ファイル)"); return; }

            MediaKind kind;
            if (ImageExt.Contains(ext)) kind = MediaKind.Image;
            else if (VideoExt.Contains(ext)) kind = MediaKind.Video;
            else if (OtherExt.Contains(ext)) { AddSkipped(r, label); return; }
            else
            {
                // 拡張子なし・未知の拡張子は中身で判定する
                int k = Sniff(path);
                if (k < 0) { AddSkipped(r, label); return; }
                kind = k == 0 ? MediaKind.Image : MediaKind.Video;
            }

            MediaFile m = new MediaFile();
            m.Path = path;
            m.Length = fi.Length;
            m.Ticks = fi.LastWriteTimeUtc.Ticks;
            m.Kind = kind;
            r.Files.Add(m);
        }

        static bool Is(byte[] b, int off, string s)
        {
            if (b.Length < off + s.Length) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (b[off + i] != (byte)s[i]) return false;
            }
            return true;
        }

        // 0=写真 1=動画 -1=どちらでもない
        static int Sniff(string path)
        {
            byte[] b = new byte[16];
            int n;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                n = fs.Read(b, 0, 16);
            }
            if (n < 4) return -1;
            if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return 0;
            if (b[0] == 0x89 && Is(b, 1, "PNG")) return 0;
            if (Is(b, 0, "GIF8")) return 0;
            if (b[0] == (byte)'B' && b[1] == (byte)'M') return 0;
            if (Is(b, 0, "RIFF") && n >= 12)
            {
                if (Is(b, 8, "WEBP")) return 0;
                if (Is(b, 8, "AVI ")) return 1;
                return -1;
            }
            if ((b[0] == 0x49 && b[1] == 0x49 && b[2] == 0x2A && b[3] == 0x00) ||
                (b[0] == 0x4D && b[1] == 0x4D && b[2] == 0x00 && b[3] == 0x2A)) return 0;
            if (n >= 12 && Is(b, 4, "ftyp"))
            {
                string brand = Encoding.ASCII.GetString(b, 8, 4);
                switch (brand)
                {
                    case "heic": case "heix": case "hevc": case "hevx": case "heim": case "heis":
                    case "mif1": case "msf1": case "avif": case "avis":
                        return 0;
                }
                return 1;
            }
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return 1;
            if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) return 1;
            if (b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0xBA) return 1;
            if (Is(b, 0, "FLV")) return 1;
            return -1;
        }
    }

    public class Grouper
    {
        readonly string cachePath;
        int next;          // 次に計算するファイルの番号(Interlocked で増やす。volatile は使わない)
        int doneCount;
        int cancel;
        public int FailCount;
        public List<string> FailSamples = new List<string>();

        public Grouper(string cachePath)
        {
            this.cachePath = cachePath;
        }

        // キャッシュ形式: パス \t サイズ \t 更新時刻 \t ハッシュ(16進) または F
        Dictionary<string, string[]> LoadCache()
        {
            Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(cachePath)) return d;
                foreach (string line in File.ReadAllLines(cachePath, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    if (p.Length >= 4) d[p[0]] = p;
                }
            }
            catch (Exception ex) { Logger.Write("キャッシュを読めませんでした(作り直します): " + ex.Message); }
            return d;
        }

        void SaveCache(List<MediaFile> files)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cachePath));
                StringBuilder sb = new StringBuilder();
                foreach (MediaFile m in files)
                {
                    if (m.Kind != MediaKind.Image || !m.Done) continue;
                    sb.Append(m.Path).Append('\t').Append(m.Length).Append('\t').Append(m.Ticks).Append('\t');
                    sb.Append(m.Failed ? "F" : m.Hash.ToString("x16")).Append("\r\n");
                }
                string tmp = cachePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(cachePath)) File.Delete(cachePath);
                File.Move(tmp, cachePath);
            }
            catch (Exception ex) { Logger.Write("キャッシュを保存できませんでした: " + ex.Message); }
        }

        public void Cancel() { Interlocked.Exchange(ref cancel, 1); }

        // 写真のハッシュを計算する(キャッシュにあるものは再利用)
        public void HashAll(List<MediaFile> files, Action<int, int> progress)
        {
            Dictionary<string, string[]> cache = LoadCache();
            List<MediaFile> todo = new List<MediaFile>();
            int reused = 0;
            foreach (MediaFile m in files)
            {
                if (m.Kind != MediaKind.Image) { m.Done = true; continue; }
                string[] c;
                if (cache.TryGetValue(m.Path, out c))
                {
                    long len, ticks;
                    if (long.TryParse(c[1], out len) && long.TryParse(c[2], out ticks) && len == m.Length && ticks == m.Ticks)
                    {
                        if (c[3] == "F") { m.Failed = true; m.Error = "前回の計算で失敗"; m.Done = true; reused++; continue; }
                        ulong h;
                        if (ulong.TryParse(c[3], System.Globalization.NumberStyles.HexNumber, null, out h))
                        {
                            m.Hash = h; m.Done = true; reused++; continue;
                        }
                    }
                }
                todo.Add(m);
            }
            Logger.Write("ハッシュ: キャッシュ再利用 " + reused + " 枚 / 新たに計算 " + todo.Count + " 枚");

            int total = todo.Count;
            if (total > 0)
            {
                int threads = Math.Max(1, Math.Min(Environment.ProcessorCount, 8));
                List<Thread> workers = new List<Thread>();
                for (int i = 0; i < threads; i++)
                {
                    Thread t = new Thread(delegate() { Work(todo); });
                    t.IsBackground = true;
                    t.Priority = ThreadPriority.BelowNormal;
                    t.Start();
                    workers.Add(t);
                }
                DateTime lastSave = DateTime.UtcNow;
                bool alive = true;
                while (alive)
                {
                    alive = false;
                    foreach (Thread t in workers)
                    {
                        if (t.Join(200)) continue;
                        alive = true;
                    }
                    if (progress != null) progress(Thread.VolatileRead(ref doneCount), total);
                    if ((DateTime.UtcNow - lastSave).TotalSeconds >= 60)
                    {
                        SaveCache(files);
                        lastSave = DateTime.UtcNow;
                    }
                }
                SaveCache(files);
            }

            foreach (MediaFile m in files)
            {
                if (m.Failed) FailCount++;
            }
        }

        void Work(List<MediaFile> todo)
        {
            while (Thread.VolatileRead(ref cancel) == 0)
            {
                int i = Interlocked.Increment(ref next) - 1;
                if (i >= todo.Count) return;
                MediaFile m = todo[i];
                try
                {
                    m.Hash = ComputeDHash(m.Path);
                }
                catch (Exception ex)
                {
                    m.Failed = true;
                    m.Error = ex.Message;
                    lock (FailSamples)
                    {
                        if (FailSamples.Count < 30) FailSamples.Add(m.Path + " : " + ex.Message);
                    }
                }
                m.Done = true;
                Interlocked.Increment(ref doneCount);
            }
        }

        // 9x8 の白黒に縮小して、隣り合う明るさの大小を 64bit にする(dHash)
        static ulong ComputeDHash(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            using (MemoryStream ms = new MemoryStream(data))
            using (Image img = Image.FromStream(ms, false, false))
            using (Bitmap small = new Bitmap(9, 8, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.White);
                    g.DrawImage(img, new Rectangle(0, 0, 9, 8));
                }
                int[] gray = new int[72];
                for (int y = 0; y < 8; y++)
                {
                    for (int x = 0; x < 9; x++)
                    {
                        Color c = small.GetPixel(x, y);
                        gray[y * 9 + x] = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                    }
                }
                ulong h = 0;
                for (int y = 0; y < 8; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        h <<= 1;
                        if (gray[y * 9 + x] > gray[y * 9 + x + 1]) h |= 1UL;
                    }
                }
                return h;
            }
        }

        static int Pop(ulong x)
        {
            int c = 0;
            while (x != 0) { x &= x - 1; c++; }
            return c;
        }

        static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        // 同じフォルダ内で、ハッシュの差が threshold 以下の写真を同じグループにする。
        // 動画は1本ずつ別グループ。計算に失敗した写真は候補に入れない。
        public static List<List<MediaFile>> BuildGroups(List<MediaFile> files, int threshold)
        {
            List<List<MediaFile>> groups = new List<List<MediaFile>>();
            Dictionary<string, List<MediaFile>> byDir = new Dictionary<string, List<MediaFile>>(StringComparer.OrdinalIgnoreCase);
            foreach (MediaFile m in files)
            {
                if (m.Failed) continue;
                if (m.Kind == MediaKind.Video)
                {
                    List<MediaFile> one = new List<MediaFile>();
                    one.Add(m);
                    groups.Add(one);
                    continue;
                }
                string dir = System.IO.Path.GetDirectoryName(m.Path);
                if (dir == null) dir = "";
                List<MediaFile> list;
                if (!byDir.TryGetValue(dir, out list))
                {
                    list = new List<MediaFile>();
                    byDir[dir] = list;
                }
                list.Add(m);
            }

            foreach (KeyValuePair<string, List<MediaFile>> kv in byDir)
            {
                List<MediaFile> list = kv.Value;
                int n = list.Count;
                int[] parent = new int[n];
                ulong[] hs = new ulong[n];
                for (int i = 0; i < n; i++) { parent[i] = i; hs[i] = list[i].Hash; }
                if (threshold >= 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        for (int j = i + 1; j < n; j++)
                        {
                            if (Pop(hs[i] ^ hs[j]) <= threshold)
                            {
                                int a = Find(parent, i);
                                int b = Find(parent, j);
                                if (a != b) parent[b] = a;
                            }
                        }
                    }
                }
                Dictionary<int, List<MediaFile>> roots = new Dictionary<int, List<MediaFile>>();
                for (int i = 0; i < n; i++)
                {
                    int r = Find(parent, i);
                    List<MediaFile> g;
                    if (!roots.TryGetValue(r, out g))
                    {
                        g = new List<MediaFile>();
                        roots[r] = g;
                        groups.Add(g);
                    }
                    g.Add(list[i]);
                }
            }
            return groups;
        }
    }
}
