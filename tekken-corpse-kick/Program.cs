// 鉄拳8 死体蹴り率記録アプリ（.NET Framework 標準のみ / C# 5 構文）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    // ===== 設定 =====
    class Settings
    {
        public string UserId = "";
        public string ShareUrl = "";
        public string ShareKey = "";
        // 読み取り範囲（画面全体に対する % ）
        public double RegionX = 60, RegionY = 85, RegionW = 38, RegionH = 6;
        public int Scale = 3;
        public int LimitSeconds = 300;
        public int ScanSeconds = 3;
        public bool AutoScan = false;

        static string Dir()
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TekkenCorpseKick");
            Directory.CreateDirectory(d);
            return d;
        }
        public static string DataDir { get { return Dir(); } }
        static string FilePath { get { return Path.Combine(Dir(), "settings.ini"); } }

        static double D(string s, double def)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        static int I(string s, int def)
        {
            int v;
            return int.TryParse(s, out v) ? v : def;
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
                        if (p < 0) continue;
                        string k = line.Substring(0, p).Trim();
                        string v = line.Substring(p + 1).Trim();
                        switch (k)
                        {
                            case "UserId": s.UserId = v; break;
                            case "ShareUrl": s.ShareUrl = v; break;
                            case "ShareKey": s.ShareKey = v; break;
                            case "RegionX": s.RegionX = D(v, s.RegionX); break;
                            case "RegionY": s.RegionY = D(v, s.RegionY); break;
                            case "RegionW": s.RegionW = D(v, s.RegionW); break;
                            case "RegionH": s.RegionH = D(v, s.RegionH); break;
                            case "Scale": s.Scale = I(v, s.Scale); break;
                            case "LimitSeconds": s.LimitSeconds = I(v, s.LimitSeconds); break;
                            case "ScanSeconds": s.ScanSeconds = I(v, s.ScanSeconds); break;
                            case "AutoScan": s.AutoScan = v == "1"; break;
                        }
                    }
                }
            }
            catch { }
            if (string.IsNullOrEmpty(s.UserId)) { s.UserId = Guid.NewGuid().ToString("N"); s.Save(); }
            return s;
        }

        public void Save()
        {
            try
            {
                CultureInfo c = CultureInfo.InvariantCulture;
                string[] lines = new string[]
                {
                    "UserId=" + UserId, "ShareUrl=" + ShareUrl, "ShareKey=" + ShareKey,
                    "RegionX=" + RegionX.ToString(c), "RegionY=" + RegionY.ToString(c),
                    "RegionW=" + RegionW.ToString(c), "RegionH=" + RegionH.ToString(c),
                    "Scale=" + Scale, "LimitSeconds=" + LimitSeconds, "ScanSeconds=" + ScanSeconds,
                    "AutoScan=" + (AutoScan ? "1" : "0")
                };
                File.WriteAllLines(FilePath, lines, Encoding.UTF8);
            }
            catch { }
        }
    }

    // ===== 記録（自分の分はローカルファイルに保存）=====
    class Rec
    {
        public DateTime Time;
        public string Id;
        public bool Kicked;
    }

    class Stats
    {
        public int Total;
        public int Kicked;
        public double Rate { get { return Total == 0 ? 0 : 100.0 * Kicked / Total; } }
        public string Text()
        {
            return "対戦数 " + Total + " ／ 死体蹴り " + Kicked + " 回 ／ 死体蹴り率 " +
                (Total == 0 ? "--" : Rate.ToString("0.0", CultureInfo.InvariantCulture) + "%");
        }
    }

    class Store
    {
        readonly List<Rec> recs = new List<Rec>();
        readonly string path;

        public Store()
        {
            path = Path.Combine(Settings.DataDir, "records.tsv");
            try
            {
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        long ticks;
                        if (f.Length < 3 || !long.TryParse(f[0], out ticks)) continue;
                        Rec r = new Rec();
                        r.Time = new DateTime(ticks);
                        r.Id = f[1];
                        r.Kicked = f[2] == "1";
                        recs.Add(r);
                    }
                }
            }
            catch { }
        }

        public static string Norm(string id)
        {
            return (id ?? "").Trim().ToLowerInvariant();
        }

        public Stats Get(string id)
        {
            string n = Norm(id);
            Stats s = new Stats();
            foreach (Rec r in recs)
            {
                if (Norm(r.Id) != n) continue;
                s.Total++;
                if (r.Kicked) s.Kicked++;
            }
            return s;
        }

        // 直近に同じ相手を記録した時刻（無ければ null）
        public DateTime? LastTime(string id)
        {
            string n = Norm(id);
            DateTime? last = null;
            foreach (Rec r in recs)
                if (Norm(r.Id) == n && (last == null || r.Time > last.Value)) last = r.Time;
            return last;
        }

        public void Add(string id, bool kicked)
        {
            Rec r = new Rec();
            r.Time = DateTime.UtcNow;
            r.Id = id.Trim();
            r.Kicked = kicked;
            recs.Add(r);
            try
            {
                File.AppendAllText(path, r.Time.Ticks + "\t" + r.Id + "\t" + (kicked ? "1" : "0") + "\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    // ===== 共有（Apps Script Web アプリ）=====
    static class Share
    {
        static string Call(Settings st, string query)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            string url = st.ShareUrl + (st.ShareUrl.Contains("?") ? "&" : "?") + query +
                "&key=" + Uri.EscapeDataString(st.ShareKey ?? "");
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 15000;
            req.AllowAutoRedirect = true;
            using (WebResponse res = req.GetResponse())
            using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd().Trim();
        }

        // 応答は "OK<TAB>対戦数<TAB>死体蹴り数"
        public static Stats Query(Settings st, string id)
        {
            string r = Call(st, "action=stats&id=" + Uri.EscapeDataString(id));
            string[] f = r.Split('\t');
            int t, k;
            if (f.Length < 3 || f[0] != "OK" || !int.TryParse(f[1], out t) || !int.TryParse(f[2], out k))
                throw new Exception("共有先の応答が想定と違います: " + (r.Length > 80 ? r.Substring(0, 80) : r));
            Stats s = new Stats();
            s.Total = t;
            s.Kicked = k;
            return s;
        }

        public static void Send(Settings st, string id, bool kicked)
        {
            string r = Call(st, "action=add&id=" + Uri.EscapeDataString(id) + "&kicked=" + (kicked ? "1" : "0") +
                "&user=" + Uri.EscapeDataString(st.UserId) + "&limit=" + st.LimitSeconds);
            if (!r.StartsWith("OK") && !r.StartsWith("SKIP"))
                throw new Exception("共有先の応答が想定と違います: " + (r.Length > 80 ? r.Substring(0, 80) : r));
        }
    }

    // ===== OCR（Windows 標準の Windows.Media.Ocr を PowerShell 経由で利用）=====
    static class Ocr
    {
        const string Script =
"param($Path)\r\n" +
"[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\r\n" +
"Add-Type -AssemblyName System.Runtime.WindowsRuntime\r\n" +
"$null = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]\r\n" +
"$null = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]\r\n" +
"$null = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics,ContentType=WindowsRuntime]\r\n" +
"$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]\r\n" +
"function Await($op, $type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result }\r\n" +
"$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])\r\n" +
"$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])\r\n" +
"$dec = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])\r\n" +
"$bmp = Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])\r\n" +
"$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()\r\n" +
"if ($engine -eq $null) { Write-Error 'OCR engine unavailable'; exit 2 }\r\n" +
"$res = Await ($engine.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])\r\n" +
"$res.Text\r\n";

        public static Bitmap Capture(Settings s)
        {
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            int x = scr.X + (int)(scr.Width * s.RegionX / 100.0);
            int y = scr.Y + (int)(scr.Height * s.RegionY / 100.0);
            int w = Math.Max(8, (int)(scr.Width * s.RegionW / 100.0));
            int h = Math.Max(8, (int)(scr.Height * s.RegionH / 100.0));
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
            return bmp;
        }

        public static string Read(Bitmap src, int scale)
        {
            if (scale < 1) scale = 1;
            string tmp = Path.GetTempPath();
            string png = Path.Combine(tmp, "tck_ocr_" + Guid.NewGuid().ToString("N") + ".png");
            string ps1 = Path.Combine(tmp, "tck_ocr.ps1");
            try
            {
                using (Bitmap big = new Bitmap(src.Width * scale, src.Height * scale, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(big))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, big.Width, big.Height);
                    }
                    big.Save(png, ImageFormat.Png);
                }
                File.WriteAllText(ps1, Script, new UTF8Encoding(true));
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\" -Path \"" + png + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (Process p = Process.Start(psi))
                {
                    string err = null;
                    Thread et = new Thread(delegate() { err = p.StandardError.ReadToEnd(); });
                    et.Start();
                    string outp = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } throw new Exception("OCR がタイムアウトしました"); }
                    et.Join(1000);
                    if (p.ExitCode != 0)
                        throw new Exception("OCR に失敗しました（Windows の言語パックに OCR が必要です）: " + (err ?? "").Trim());
                    return outp;
                }
            }
            finally
            {
                try { File.Delete(png); } catch { }
            }
        }

        // OCR 結果から ID らしき文字列を取り出す（先頭の非空行、空白除去）
        public static string ExtractId(string text)
        {
            if (text == null) return "";
            foreach (string line in text.Split('\n'))
            {
                string t = line.Trim().Replace(" ", "").Replace("　", "");
                if (t.Length > 0) return t;
            }
            return "";
        }
    }

    // ===== 画面 =====
    class MainForm : Form
    {
        Settings st = Settings.Load();
        Store store = new Store();
        TextBox txtId;
        Label lblMine, lblAll, lblStatus;
        Button btnKicked, btnNot, btnScan, btnSearch;
        CheckBox chkAuto;
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        string lastAuto = "";
        bool scanning;
        int searchSeq;

        public MainForm()
        {
            Text = "鉄拳8 死体蹴り率記録";
            ClientSize = new Size(560, 400);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Meiryo UI", 10f);

            Label l1 = new Label(); l1.Text = "相手のID："; l1.Location = new Point(12, 16); l1.AutoSize = true;
            txtId = new TextBox(); txtId.Location = new Point(90, 12); txtId.Width = 250;
            txtId.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
            btnSearch = new Button(); btnSearch.Text = "検索"; btnSearch.Location = new Point(348, 10); btnSearch.Size = new Size(60, 30);
            btnSearch.Click += delegate { Search(); };
            btnScan = new Button(); btnScan.Text = "画面から読み取り"; btnScan.Location = new Point(414, 10); btnScan.Size = new Size(134, 30);
            btnScan.Click += delegate { Scan(false); };

            chkAuto = new CheckBox(); chkAuto.Text = "自動で読み取る（マッチング検出）"; chkAuto.Location = new Point(12, 48); chkAuto.AutoSize = true;
            chkAuto.Checked = st.AutoScan;
            chkAuto.CheckedChanged += delegate { st.AutoScan = chkAuto.Checked; st.Save(); UpdateTimer(); };

            GroupBox gm = new GroupBox(); gm.Text = "自分の記録"; gm.Location = new Point(12, 80); gm.Size = new Size(536, 70);
            lblMine = new Label(); lblMine.Location = new Point(12, 28); lblMine.AutoSize = true; lblMine.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
            gm.Controls.Add(lblMine);
            GroupBox ga = new GroupBox(); ga.Text = "全体の記録（共有先）"; ga.Location = new Point(12, 158); ga.Size = new Size(536, 70);
            lblAll = new Label(); lblAll.Location = new Point(12, 28); lblAll.AutoSize = true; lblAll.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
            ga.Controls.Add(lblAll);

            btnKicked = new Button(); btnKicked.Text = "死体蹴りされた"; btnKicked.Location = new Point(12, 240); btnKicked.Size = new Size(264, 56);
            btnKicked.BackColor = Color.MistyRose; btnKicked.Click += delegate { Record(true); };
            btnNot = new Button(); btnNot.Text = "されなかった"; btnNot.Location = new Point(284, 240); btnNot.Size = new Size(264, 56);
            btnNot.BackColor = Color.Honeydew; btnNot.Click += delegate { Record(false); };

            Button btnSet = new Button(); btnSet.Text = "設定…"; btnSet.Location = new Point(12, 308); btnSet.Size = new Size(100, 30);
            btnSet.Click += delegate { OpenSettings(); };

            lblStatus = new Label(); lblStatus.Location = new Point(12, 348); lblStatus.Size = new Size(536, 44);
            lblStatus.ForeColor = Color.DimGray;

            Controls.AddRange(new Control[] { l1, txtId, btnSearch, btnScan, chkAuto, gm, ga, btnKicked, btnNot, btnSet, lblStatus });
            timer.Tick += delegate { Scan(true); };
            UpdateTimer();
            Refresh2();
            SetStatus(string.IsNullOrEmpty(st.ShareUrl) ? "共有先が未設定です（ローカル保存のみで動作中）。" : "共有先に接続します。");
        }

        void UpdateTimer()
        {
            timer.Stop();
            timer.Interval = Math.Max(1, st.ScanSeconds) * 1000;
            if (chkAuto.Checked) timer.Start();
        }

        void SetStatus(string s) { lblStatus.Text = s; }

        string CurId { get { return txtId.Text.Trim(); } }

        void Refresh2()
        {
            if (CurId.Length == 0)
            {
                lblMine.Text = "（IDを入力すると表示されます）";
                lblAll.Text = "";
                btnKicked.Enabled = btnNot.Enabled = false;
                return;
            }
            btnKicked.Enabled = btnNot.Enabled = true;
            lblMine.Text = store.Get(CurId).Text();
        }

        void Search()
        {
            Refresh2();
            if (CurId.Length == 0) return;
            if (string.IsNullOrEmpty(st.ShareUrl))
            {
                lblAll.Text = "（共有先が未設定です）";
                return;
            }
            lblAll.Text = "取得中…";
            int seq = ++searchSeq;
            string id = CurId;
            Settings snap = st;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text;
                try { text = Share.Query(snap, id).Text(); }
                catch (Exception ex) { text = "取得できませんでした: " + ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate { if (seq == searchSeq) lblAll.Text = text; });
                }
                catch { }
            });
        }

        void Scan(bool auto)
        {
            if (scanning) return;
            scanning = true;
            btnScan.Enabled = false;
            if (!auto) SetStatus("画面を読み取っています…");
            Settings snap = st;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string id = null, err = null;
                try
                {
                    using (Bitmap b = Ocr.Capture(snap))
                        id = Ocr.ExtractId(Ocr.Read(b, snap.Scale));
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        scanning = false;
                        btnScan.Enabled = true;
                        if (err != null) { if (!auto) SetStatus(err); return; }
                        if (id.Length == 0) { if (!auto) SetStatus("IDを読み取れませんでした。設定で読み取り範囲を調整するか、手入力してください。"); return; }
                        if (auto && id == lastAuto) return;
                        lastAuto = id;
                        txtId.Text = id;
                        SetStatus("読み取り結果：「" + id + "」（違う場合は直接直して Enter / 検索）");
                        Search();
                    });
                }
                catch { }
            });
        }

        void Record(bool kicked)
        {
            string id = CurId;
            if (id.Length == 0) return;
            DateTime? last = store.LastTime(id);
            if (last != null && (DateTime.UtcNow - last.Value).TotalSeconds < st.LimitSeconds)
            {
                int rest = st.LimitSeconds - (int)(DateTime.UtcNow - last.Value).TotalSeconds;
                SetStatus("同じ相手への連続記録は制限しています。あと約 " + rest + " 秒お待ちください。");
                return;
            }
            store.Add(id, kicked);
            Refresh2();
            string msg = "記録しました：" + id + "（" + (kicked ? "死体蹴りされた" : "されなかった") + "）";
            if (string.IsNullOrEmpty(st.ShareUrl))
            {
                SetStatus(msg);
                return;
            }
            SetStatus(msg + " ／ 共有先へ送信中…");
            Settings snap = st;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string res;
                try { Share.Send(snap, id, kicked); res = msg + " ／ 共有先へ送信しました。"; }
                catch (Exception ex) { res = msg + " ／ 共有先への送信に失敗（自分の記録には保存済み）: " + ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate { SetStatus(res); Search(); });
                }
                catch { }
            });
        }

        void OpenSettings()
        {
            using (SettingsForm f = new SettingsForm(st))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    st.Save();
                    UpdateTimer();
                    SetStatus("設定を保存しました。");
                    Search();
                }
            }
        }
    }

    class SettingsForm : Form
    {
        Settings st;
        TextBox url, key, x, y, w, h, scale, limit, scan;

        TextBox Row(string label, string val, int top, int width)
        {
            Label l = new Label(); l.Text = label; l.Location = new Point(12, top + 4); l.AutoSize = true;
            TextBox t = new TextBox(); t.Text = val; t.Location = new Point(190, top); t.Width = width;
            Controls.Add(l); Controls.Add(t);
            return t;
        }

        public SettingsForm(Settings s)
        {
            st = s;
            Text = "設定";
            ClientSize = new Size(560, 440);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Meiryo UI", 10f);
            CultureInfo c = CultureInfo.InvariantCulture;

            url = Row("共有先URL（空欄＝共有しない）", s.ShareUrl, 12, 350);
            key = Row("共有キー（合言葉）", s.ShareKey, 44, 350);
            Label g = new Label(); g.Text = "読み取り範囲（画面全体に対する %）"; g.Location = new Point(12, 84); g.AutoSize = true;
            Controls.Add(g);
            x = Row("左端 X", s.RegionX.ToString(c), 112, 80);
            y = Row("上端 Y", s.RegionY.ToString(c), 144, 80);
            w = Row("幅", s.RegionW.ToString(c), 176, 80);
            h = Row("高さ", s.RegionH.ToString(c), 208, 80);
            scale = Row("拡大倍率（1〜6）", s.Scale.ToString(), 240, 80);
            limit = Row("連続記録の制限（秒）", s.LimitSeconds.ToString(), 272, 80);
            scan = Row("自動読み取りの間隔（秒）", s.ScanSeconds.ToString(), 304, 80);

            Button prev = new Button(); prev.Text = "範囲を確認（読み取って表示）"; prev.Location = new Point(290, 112); prev.Size = new Size(250, 30);
            prev.Click += delegate { Preview(); };
            Controls.Add(prev);

            Button ok = new Button(); ok.Text = "保存"; ok.Location = new Point(360, 390); ok.Size = new Size(90, 32);
            ok.Click += delegate { if (Apply()) { DialogResult = DialogResult.OK; Close(); } };
            Button cancel = new Button(); cancel.Text = "キャンセル"; cancel.Location = new Point(458, 390); cancel.Size = new Size(90, 32);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
        }

        static bool P(TextBox t, double min, double max, out double v)
        {
            return double.TryParse(t.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= min && v <= max;
        }

        bool Apply()
        {
            double dx, dy, dw, dh, ds, dl, dn;
            if (!P(x, 0, 99, out dx) || !P(y, 0, 99, out dy) || !P(w, 1, 100, out dw) || !P(h, 1, 100, out dh) ||
                dx + dw > 100.0001 || dy + dh > 100.0001)
            {
                MessageBox.Show(this, "読み取り範囲は 0〜100 の数字で、はみ出さないように入力してください。", "入力エラー");
                return false;
            }
            if (!P(scale, 1, 6, out ds) || !P(limit, 0, 86400, out dl) || !P(scan, 1, 60, out dn))
            {
                MessageBox.Show(this, "倍率は 1〜6、制限は 0〜86400 秒、間隔は 1〜60 秒で入力してください。", "入力エラー");
                return false;
            }
            string u = url.Text.Trim();
            if (u.Length > 0 && !u.StartsWith("https://"))
            {
                MessageBox.Show(this, "共有先URLは https:// で始まるURLを入力してください。", "入力エラー");
                return false;
            }
            st.ShareUrl = u; st.ShareKey = key.Text.Trim();
            st.RegionX = dx; st.RegionY = dy; st.RegionW = dw; st.RegionH = dh;
            st.Scale = (int)ds; st.LimitSeconds = (int)dl; st.ScanSeconds = (int)dn;
            return true;
        }

        void Preview()
        {
            Settings tmp = new Settings();
            tmp.UserId = st.UserId;
            double dx, dy, dw, dh, ds, dl, dn;
            if (!P(x, 0, 99, out dx) || !P(y, 0, 99, out dy) || !P(w, 1, 100, out dw) || !P(h, 1, 100, out dh) || !P(scale, 1, 6, out ds))
            {
                MessageBox.Show(this, "数値を正しく入力してください。", "入力エラー");
                return;
            }
            dl = 0; dn = 0;
            tmp.RegionX = dx; tmp.RegionY = dy; tmp.RegionW = dw; tmp.RegionH = dh;
            Cursor = Cursors.WaitCursor;
            try
            {
                using (Bitmap b = Ocr.Capture(tmp))
                {
                    string text;
                    try { text = Ocr.ExtractId(Ocr.Read(b, (int)ds)); }
                    catch (Exception ex) { text = "(失敗) " + ex.Message; }
                    Form f = new Form();
                    f.Text = "読み取り範囲の確認"; f.StartPosition = FormStartPosition.CenterParent;
                    f.ClientSize = new Size(Math.Max(360, Math.Min(900, b.Width)), Math.Min(500, b.Height + 90));
                    PictureBox pb = new PictureBox(); pb.Image = (Image)b.Clone(); pb.SizeMode = PictureBoxSizeMode.Zoom;
                    pb.Dock = DockStyle.Top; pb.Height = Math.Min(400, b.Height + 10);
                    Label lb = new Label(); lb.Text = "読み取り結果：" + (text.Length == 0 ? "（なし）" : text);
                    lb.Dock = DockStyle.Fill; lb.Padding = new Padding(8);
                    f.Controls.Add(lb); f.Controls.Add(pb);
                    f.ShowDialog(this);
                    pb.Image.Dispose();
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "エラー"); }
            finally { Cursor = Cursors.Default; }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
