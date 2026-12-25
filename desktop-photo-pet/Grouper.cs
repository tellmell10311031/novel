// 写真・動画の走査、知覚ハッシュ(dHash)、キャッシュ、グループ化。C# 5 の構文のみ。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopPhotoPet
{
    public class MediaItem
    {
        public string Path;
        public bool IsVideo;
        public long Size;
        public long Ticks;
        public ulong Hash;
        public bool HasHash;
        public bool Failed; // ハッシュ計算に失敗(壊れた画像など)。候補から外す
        public bool Bad;    // 表示に失敗。以後飛ばす
    }

    public class ScanResult
    {
        public List<MediaItem> Items = new List<MediaItem>();
        public Dictionary<string, int> Skipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int UnreadableDirs;
        public int Sniffed; // 拡張子ではなく中身で判定した数
    }

    public class Progress
    {
        public int Found;
        public int Total;
        public int Done;
        public int Failed;
        public int Cached;
        public string Phase = "";
        private readonly List<string> errors = new List<string>();

        public void AddError(string s)
        {
            lock (errors)
            {
                if (errors.Count < 50) errors.Add(s);
            }
        }

        public string[] GetErrors()
        {
            lock (errors) { return errors.ToArray(); }
        }
    }

    internal class CacheEntry
    {
        public long Size;
        public long Ticks;
        public ulong Hash;
    }

    public static class Grouper
    {
        public const int DefaultThreshold = 6; // ハッシュの違いがこのビット数以下なら「似ている」
        private const string CacheHeader = "DPP-HASH-V1";

        private static readonly HashSet<string> ImageExt = new HashSet<string>(new string[] {
            "jpg", "jpeg", "jpe", "jfif", "png", "gif", "bmp", "dib", "webp", "tif", "tiff",
            "heic", "heif", "hif", "avif", "jxl", "ico"
        }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> VideoExt = new HashSet<string>(new string[] {
            "mp4", "m4v", "mov", "avi", "wmv", "asf", "mkv", "webm", "3gp", "3g2", "mpg", "mpeg",
            "mts", "m2ts", "flv", "mod", "vob"
        }, StringComparer.OrdinalIgnoreCase);

        // ---------- 走査 ----------
        public static ScanResult Scan(string root, Progress p, CancellationToken ct)
        {
            p.Phase = "scan";
            ScanResult r = new ScanResult();
            Stack<KeyValuePair<string, int>> stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root, 0));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                KeyValuePair<string, int> cur = stack.Pop();
                string dir = cur.Key;
                string[] files = null;
                string[] subs = null;
                bool bad = false;
                try { files = Directory.GetFiles(dir); } catch (Exception) { bad = true; }
                try { subs = Directory.GetDirectories(dir); } catch (Exception) { bad = true; }
                if (bad) r.UnreadableDirs++;
                if (subs != null && cur.Value < 40)
                {
                    foreach (string sd in subs) stack.Push(new KeyValuePair<string, int>(sd, cur.Value + 1));
                }
                if (files == null) continue;
                foreach (string f in files)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        string ext = fi.Extension.TrimStart('.').ToLowerInvariant();
                        int kind = 0;
                        if (fi.Length <= 0)
                        {
                            AddSkipped(r, "(空ファイル)");
                            continue;
                        }
                        if (ImageExt.Contains(ext)) kind = 1;
                        else if (VideoExt.Contains(ext)) kind = 2;
                        else
                        {
                            try { kind = Sniff(f); } catch (Exception) { kind = 0; }
                            if (kind != 0) r.Sniffed++;
                        }
                        if (kind == 0)
                        {
                            AddSkipped(r, ext.Length == 0 ? "(拡張子なし)" : "." + ext);
                            continue;
                        }
                        MediaItem it = new MediaItem();
                        it.Path = f;
                        it.IsVideo = (kind == 2);
                        it.Size = fi.Length;
                        it.Ticks = fi.LastWriteTimeUtc.Ticks;
                        r.Items.Add(it);
                        p.Found++;
                    }
                    catch (Exception)
                    {
                        AddSkipped(r, "(読めないファイル)");
                    }
                }
            }
            return r;
        }

        private static void AddSkipped(ScanResult r, string key)
        {
            int n;
            r.Skipped.TryGetValue(key, out n);
            r.Skipped[key] = n + 1;
        }

        // ファイルの先頭バイトで種類を判定。0=対象外 1=写真 2=動画
        private static int Sniff(string path)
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
            if (Tag(b, 0, "GIF8")) return 1;
            if (b[0] == 0x42 && b[1] == 0x4D && b[6] == 0 && b[7] == 0 && b[8] == 0 && b[9] == 0) return 1;
            if (Tag(b, 0, "RIFF"))
            {
                if (Tag(b, 8, "WEBP")) return 1;
                if (Tag(b, 8, "AVI ")) return 2;
                return 0;
            }
            if ((b[0] == 0x49 && b[1] == 0x49 && b[2] == 0x2A && b[3] == 0) ||
                (b[0] == 0x4D && b[1] == 0x4D && b[2] == 0 && b[3] == 0x2A)) return 1;
            if (Tag(b, 4, "ftyp"))
            {
                string brand = Encoding.ASCII.GetString(b, 8, 4);
                if (brand == "heic" || brand == "heix" || brand == "heim" || brand == "heis" ||
                    brand == "mif1" || brand == "msf1" || brand == "avif" || brand == "avis") return 1;
                return 2;
            }
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return 2; // mkv / webm
            if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) return 2; // wmv / asf
            if (b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0xBA) return 2;          // mpg
            return 0;
        }

        private static bool Tag(byte[] b, int off, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (b[off + i] != (byte)s[i]) return false;
            }
            return true;
        }

        // ---------- ハッシュ(キャッシュ再利用) ----------
        public static void EnsureHashes(List<MediaItem> items, string cachePath, Progress p, CancellationToken ct)
        {
            p.Phase = "hash";
            Dictionary<string, CacheEntry> cache = LoadCache(cachePath);
            List<MediaItem> todo = new List<MediaItem>();
            foreach (MediaItem it in items)
            {
                if (it.IsVideo) continue;
                CacheEntry ce;
                if (cache.TryGetValue(it.Path, out ce) && ce.Size == it.Size && ce.Ticks == it.Ticks)
                {
                    it.Hash = ce.Hash;
                    it.HasHash = true;
                    p.Cached++;
                }
                else
                {
                    todo.Add(it);
                }
            }
            p.Total = todo.Count;
            p.Done = 0;
            if (todo.Count == 0) return;

            ParallelOptions po = new ParallelOptions();
            po.CancellationToken = ct;
            po.MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount);

            Task task = Task.Factory.StartNew(delegate
            {
                try
                {
                    Parallel.ForEach(todo, po, delegate(MediaItem it)
                    {
                        try
                        {
                            ulong h = ComputeHash(it.Path);
                            it.Hash = h;
                            Thread.MemoryBarrier();
                            it.HasHash = true;
                        }
                        catch (Exception ex)
                        {
                            it.Failed = true;
                            Interlocked.Increment(ref p.Failed);
                            p.AddError(it.Path + " : " + ex.Message);
                        }
                        Interlocked.Increment(ref p.Done);
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    p.AddError("(全体) " + ex.Message);
                }
            });

            DateTime last = DateTime.UtcNow;
            while (!task.Wait(500))
            {
                if ((DateTime.UtcNow - last).TotalSeconds >= 60)
                {
                    SaveCache(cachePath, cache, items);
                    last = DateTime.UtcNow;
                }
            }
            SaveCache(cachePath, cache, items);
        }

        private static Dictionary<string, CacheEntry> LoadCache(string path)
        {
            Dictionary<string, CacheEntry> d = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(path)) return d;
                using (StreamReader sr = new StreamReader(path, new UTF8Encoding(false)))
                {
                    string head = sr.ReadLine();
                    if (head != CacheHeader) return d;
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        string[] f = line.Split('\t');
                        if (f.Length != 4) continue;
                        CacheEntry ce = new CacheEntry();
                        long size, ticks;
                        ulong hash;
                        if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size)) continue;
                        if (!long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                        if (!ulong.TryParse(f[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hash)) continue;
                        ce.Size = size;
                        ce.Ticks = ticks;
                        ce.Hash = hash;
                        d[f[0]] = ce;
                    }
                }
            }
            catch (Exception)
            {
                d.Clear();
            }
            return d;
        }

        private static void SaveCache(string path, Dictionary<string, CacheEntry> old, List<MediaItem> items)
        {
            try
            {
                Dictionary<string, CacheEntry> all = new Dictionary<string, CacheEntry>(old, StringComparer.OrdinalIgnoreCase);
                foreach (MediaItem it in items)
                {
                    if (it.IsVideo || !it.HasHash) continue;
                    CacheEntry ce = new CacheEntry();
                    ce.Size = it.Size;
                    ce.Ticks = it.Ticks;
                    ce.Hash = it.Hash;
                    all[it.Path] = ce;
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                using (StreamWriter sw = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    sw.WriteLine(CacheHeader);
                    foreach (KeyValuePair<string, CacheEntry> kv in all)
                    {
                        if (kv.Key.IndexOf('\t') >= 0 || kv.Key.IndexOf('\n') >= 0) continue;
                        sw.WriteLine(kv.Key + "\t" + kv.Value.Size.ToString(CultureInfo.InvariantCulture) + "\t" +
                            kv.Value.Ticks.ToString(CultureInfo.InvariantCulture) + "\t" +
                            kv.Value.Hash.ToString("X16", CultureInfo.InvariantCulture));
                    }
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception)
            {
                // キャッシュを保存できなくても動作は続ける
            }
        }

        // ---------- dHash (9x8 のグレー画像の左右の明暗差で 64bit) ----------
        public static ulong ComputeHash(string path)
        {
            BitmapImage bi = new BitmapImage();
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 72;
                bi.StreamSource = fs;
                bi.EndInit();
            }
            FormatConvertedBitmap fc = new FormatConvertedBitmap(bi, PixelFormats.Gray8, null, 0);
            int w = fc.PixelWidth;
            int h = fc.PixelHeight;
            if (w < 1 || h < 1) throw new InvalidDataException("画像のサイズが不正です");
            byte[] px = new byte[w * h];
            fc.CopyPixels(px, w, 0);

            double[,] g = new double[8, 9];
            for (int cy = 0; cy < 8; cy++)
            {
                int y0 = cy * h / 8;
                int y1 = Math.Max(y0 + 1, (cy + 1) * h / 8);
                for (int cx = 0; cx < 9; cx++)
                {
                    int x0 = cx * w / 9;
                    int x1 = Math.Max(x0 + 1, (cx + 1) * w / 9);
                    double sum = 0;
                    int cnt = 0;
                    for (int y = y0; y < y1 && y < h; y++)
                    {
                        for (int x = x0; x < x1 && x < w; x++)
                        {
                            sum += px[y * w + x];
                            cnt++;
                        }
                    }
                    g[cy, cx] = cnt > 0 ? sum / cnt : 0;
                }
            }
            ulong hash = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    hash <<= 1;
                    if (g[y, x] > g[y, x + 1]) hash |= 1;
                }
            }
            return hash;
        }

        private static int Hamming(ulong a, ulong b)
        {
            ulong x = a ^ b;
            int c = 0;
            while (x != 0)
            {
                x &= x - 1;
                c++;
            }
            return c;
        }

        // ---------- グループ化 ----------
        // 同じフォルダ内で、ハッシュが近い写真を1グループにまとめる。
        // 動画は1本ずつ別グループ。ハッシュ計算に失敗した写真は候補に入れない。
        public static List<List<MediaItem>> BuildGroups(List<MediaItem> items, int threshold)
        {
            List<List<MediaItem>> result = new List<List<MediaItem>>();
            Dictionary<string, List<MediaItem>> byDir = new Dictionary<string, List<MediaItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (MediaItem it in items)
            {
                if (it.IsVideo)
                {
                    List<MediaItem> single = new List<MediaItem>();
                    single.Add(it);
                    result.Add(single);
                    continue;
                }
                if (it.Failed || !it.HasHash) continue;
                string dir = System.IO.Path.GetDirectoryName(it.Path) ?? "";
                List<MediaItem> list;
                if (!byDir.TryGetValue(dir, out list))
                {
                    list = new List<MediaItem>();
                    byDir[dir] = list;
                }
                list.Add(it);
            }
            foreach (KeyValuePair<string, List<MediaItem>> kv in byDir)
            {
                List<MediaItem> list = kv.Value;
                int n = list.Count;
                int[] parent = new int[n];
                for (int i = 0; i < n; i++) parent[i] = i;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        if (Hamming(list[i].Hash, list[j].Hash) <= threshold)
                        {
                            int ri = Find(parent, i);
                            int rj = Find(parent, j);
                            if (ri != rj) parent[rj] = ri;
                        }
                    }
                }
                Dictionary<int, List<MediaItem>> groups = new Dictionary<int, List<MediaItem>>();
                for (int i = 0; i < n; i++)
                {
                    int root = Find(parent, i);
                    List<MediaItem> g;
                    if (!groups.TryGetValue(root, out g))
                    {
                        g = new List<MediaItem>();
                        groups[root] = g;
                    }
                    g.Add(list[i]);
                }
                foreach (KeyValuePair<int, List<MediaItem>> gk in groups) result.Add(gk.Value);
            }
            return result;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        // ---------- 結果の文章 ----------
        public static string Summarize(ScanResult sr, Progress p, int groupCount)
        {
            int photos = 0, videos = 0;
            foreach (MediaItem it in sr.Items)
            {
                if (it.IsVideo) videos++;
                else if (!it.Failed) photos++;
            }
            int skipped = 0;
            foreach (KeyValuePair<string, int> kv in sr.Skipped) skipped += kv.Value;
            return string.Format("写真 {0} 枚 / 動画 {1} 本 / 似たカットのまとまり {2} グループ / 計算に失敗して除外 {3} 枚 / 読めないフォルダ {4} / 対象外ファイル {5} 件(詳細は log.txt)",
                photos, videos, groupCount, p.Failed, sr.UnreadableDirs, skipped);
        }

        public static string BuildLog(string folder, ScanResult sr, Progress p, int groupCount)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("フォルダ: " + folder);
            sb.AppendLine("見つかった写真・動画: " + sr.Items.Count + " 件(うち中身で判定: " + sr.Sniffed + " 件)");
            sb.AppendLine("キャッシュから再利用: " + p.Cached + " 件 / 新しく計算: " + p.Total + " 件");
            sb.AppendLine(Summarize(sr, p, groupCount));
            sb.AppendLine();
            sb.AppendLine("対象外にしたファイル(拡張子別):");
            List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(sr.Skipped);
            list.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
            foreach (KeyValuePair<string, int> kv in list) sb.AppendLine("  " + kv.Key + " : " + kv.Value);
            sb.AppendLine();
            sb.AppendLine("計算に失敗した例(最大50件):");
            foreach (string e in p.GetErrors()) sb.AppendLine("  " + e);
            return sb.ToString();
        }
    }
}
