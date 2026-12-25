// 写真・動画の探索、似たカット(知覚ハッシュ dHash)のグループ化、ランダム選びを行う。
// C# 5 の構文だけで書いています (csc.exe 4.x でコンパイル可能)。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoPet
{
    public class MediaItem
    {
        public string Path;
        public bool IsVideo;
        public long Size;
        public long Ticks;
        public ulong Hash;
        public bool HasHash;
        public bool Failed;
        public string Error;
        public List<MediaItem> Group;
    }

    public class ScanResult
    {
        public List<MediaItem> Items = new List<MediaItem>();
        public int UnreadableDirs;
        public int SkippedTotal;
        public Dictionary<string, int> Skipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    public class HashJob
    {
        public List<MediaItem> Todo;
        public int Next = -1;
        public int Done;
        public int Failed;

        public void Run()
        {
            while (true)
            {
                int i = Interlocked.Increment(ref Next);
                if (i >= Todo.Count) break;
                MediaItem it = Todo[i];
                try
                {
                    it.Hash = Grouper.ComputeHash(it.Path);
                    it.HasHash = true;
                }
                catch (Exception ex)
                {
                    it.Error = ex.Message;
                    it.Failed = true;
                    Interlocked.Increment(ref Failed);
                }
                Interlocked.Increment(ref Done);
            }
        }
    }

    public class CacheEntry
    {
        public long Size;
        public long Ticks;
        public ulong Hash;
        public bool Fail;
    }

    public static class Grouper
    {
        // 似ているとみなす dHash のビット差(64bit 中)
        public const int Threshold = 6;

        static readonly HashSet<string> ImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".webp",
            ".tif", ".tiff", ".heic", ".heif", ".hif", ".avif"
        };

        static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".m4v", ".mov", ".qt", ".avi", ".wmv", ".asf", ".mkv", ".webm", ".3gp", ".3g2",
            ".mts", ".m2ts", ".mpg", ".mpeg", ".mpe", ".flv", ".ogv", ".vob"
        };

        static string CachePath
        {
            get { return System.IO.Path.Combine(AppSettings.DataDir, "hash-cache.tsv"); }
        }

        // ---------- 探索 ----------

        public static ScanResult Scan(string root, Action<string> status)
        {
            ScanResult r = new ScanResult();
            Stopwatch sw = Stopwatch.StartNew();
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                string[] subs = null;
                try
                {
                    files = Directory.GetFiles(dir);
                    subs = Directory.GetDirectories(dir);
                }
                catch (Exception ex)
                {
                    r.UnreadableDirs++;
                    Log.Write("読めないフォルダ: " + dir + " (" + ex.Message + ")");
                    if (files == null) continue;
                }
                if (subs != null)
                {
                    for (int i = 0; i < subs.Length; i++) stack.Push(subs[i]);
                }
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    try
                    {
                        string ext = System.IO.Path.GetExtension(f);
                        FileInfo fi = new FileInfo(f);
                        long len = fi.Length;
                        int kind = 0;
                        if (len > 0)
                        {
                            if (ImageExt.Contains(ext)) kind = 1;
                            else if (VideoExt.Contains(ext)) kind = 2;
                            else kind = Sniff(f);
                        }
                        if (kind == 0)
                        {
                            AddSkipped(r, len == 0 ? "(空ファイル)" : (ext.Length == 0 ? "(拡張子なし)" : ext.ToLowerInvariant()));
                            continue;
                        }
                        MediaItem m = new MediaItem();
                        m.Path = f;
                        m.IsVideo = kind == 2;
                        m.Size = len;
                        m.Ticks = fi.LastWriteTimeUtc.Ticks;
                        r.Items.Add(m);
                    }
                    catch (Exception ex)
                    {
                        AddSkipped(r, "(読み取り失敗)");
                        Log.Write("ファイルを調べられません: " + f + " (" + ex.Message + ")");
                    }
                    if (sw.ElapsedMilliseconds > 700)
                    {
                        sw.Reset();
                        sw.Start();
                        if (status != null) status("写真・動画を探しています… " + r.Items.Count + "件");
                    }
                }
            }
            return r;
        }

        static void AddSkipped(ScanResult r, string key)
        {
            int n;
            r.Skipped.TryGetValue(key, out n);
            r.Skipped[key] = n + 1;
            r.SkippedTotal++;
        }

        static string Ascii(byte[] b, int off, int len)
        {
            return Encoding.ASCII.GetString(b, off, len);
        }

        // 先頭バイトで判定: 0=対象外 1=写真 2=動画
        static int Sniff(string path)
        {
            byte[] b = new byte[32];
            int n;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                n = fs.Read(b, 0, 32);
            }
            if (n < 12) return 0;
            if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return 1;
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return 1;
            string h4 = Ascii(b, 0, 4);
            if (h4 == "GIF8") return 1;
            if (b[0] == 0x42 && b[1] == 0x4D && b[6] == 0 && b[7] == 0 && b[8] == 0 && b[9] == 0) return 1;
            if (h4 == "RIFF")
            {
                string t = Ascii(b, 8, 4);
                if (t == "WEBP") return 1;
                if (t == "AVI ") return 2;
                return 0;
            }
            if ((b[0] == 0x49 && b[1] == 0x49 && b[2] == 0x2A && b[3] == 0) ||
                (b[0] == 0x4D && b[1] == 0x4D && b[2] == 0 && b[3] == 0x2A)) return 1;
            string at4 = Ascii(b, 4, 4);
            if (at4 == "ftyp")
            {
                string brand = Ascii(b, 8, 4);
                if (brand == "heic" || brand == "heix" || brand == "heim" || brand == "heis" ||
                    brand == "mif1" || brand == "msf1" || brand == "heif" || brand == "avif") return 1;
                return 2;
            }
            if (at4 == "moov" || at4 == "mdat" || at4 == "wide" || at4 == "free") return 2;
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return 2;
            if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) return 2;
            if (Ascii(b, 0, 3) == "FLV") return 2;
            if (b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0xBA) return 2;
            return 0;
        }

        // ---------- ハッシュ計算 ----------

        public static ulong ComputeHash(string path)
        {
            BitmapImage bi = new BitmapImage();
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bi.BeginInit();
                bi.StreamSource = fs;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = 64;
                bi.EndInit();
            }
            bi.Freeze();
            if (bi.PixelWidth < 1 || bi.PixelHeight < 1) throw new InvalidDataException("画像のサイズが不正です");

            TransformedBitmap tb = new TransformedBitmap(bi, new ScaleTransform(9.0 / bi.PixelWidth, 8.0 / bi.PixelHeight));
            FormatConvertedBitmap fc = new FormatConvertedBitmap(tb, PixelFormats.Gray8, null, 0);
            int w = fc.PixelWidth;
            int h = fc.PixelHeight;
            if (w < 1 || h < 1) throw new InvalidDataException("縮小に失敗しました");
            byte[] buf = new byte[w * h];
            fc.CopyPixels(buf, w, 0);

            int[,] g = new int[8, 9];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    g[y, x] = buf[(y * h / 8) * w + (x * w / 9)];
                }
            }
            ulong hash = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    hash <<= 1;
                    if (g[y, x] > g[y, x + 1]) hash |= 1UL;
                }
            }
            return hash;
        }

        static int Hamming(ulong a, ulong b)
        {
            ulong v = a ^ b;
            int c = 0;
            while (v != 0)
            {
                v &= v - 1;
                c++;
            }
            return c;
        }

        // 写真のハッシュを求める(キャッシュにあるものは再利用)。1枚の失敗は記録して続行する。
        public static void Compute(List<MediaItem> items, Action<string> status)
        {
            Dictionary<string, CacheEntry> cache = LoadCache();
            List<MediaItem> todo = new List<MediaItem>();
            int reused = 0;
            foreach (MediaItem it in items)
            {
                if (it.IsVideo) continue;
                CacheEntry ce;
                if (cache.TryGetValue(it.Path, out ce) && ce.Size == it.Size && ce.Ticks == it.Ticks)
                {
                    if (ce.Fail) it.Failed = true;
                    else { it.Hash = ce.Hash; it.HasHash = true; }
                    reused++;
                }
                else
                {
                    todo.Add(it);
                }
            }
            Log.Write("ハッシュ: キャッシュ再利用 " + reused + "枚 / 新規計算 " + todo.Count + "枚");
            if (todo.Count == 0) return;

            HashJob job = new HashJob();
            job.Todo = todo;
            int nThreads = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1));
            List<Thread> threads = new List<Thread>();
            for (int i = 0; i < nThreads; i++)
            {
                Thread t = new Thread(job.Run);
                t.IsBackground = true;
                t.Priority = ThreadPriority.BelowNormal;
                t.Start();
                threads.Add(t);
            }
            Stopwatch saveClock = Stopwatch.StartNew();
            bool alive = true;
            while (alive)
            {
                alive = false;
                for (int i = 0; i < threads.Count; i++)
                {
                    if (threads[i].Join(300 / threads.Count + 1)) continue;
                    alive = true;
                }
                if (status != null)
                {
                    status("似ているか調べるための計算中… " + job.Done + " / " + todo.Count + "枚" +
                        (job.Failed > 0 ? " (失敗 " + job.Failed + "枚)" : ""));
                }
                if (saveClock.Elapsed.TotalSeconds >= 60)
                {
                    saveClock.Reset();
                    saveClock.Start();
                    SaveCache(items);
                }
            }
            SaveCache(items);
            int shown = 0;
            foreach (MediaItem it in todo)
            {
                if (it.Failed && shown < 20)
                {
                    Log.Write("計算に失敗: " + it.Path + " (" + it.Error + ")");
                    shown++;
                }
            }
        }

        static Dictionary<string, CacheEntry> LoadCache()
        {
            Dictionary<string, CacheEntry> d = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(CachePath)) return d;
                foreach (string line in File.ReadAllLines(CachePath, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('\t');
                    if (p.Length != 4) continue;
                    CacheEntry e = new CacheEntry();
                    long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Size);
                    long.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Ticks);
                    if (p[3] == "F") e.Fail = true;
                    else if (!ulong.TryParse(p[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out e.Hash)) continue;
                    d[p[0]] = e;
                }
            }
            catch (Exception ex)
            {
                Log.Write("キャッシュを読めませんでした(作り直します): " + ex.Message);
                d.Clear();
            }
            return d;
        }

        static void SaveCache(List<MediaItem> items)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                string tmp = CachePath + ".tmp";
                using (StreamWriter w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    w.WriteLine("#photo-pet hash cache v1");
                    foreach (MediaItem it in items)
                    {
                        if (it.IsVideo) continue;
                        if (!it.HasHash && !it.Failed) continue;
                        if (it.Path.IndexOf('\t') >= 0 || it.Path.IndexOf('\n') >= 0) continue;
                        w.WriteLine(it.Path + "\t" + it.Size.ToString(CultureInfo.InvariantCulture) + "\t" +
                            it.Ticks.ToString(CultureInfo.InvariantCulture) + "\t" +
                            (it.Failed ? "F" : it.Hash.ToString("x16", CultureInfo.InvariantCulture)));
                    }
                }
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch (Exception ex)
            {
                Log.Write("キャッシュを保存できませんでした: " + ex.Message);
            }
        }

        // ---------- グループ化 ----------

        // 同じフォルダ内で dHash が近い写真を1グループにする。動画は1本ずつ別グループ。
        // 計算に失敗した写真は候補に入れない。
        public static List<List<MediaItem>> BuildGroups(List<MediaItem> items, int threshold)
        {
            List<List<MediaItem>> groups = new List<List<MediaItem>>();
            Dictionary<string, List<MediaItem>> byDir = new Dictionary<string, List<MediaItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (MediaItem it in items)
            {
                if (it.IsVideo)
                {
                    List<MediaItem> one = new List<MediaItem>();
                    one.Add(it);
                    it.Group = one;
                    groups.Add(one);
                    continue;
                }
                if (!it.HasHash || it.Failed) continue;
                string dir = System.IO.Path.GetDirectoryName(it.Path) ?? "";
                List<MediaItem> l;
                if (!byDir.TryGetValue(dir, out l))
                {
                    l = new List<MediaItem>();
                    byDir[dir] = l;
                }
                l.Add(it);
            }
            foreach (KeyValuePair<string, List<MediaItem>> kv in byDir)
            {
                List<MediaItem> l = kv.Value;
                int n = l.Count;
                int[] parent = new int[n];
                for (int i = 0; i < n; i++) parent[i] = i;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        if (Hamming(l[i].Hash, l[j].Hash) <= threshold)
                        {
                            int a = Find(parent, i);
                            int b = Find(parent, j);
                            if (a != b) parent[b] = a;
                        }
                    }
                }
                Dictionary<int, List<MediaItem>> map = new Dictionary<int, List<MediaItem>>();
                for (int i = 0; i < n; i++)
                {
                    int root = Find(parent, i);
                    List<MediaItem> g;
                    if (!map.TryGetValue(root, out g))
                    {
                        g = new List<MediaItem>();
                        map[root] = g;
                        groups.Add(g);
                    }
                    g.Add(l[i]);
                    l[i].Group = g;
                }
            }
            return groups;
        }

        static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }
    }

    // グループを均等な確率で選び、その中から1件を毎回ランダムに選ぶ。
    // 直近に選んだグループは続けて選ばない。
    public class Picker
    {
        const int RecentMax = 5;
        readonly List<List<MediaItem>> groups;
        readonly List<List<MediaItem>> recent = new List<List<MediaItem>>();
        readonly Random rnd = new Random();

        public Picker(List<List<MediaItem>> groups)
        {
            this.groups = groups;
        }

        public int GroupCount { get { return groups.Count; } }

        public MediaItem Next()
        {
            if (groups.Count == 0) return null;
            List<MediaItem> g = null;
            bool useRecent = groups.Count > RecentMax + 1;
            for (int t = 0; t < 30; t++)
            {
                g = groups[rnd.Next(groups.Count)];
                if (!useRecent || !recent.Contains(g)) break;
            }
            recent.Add(g);
            if (recent.Count > RecentMax) recent.RemoveAt(0);
            return g[rnd.Next(g.Count)];
        }

        // 表示できなかった1件を候補から外す
        public void Drop(MediaItem it)
        {
            it.Failed = true;
            List<MediaItem> g = it.Group;
            if (g == null) return;
            g.Remove(it);
            if (g.Count == 0)
            {
                groups.Remove(g);
                recent.Remove(g);
            }
        }
    }
}
