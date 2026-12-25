// 鉄拳8 死体蹴り率記録アプリ
// .NET Framework 標準のみ・C# 5 構文。build.bat で csc.exe によりビルドします。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    // ---------------------------------------------------------------- 設定
    class Settings
    {
        public string ShareUrl = "";       // Apps Script の Web アプリ URL（空ならローカルのみ）
        public string ShareKey = "";       // 共有キー
        public string ClientId = "";       // この PC の匿名ID（自動生成）
        public string OcrLang = "";        // 空なら Windows の表示言語。例: ja / en-US
        public double RegX = 60, RegY = 10, RegW = 35, RegH = 8; // 読み取り範囲（画面に対する %）
        public int ScanSeconds = 3;        // 自動読み取りの間隔（秒）
        public int CooldownSeconds = 60;   // 同じ相手への連続記録を受け付けない秒数
        public bool AutoScan = false;

        static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TekkenCorpseKick");
                Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string DataDir { get { return Dir; } }
        static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }

        static double D(string s, double def)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        static int I(string s, int def)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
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
                            case "ClientId": s.ClientId = v; break;
                            case "OcrLang": s.OcrLang = v; break;
                            case "RegX": s.RegX = D(v, s.RegX); break;
                            case "RegY": s.RegY = D(v, s.RegY); break;
                            case "RegW": s.RegW = D(v, s.RegW); break;
                            case "RegH": s.RegH = D(v, s.RegH); break;
                            case "ScanSeconds": s.ScanSeconds = I(v, s.ScanSeconds); break;
                            case "CooldownSeconds": s.CooldownSeconds = I(v, s.CooldownSeconds); break;
                            case "AutoScan": s.AutoScan = v == "1"; break;
                        }
                    }
                }
            }
            catch (Exception) { }
            if (s.ClientId.Length == 0)
            {
                s.ClientId = Guid.NewGuid().ToString("N");
                s.Save();
            }
            return s;
        }

        public void Save()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            string[] lines = new string[]
            {
                "ShareUrl=" + ShareUrl, "ShareKey=" + ShareKey, "ClientId=" + ClientId, "OcrLang=" + OcrLang,
                "RegX=" + RegX.ToString(c), "RegY=" + RegY.ToString(c), "RegW=" + RegW.ToString(c), "RegH=" + RegH.ToString(c),
                "ScanSeconds=" + ScanSeconds.ToString(c), "CooldownSeconds=" + CooldownSeconds.ToString(c),
                "AutoScan=" + (AutoScan ? "1" : "0")
            };
            try { File.WriteAllLines(FilePath, lines, new UTF8Encoding(false)); } catch (Exception) { }
        }

        public bool ShareEnabled
        {
            get { return ShareUrl.Length > 0 && ShareKey.Length > 0; }
        }
    }

    // ---------------------------------------------------------------- ローカル記録
    class Rec
    {
        public string Uid;
        public long Ticks;      // UTC
        public string Name;     // 表示用ID
        public string Key;      // 照合用ID
        public bool Kicked;
        public bool Shared;
    }

    class Stats
    {
        public int Games;
        public int Kicks;
        public double Rate { get { return Games == 0 ? 0 : 100.0 * Kicks / Games; } }
    }

    class Store
    {
        readonly object sync = new object();
        readonly List<Rec> list = new List<Rec>();
        readonly string path = Path.Combine(Settings.DataDir, "records.txt");

        public Store()
        {
            try
            {
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        long t;
                        if (f.Length < 6 || !long.TryParse(f[1], out t)) continue;
                        Rec r = new Rec();
                        r.Uid = f[0]; r.Ticks = t; r.Name = f[2]; r.Key = f[3];
                        r.Kicked = f[4] == "1"; r.Shared = f[5] == "1";
                        list.Add(r);
                    }
                }
            }
            catch (Exception) { }
        }

        void SaveLocked()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Rec r in list)
                sb.Append(r.Uid).Append('\t').Append(r.Ticks).Append('\t').Append(r.Name).Append('\t').Append(r.Key)
                  .Append('\t').Append(r.Kicked ? "1" : "0").Append('\t').Append(r.Shared ? "1" : "0").Append('\n');
            try { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); } catch (Exception) { }
        }

        // 同じ相手に対して cooldown 秒以内の記録があれば追加しない。
        public Rec TryAdd(string name, string key, bool kicked, int cooldownSeconds)
        {
            lock (sync)
            {
                long now = DateTime.UtcNow.Ticks;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Rec o = list[i];
                    if (o.Key == key && Math.Abs(now - o.Ticks) < (long)cooldownSeconds * TimeSpan.TicksPerSecond)
                        return null;
                }
                Rec r = new Rec();
                r.Uid = Guid.NewGuid().ToString("N"); r.Ticks = now; r.Name = name; r.Key = key;
                r.Kicked = kicked; r.Shared = false;
                list.Add(r);
                SaveLocked();
                return r;
            }
        }

        public Stats Mine(string key)
        {
            Stats s = new Stats();
            lock (sync)
            {
                foreach (Rec r in list)
                    if (r.Key == key) { s.Games++; if (r.Kicked) s.Kicks++; }
            }
            return s;
        }

        public List<Rec> Unshared()
        {
            lock (sync)
            {
                List<Rec> l = new List<Rec>();
                foreach (Rec r in list) if (!r.Shared) l.Add(r);
                return l;
            }
        }

        public void MarkShared(string uid)
        {
            lock (sync)
            {
                foreach (Rec r in list) if (r.Uid == uid) r.Shared = true;
                SaveLocked();
            }
        }
    }

    // ---------------------------------------------------------------- 共有（Apps Script）
    class Share
    {
        static Share() { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch (Exception) { } }

        static string Call(string method, string url, string body)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = 20000;
            req.AllowAutoRedirect = true;
            req.UserAgent = "TekkenCorpseKick";
            if (body != null)
            {
                byte[] b = Encoding.UTF8.GetBytes(body);
                req.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
                req.ContentLength = b.Length;
                using (Stream s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (WebResponse res = req.GetResponse())
            using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static string Enc(string s) { return Uri.EscapeDataString(s ?? ""); }

        static void CheckOk(string json)
        {
            if (!Regex.IsMatch(json, "\"ok\"\\s*:\\s*true"))
            {
                Match m = Regex.Match(json, "\"error\"\\s*:\\s*\"([^\"]*)\"");
                throw new Exception(m.Success ? m.Groups[1].Value : "共有先から想定外の返事がありました。URLを確認してください。");
            }
        }

        public static void Send(Settings st, Rec r)
        {
            string body = "action=record&key=" + Enc(st.ShareKey) + "&client=" + Enc(st.ClientId) + "&uid=" + Enc(r.Uid)
                + "&idkey=" + Enc(r.Key) + "&name=" + Enc(r.Name) + "&kicked=" + (r.Kicked ? "1" : "0")
                + "&ts=" + Enc(new DateTime(r.Ticks, DateTimeKind.Utc).ToString("o"));
            CheckOk(Call("POST", st.ShareUrl, body));
        }

        public static Stats Fetch(Settings st, string key)
        {
            string sep = st.ShareUrl.IndexOf('?') >= 0 ? "&" : "?";
            string json = Call("GET", st.ShareUrl + sep + "action=stats&key=" + Enc(st.ShareKey) + "&idkey=" + Enc(key), null);
            CheckOk(json);
            Stats s = new Stats();
            Match g = Regex.Match(json, "\"games\"\\s*:\\s*(\\d+)");
            Match k = Regex.Match(json, "\"kicks\"\\s*:\\s*(\\d+)");
            if (g.Success) s.Games = int.Parse(g.Groups[1].Value);
            if (k.Success) s.Kicks = int.Parse(k.Groups[1].Value);
            return s;
        }
    }

    // ---------------------------------------------------------------- 画面キャプチャとOCR
    static class Ocr
    {
        // Windows 標準の Windows.Media.Ocr を PowerShell 5.1 から呼び出す（ASCII のみ）。
        const string Script = @"param([string]$Path,[string]$Lang)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
try {
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics,ContentType=WindowsRuntime]
$null=[Windows.Globalization.Language,Windows.Globalization,ContentType=WindowsRuntime]
$asTask=([System.WindowsRuntimeSystemExtensions].GetMethods()|Where-Object{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0]
function Await($op,$t){ $task=$asTask.MakeGenericMethod($t).Invoke($null,@($op)); $task.Wait(-1)|Out-Null; $task.Result }
$file=Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
$stream=Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$dec=Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bmp=Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
if($Lang){ $eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language($Lang))) } else { $eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
if($eng -eq $null){ Write-Output 'ERROR:NOLANG'; exit 0 }
$res=Await ($eng.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
foreach($l in $res.Lines){ Write-Output $l.Text }
} catch { Write-Output ('ERROR:'+$_.Exception.Message) }
";

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();
        public static void InitDpi() { try { SetProcessDPIAware(); } catch (Exception) { } }

        public static Bitmap Capture(Settings st)
        {
            Rectangle sb = Screen.PrimaryScreen.Bounds;
            double rx = Math.Max(0, Math.Min(99, st.RegX)), ry = Math.Max(0, Math.Min(99, st.RegY));
            double rw = Math.Max(1, Math.Min(100 - rx, st.RegW)), rh = Math.Max(1, Math.Min(100 - ry, st.RegH));
            int x = sb.X + (int)(sb.Width * rx / 100.0), y = sb.Y + (int)(sb.Height * ry / 100.0);
            int w = Math.Max(8, (int)(sb.Width * rw / 100.0)), h = Math.Max(8, (int)(sb.Height * rh / 100.0));
            using (Bitmap raw = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(raw)) g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
                // 小さい文字は読み取りにくいので拡大する
                int scale = w < 500 ? 3 : (w < 1000 ? 2 : 1);
                Bitmap big = new Bitmap(w * scale, h * scale);
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(raw, 0, 0, w * scale, h * scale);
                }
                return big;
            }
        }

        // 画像から文字列を読み取る。失敗時は Exception（日本語メッセージ）。
        public static string Read(Bitmap bmp, string lang)
        {
            string dir = Settings.DataDir;
            string png = Path.Combine(dir, "capture.png");
            string ps1 = Path.Combine(dir, "ocr.ps1");
            bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            File.WriteAllText(ps1, Script, new UTF8Encoding(true));

            ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\" -Path \"" + png + "\" -Lang \"" + (lang ?? "") + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch (Exception) { }
                    throw new Exception("文字の読み取りに時間がかかりすぎたため中止しました。");
                }
                output = output.Trim();
                if (output.StartsWith("ERROR:"))
                {
                    if (output == "ERROR:NOLANG")
                        throw new Exception("Windows の文字認識（OCR）が使えません。設定の「言語」を確認するか、Windows の言語設定で日本語/英語の言語パックを追加してください。");
                    throw new Exception("文字の読み取りに失敗しました: " + output.Substring(6));
                }
                return output;
            }
        }
    }

    // ---------------------------------------------------------------- 画面
    class MainForm : Form
    {
        readonly Settings st = Settings.Load();
        readonly Store store = new Store();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        TextBox txtId;
        Label lblMatch, lblMine, lblGlobal, lblStatus;
        Button btnKick, btnScan, btnSearch, btnEnd, btnSettings, btnPreview;
        CheckBox chkAuto;

        // 現在のマッチ
        string curName, curKey, aliasKey;
        bool curRecorded;
        // 読み取り結果の安定判定
        string candKey, candName;
        int candCount, missCount;
        // バックグラウンド処理
        int scanBusy;
        readonly object flushLock = new object();

        public MainForm()
        {
            Text = "鉄拳8 死体蹴り率記録";
            ClientSize = new Size(520, 470);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Meiryo UI", 9f);
            BuildUi();
            timer.Tick += delegate { if (chkAuto.Checked) ScanAsync(false); };
            ApplyTimer();
            RefreshStats();
            FlushAsync();
        }

        void BuildUi()
        {
            Label l1 = new Label(); l1.Text = "相手のID（読み取り結果。違っていたら直して Enter）"; l1.SetBounds(12, 10, 490, 18);
            txtId = new TextBox(); txtId.SetBounds(12, 30, 300, 26); txtId.Font = new Font("Meiryo UI", 12f);
            txtId.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoSearch(); }
            };
            btnSearch = Btn("検索 / 修正", 322, 28, 90, 28, delegate { DoSearch(); });
            btnScan = Btn("画面から読み取り", 418, 28, 92, 28, delegate { ScanAsync(true); });

            chkAuto = new CheckBox(); chkAuto.Text = "自動で読み取る"; chkAuto.SetBounds(12, 62, 140, 22); chkAuto.Checked = st.AutoScan;
            chkAuto.CheckedChanged += delegate { st.AutoScan = chkAuto.Checked; st.Save(); ApplyTimer(); };
            btnPreview = Btn("範囲を確認", 330, 60, 85, 26, delegate { Preview(); });
            btnSettings = Btn("設定", 424, 60, 86, 26, delegate { OpenSettings(); });

            lblMatch = new Label(); lblMatch.SetBounds(12, 96, 498, 22); lblMatch.Font = new Font("Meiryo UI", 10f, FontStyle.Bold);
            lblMatch.Text = "試合: （まだ始まっていません）";

            GroupBox gm = new GroupBox(); gm.Text = "自分の記録"; gm.SetBounds(12, 124, 498, 66);
            lblMine = new Label(); lblMine.SetBounds(10, 22, 478, 36); lblMine.Font = new Font("Meiryo UI", 11f); gm.Controls.Add(lblMine);
            GroupBox gg = new GroupBox(); gg.Text = "全体の記録（共有）"; gg.SetBounds(12, 196, 498, 66);
            lblGlobal = new Label(); lblGlobal.SetBounds(10, 22, 478, 36); lblGlobal.Font = new Font("Meiryo UI", 11f); gg.Controls.Add(lblGlobal);

            btnKick = Btn("死体蹴りされた", 12, 276, 498, 64, delegate { DoKick(); });
            btnKick.Font = new Font("Meiryo UI", 16f, FontStyle.Bold);
            btnKick.BackColor = Color.FromArgb(255, 214, 214);

            Label hint = new Label(); hint.SetBounds(12, 346, 498, 52); hint.ForeColor = Color.DimGray;
            hint.Text = "死体蹴りされなかった試合はボタン不要です。次のマッチング開始・相手IDの変更・相手IDが消えた時点で、自動的に「されなかった」と1試合分を記録します（ボタンを押した試合は二重に数えません）。";
            btnEnd = Btn("試合を終了する", 12, 402, 150, 28, delegate { EndMatch("手動で終了"); });

            lblStatus = new Label(); lblStatus.SetBounds(12, 436, 498, 30); lblStatus.ForeColor = Color.DimGray;

            Controls.AddRange(new Control[] { l1, txtId, btnSearch, btnScan, chkAuto, btnPreview, btnSettings, lblMatch, gm, gg, btnKick, hint, btnEnd, lblStatus });
        }

        Button Btn(string text, int x, int y, int w, int h, EventHandler click)
        {
            Button b = new Button(); b.Text = text; b.SetBounds(x, y, w, h); b.Click += click; return b;
        }

        // ---- ID の整形・照合キー
        static string CleanName(string raw)
        {
            if (raw == null) return "";
            string first = "";
            foreach (string line in raw.Split(new char[] { '\r', '\n' }))
                if (line.Trim().Length > 0) { first = line.Trim(); break; }
            first = Regex.Replace(first, "\\s+", " ").Replace("\t", " ");
            if (first.Length > 40) first = first.Substring(0, 40);
            return first;
        }
        static string KeyOf(string name)
        {
            string k = name;
            try { k = name.Normalize(NormalizationForm.FormKC); } catch (Exception) { }
            return Regex.Replace(k, "\\s+", "").ToLowerInvariant();
        }

        void Status(string msg)
        {
            lblStatus.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
        }
        void UI(MethodInvoker a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (Exception) { }
        }

        void ApplyTimer()
        {
            timer.Interval = Math.Max(1, st.ScanSeconds) * 1000;
            timer.Enabled = chkAuto.Checked;
        }

        // ---- 読み取り
        void ScanAsync(bool manual)
        {
            if (Interlocked.CompareExchange(ref scanBusy, 1, 0) != 0) return;
            if (manual) Status("画面を読み取っています…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text = null, err = null;
                try
                {
                    using (Bitmap bmp = Ocr.Capture(st)) text = Ocr.Read(bmp, st.OcrLang);
                }
                catch (Exception ex) { err = ex.Message; }
                finally { Interlocked.Exchange(ref scanBusy, 0); }
                UI(delegate
                {
                    if (err != null)
                    {
                        if (manual || !chkAuto.Checked || lblStatus.Text.IndexOf(err) < 0) Status(err);
                        return;
                    }
                    HandleRead(text, manual);
                });
            });
        }

        void HandleRead(string raw, bool immediate)
        {
            string name = CleanName(raw);
            if (name.Length == 0)
            {
                candKey = null; candCount = 0;
                if (curKey != null)
                {
                    missCount++;
                    if (immediate || missCount >= 2) EndMatch("相手IDが読み取れなくなった");
                }
                else if (immediate) Status("文字を読み取れませんでした。「範囲を確認」で読み取り範囲を調整してください。");
                return;
            }
            string key = KeyOf(name);
            missCount = 0;
            if (curKey != null && (key == curKey || key == aliasKey)) { candKey = null; candCount = 0; return; }
            if (key == candKey) candCount++; else { candKey = key; candName = name; candCount = 1; }
            if (immediate || candCount >= 2)
            {
                candKey = null; candCount = 0;
                EndMatch("次のマッチングを検出");
                StartMatch(name, key);
            }
        }

        // ---- マッチの開始・終了
        void StartMatch(string name, string key)
        {
            curName = name; curKey = key; aliasKey = null; curRecorded = false; missCount = 0;
            txtId.Text = name;
            lblMatch.Text = "試合中の相手: " + name;
            Status("マッチング開始: " + name);
            RefreshStats();
        }

        void EndMatch(string reason)
        {
            if (curKey == null) return;
            string name = curName;
            string msg;
            if (!curRecorded)
            {
                Rec r = store.TryAdd(curName, curKey, false, st.CooldownSeconds);
                if (r != null) { msg = name + " … 「されなかった」を自動記録（" + reason + "）"; FlushAsync(); }
                else msg = name + " … 連続記録の制限中のため記録しませんでした（" + reason + "）";
            }
            else msg = name + " … 記録済みの試合を終了（" + reason + "）";
            curName = null; curKey = null; aliasKey = null; curRecorded = false;
            lblMatch.Text = "試合: （終了しました。次のマッチングを待っています）";
            Status(msg);
            RefreshStats();
        }

        // ---- 手動検索・修正
        void DoSearch()
        {
            string name = CleanName(txtId.Text);
            if (name.Length == 0) return;
            string key = KeyOf(name);
            if (curKey == null)
            {
                // 試合外なら記録は増やさず、表示だけ行う（検索のたびに「されなかった」が付かないように）
                RefreshStats();
                return;
            }
            if (key != curKey)
            {
                // OCR の誤認識を手で直した。以後その読み取り結果は同じ試合として扱う。
                aliasKey = curKey;
                curName = name; curKey = key;
                lblMatch.Text = "試合中の相手: " + name + "（修正済み）";
                Status("相手IDを修正しました: " + name);
            }
            RefreshStats();
        }

        void DoKick()
        {
            if (curKey == null)
            {
                string name = CleanName(txtId.Text);
                if (name.Length == 0) { Status("相手のIDがありません。先にIDを読み取るか入力してください。"); return; }
                StartMatch(name, KeyOf(name));
            }
            if (curRecorded) { Status("この試合はすでに「死体蹴りされた」を記録済みです。"); return; }
            Rec r = store.TryAdd(curName, curKey, true, st.CooldownSeconds);
            curRecorded = true; // 制限で弾かれた場合も、終了時に「されなかった」を重ねない
            if (r == null) Status("同じ相手への連続記録は制限されています（" + st.CooldownSeconds + "秒）。記録しませんでした。");
            else { Status(curName + " … 「死体蹴りされた」を記録しました"); FlushAsync(); }
            RefreshStats();
        }

        // ---- 表示
        static string Fmt(Stats s)
        {
            return "対戦数 " + s.Games + "　死体蹴り " + s.Kicks + "回　死体蹴り率 " + (s.Games == 0 ? "--" : s.Rate.ToString("0.0") + "%");
        }

        void RefreshStats()
        {
            string name = curName != null ? curName : CleanName(txtId.Text);
            if (name.Length == 0) { lblMine.Text = "（相手IDがありません）"; lblGlobal.Text = st.ShareEnabled ? "（相手IDがありません）" : "共有先が未設定です"; return; }
            string key = curKey != null ? curKey : KeyOf(name);
            lblMine.Text = name + "\n" + Fmt(store.Mine(key));
            if (!st.ShareEnabled) { lblGlobal.Text = "共有先が未設定です（設定画面で入力するとみんなの記録が見られます）"; return; }
            lblGlobal.Text = "取得中…";
            Settings snap = st;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text;
                try { text = name + "\n" + Fmt(Share.Fetch(snap, key)); }
                catch (Exception ex) { text = "取得できませんでした: " + ex.Message; }
                UI(delegate
                {
                    string now = curName != null ? curName : CleanName(txtId.Text);
                    if (KeyOf(now) == key) lblGlobal.Text = text;
                });
            });
        }

        // ---- 共有への送信（未送信分をまとめて再送）
        void FlushAsync()
        {
            if (!st.ShareEnabled) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                bool sent = false;
                lock (flushLock)
                {
                    foreach (Rec r in store.Unshared())
                    {
                        try { Share.Send(st, r); store.MarkShared(r.Uid); sent = true; }
                        catch (Exception ex) { err = ex.Message; break; }
                    }
                }
                UI(delegate
                {
                    if (err != null) Status("共有先に送れませんでした（あとで自動的に再送します）: " + err);
                    else if (sent) RefreshStats();
                });
            });
        }

        // ---- 設定・範囲確認
        void OpenSettings()
        {
            using (SettingsForm f = new SettingsForm(st))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    st.Save();
                    ApplyTimer();
                    Status("設定を保存しました");
                    RefreshStats();
                    FlushAsync();
                }
            }
        }

        void Preview()
        {
            Status("読み取り範囲を確認しています…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bitmap bmp = null; string text = null, err = null;
                try { bmp = Ocr.Capture(st); text = Ocr.Read(bmp, st.OcrLang); }
                catch (Exception ex) { err = ex.Message; }
                UI(delegate
                {
                    Status(err != null ? err : "範囲を確認しました");
                    Form f = new Form();
                    f.Text = "読み取り範囲の確認"; f.StartPosition = FormStartPosition.CenterParent; f.ClientSize = new Size(560, 300);
                    TextBox t = new TextBox(); t.Multiline = true; t.ReadOnly = true; t.Dock = DockStyle.Bottom; t.Height = 90;
                    t.Text = err != null ? err : "読み取り結果:\r\n" + (text.Trim().Length == 0 ? "（文字が読み取れませんでした）" : text.Replace("\n", "\r\n"));
                    PictureBox pb = new PictureBox(); pb.Dock = DockStyle.Fill; pb.SizeMode = PictureBoxSizeMode.Zoom; pb.Image = bmp;
                    f.Controls.Add(pb); f.Controls.Add(t);
                    f.ShowDialog(this);
                    f.Dispose();
                    if (bmp != null) bmp.Dispose();
                });
            });
        }
    }

    class SettingsForm : Form
    {
        readonly Settings st;
        TextBox url, key, lang, rx, ry, rw, rh, scan, cool;

        public SettingsForm(Settings s)
        {
            st = s;
            Text = "設定"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ClientSize = new Size(500, 400); Font = new Font("Meiryo UI", 9f);
            int y = 12;
            url = Row("共有先URL（Apps Script）", st.ShareUrl, ref y, 470);
            key = Row("共有キー", st.ShareKey, ref y, 470); key.UseSystemPasswordChar = true;
            Label n = new Label(); n.Text = "※ 2つとも空のままなら、記録はこのPCにだけ保存されます。"; n.SetBounds(12, y, 476, 18); n.ForeColor = Color.DimGray; Controls.Add(n); y += 26;
            Label g = new Label(); g.Text = "読み取り範囲（画面全体に対する%）"; g.SetBounds(12, y, 476, 18); Controls.Add(g); y += 20;
            rx = Small("左端 X", st.RegX, 12, y); ry = Small("上端 Y", st.RegY, 132, y); rw = Small("幅", st.RegW, 252, y); rh = Small("高さ", st.RegH, 372, y);
            y += 52;
            lang = Row("OCRの言語（空欄なら自動。例: ja / en-US）", st.OcrLang, ref y, 470);
            scan = Row("自動読み取りの間隔（秒）", st.ScanSeconds.ToString(), ref y, 100);
            cool = Row("同じ相手への連続記録を受け付けない時間（秒）", st.CooldownSeconds.ToString(), ref y, 100);
            Button ok = new Button(); ok.Text = "保存"; ok.SetBounds(300, y + 8, 90, 28); ok.Click += OnOk; Controls.Add(ok);
            Button cancel = new Button(); cancel.Text = "キャンセル"; cancel.SetBounds(398, y + 8, 90, 28); cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
        }

        TextBox Row(string label, string value, ref int y, int w)
        {
            Label l = new Label(); l.Text = label; l.SetBounds(12, y, 476, 18); Controls.Add(l);
            TextBox t = new TextBox(); t.Text = value; t.SetBounds(12, y + 19, w, 24); Controls.Add(t);
            y += 50;
            return t;
        }
        TextBox Small(string label, double v, int x, int y)
        {
            Label l = new Label(); l.Text = label; l.SetBounds(x, y, 100, 18); Controls.Add(l);
            TextBox t = new TextBox(); t.Text = v.ToString(CultureInfo.InvariantCulture); t.SetBounds(x, y + 19, 100, 24); Controls.Add(t);
            return t;
        }

        void OnOk(object sender, EventArgs e)
        {
            double a, b, c, d; int sc, co;
            CultureInfo ci = CultureInfo.InvariantCulture;
            if (!double.TryParse(rx.Text, NumberStyles.Float, ci, out a) || !double.TryParse(ry.Text, NumberStyles.Float, ci, out b)
                || !double.TryParse(rw.Text, NumberStyles.Float, ci, out c) || !double.TryParse(rh.Text, NumberStyles.Float, ci, out d)
                || a < 0 || b < 0 || c <= 0 || d <= 0 || a + c > 100.01 || b + d > 100.01)
            { MessageBox.Show("読み取り範囲は数字で入力してください（左端+幅、上端+高さは100以内）。", "設定"); return; }
            if (!int.TryParse(scan.Text, out sc) || sc < 1 || sc > 60) { MessageBox.Show("自動読み取りの間隔は1〜60秒で入力してください。", "設定"); return; }
            if (!int.TryParse(cool.Text, out co) || co < 0 || co > 86400) { MessageBox.Show("連続記録の制限時間は0〜86400秒で入力してください。", "設定"); return; }
            string u = url.Text.Trim();
            if (u.Length > 0 && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show("共有先URLは https:// で始まるものを入力してください。", "設定"); return; }
            st.ShareUrl = u; st.ShareKey = key.Text.Trim(); st.OcrLang = lang.Text.Trim();
            st.RegX = a; st.RegY = b; st.RegW = c; st.RegH = d; st.ScanSeconds = sc; st.CooldownSeconds = co;
            DialogResult = DialogResult.OK;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Ocr.InitDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
