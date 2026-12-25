using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    public class MainForm : Form
    {
        readonly AppSettings st;
        readonly LocalStore store;

        TextBox txtId;
        Button btnRead, btnApply, btnSearch, btnKicked, btnEnd, btnSettings;
        CheckBox chkAuto;
        Label lblStatus, lblPending;
        Label lblMyGames, lblMyKicks, lblMyRate;
        Label lblAllGames, lblAllKicks, lblAllRate;
        System.Windows.Forms.Timer autoTimer, flushTimer;

        // --- 試合の状態 ---
        bool matchActive;
        string matchId = "";
        string matchKey = "";
        string matchRaw;          // OCR が最初に読んだ生の ID（手動修正の対応づけ用）
        bool matchHandled;        // この試合をすでに記録した（二重カウント防止）
        bool seenByOcr;           // OCR で確認できた試合か
        int missCount;            // ID が読めなかった連続回数
        string pendingKey = "";   // 別 ID を連続で読んだときの候補
        string pendingId = "";
        int pendingCount;
        readonly Dictionary<string, string> alias = new Dictionary<string, string>();

        bool ocrBusy;
        bool flushing;
        int statsTicket;

        public MainForm()
        {
            st = AppSettings.Load();
            store = new LocalStore(AppSettings.DataDir);
            BuildUi();
            autoTimer = new System.Windows.Forms.Timer();
            autoTimer.Tick += delegate { if (chkAuto.Checked) ReadOnce(); };
            ApplyTimerSettings();
            flushTimer = new System.Windows.Forms.Timer();
            flushTimer.Interval = 60000;
            flushTimer.Tick += delegate { FlushPending(); };
            flushTimer.Start();
            UpdateButtons();
            UpdatePending();
            SetStatus("待機中（マッチング画面で「画面から読み取り」を押すか、自動読み取りをオンにしてください）");
            this.Shown += delegate { FlushPending(); };
        }

        void BuildUi()
        {
            this.SuspendLayout();
            this.Text = "鉄拳8 死体蹴り率記録";
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = SystemFonts.MessageBoxFont;

            lblStatus = Ui.MkLabel("", 12, 10, 436, 44);
            lblStatus.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);

            GroupBox gId = new GroupBox();
            gId.Text = "対戦相手のID";
            gId.SetBounds(12, 58, 436, 104);
            txtId = new TextBox();
            txtId.SetBounds(12, 24, 412, 23);
            txtId.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyManualId(); }
            };
            btnRead = new Button();
            btnRead.Text = "画面から読み取り";
            btnRead.SetBounds(12, 58, 130, 34);
            btnRead.Click += delegate { ReadOnce(); };
            btnApply = new Button();
            btnApply.Text = "IDを修正して確定";
            btnApply.SetBounds(148, 58, 150, 34);
            btnApply.Click += delegate { ApplyManualId(); };
            btnSearch = new Button();
            btnSearch.Text = "検索のみ";
            btnSearch.SetBounds(304, 58, 120, 34);
            btnSearch.Click += delegate { RefreshStats(txtId.Text); };
            gId.Controls.AddRange(new Control[] { txtId, btnRead, btnApply, btnSearch });

            chkAuto = new CheckBox();
            chkAuto.Text = "自動で読み取る（設定の間隔ごと）";
            chkAuto.SetBounds(16, 168, 300, 22);
            chkAuto.Checked = st.AutoRead;
            chkAuto.CheckedChanged += delegate { st.AutoRead = chkAuto.Checked; st.Save(); };

            GroupBox gMy = new GroupBox();
            gMy.Text = "自分の記録";
            gMy.SetBounds(12, 196, 214, 96);
            lblMyGames = Ui.MkLabel("", 12, 22, 190, 20);
            lblMyKicks = Ui.MkLabel("", 12, 44, 190, 20);
            lblMyRate = Ui.MkLabel("", 12, 66, 190, 20);
            gMy.Controls.AddRange(new Control[] { lblMyGames, lblMyKicks, lblMyRate });

            GroupBox gAll = new GroupBox();
            gAll.Text = "全体の記録（みんなの合計）";
            gAll.SetBounds(234, 196, 214, 96);
            lblAllGames = Ui.MkLabel("", 12, 22, 190, 20);
            lblAllKicks = Ui.MkLabel("", 12, 44, 190, 20);
            lblAllRate = Ui.MkLabel("", 12, 66, 190, 20);
            gAll.Controls.AddRange(new Control[] { lblAllGames, lblAllKicks, lblAllRate });
            ClearStats();

            btnKicked = new Button();
            btnKicked.Text = "死体蹴りされた";
            btnKicked.Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 16f, FontStyle.Bold);
            btnKicked.SetBounds(12, 302, 436, 64);
            btnKicked.Click += delegate { OnKicked(); };

            btnEnd = new Button();
            btnEnd.Text = "試合を終了する";
            btnEnd.SetBounds(12, 376, 214, 34);
            btnEnd.Click += delegate { EndMatch("手動で終了しました"); };
            btnSettings = new Button();
            btnSettings.Text = "設定";
            btnSettings.SetBounds(234, 376, 214, 34);
            btnSettings.Click += delegate { OpenSettings(); };

            lblPending = Ui.MkLabel("", 12, 418, 436, 20);
            Label note = Ui.MkLabel("死体蹴りされなかった場合は、ボタンを押さなくて大丈夫です。試合が終わったとき（次のマッチング開始や相手IDの変化）に、自動で「されなかった」を1回記録します。", 12, 442, 436, 60);
            note.ForeColor = Color.DimGray;

            this.Controls.AddRange(new Control[] { lblStatus, gId, chkAuto, gMy, gAll, btnKicked, btnEnd, btnSettings, lblPending, note });
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(460, 510);
            this.ResumeLayout(false);
        }

        // ------------------------------------------------------------
        // 画面表示まわり
        // ------------------------------------------------------------

        void SafeInvoke(Action a)
        {
            try
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke(a);
            }
            catch (InvalidOperationException)
            {
            }
        }

        void SetStatus(string s)
        {
            lblStatus.Text = s;
        }

        void UpdateButtons()
        {
            btnKicked.Enabled = matchActive && !matchHandled;
            btnEnd.Enabled = matchActive;
            btnRead.Enabled = !ocrBusy;
        }

        void UpdatePending()
        {
            int n = store.UnsentCount();
            if (st.ShareUrl.Trim().Length == 0) lblPending.Text = "共有先: 未設定（このパソコンだけに記録しています）";
            else if (n == 0) lblPending.Text = "共有先: 送信済み";
            else lblPending.Text = "共有先: 未送信 " + n + " 件（あとで自動的に再送します）";
        }

        void ApplyTimerSettings()
        {
            autoTimer.Stop();
            autoTimer.Interval = Math.Max(1, st.AutoIntervalSec) * 1000;
            autoTimer.Start();
        }

        void ClearStats()
        {
            lblMyGames.Text = "対戦数: -";
            lblMyKicks.Text = "死体蹴り: -";
            lblMyRate.Text = "死体蹴り率: -";
            lblAllGames.Text = "対戦数: -";
            lblAllKicks.Text = "死体蹴り: -";
            lblAllRate.Text = "死体蹴り率: -";
        }

        static void SetCounts(Label a, Label b, Label c, int games, int kicks)
        {
            a.Text = "対戦数: " + games;
            b.Text = "死体蹴り: " + kicks + " 回";
            c.Text = "死体蹴り率: " + Norm.Rate(games, kicks);
        }

        void RefreshStats(string id)
        {
            string shown = Norm.Id(id);
            int ticket = ++statsTicket;
            if (shown.Length == 0) { ClearStats(); return; }

            int g, k;
            store.Stats(shown, out g, out k);
            SetCounts(lblMyGames, lblMyKicks, lblMyRate, g, k);

            string url = st.ShareUrl.Trim();
            string key = st.ShareKey.Trim();
            if (url.Length == 0)
            {
                lblAllGames.Text = "共有先が未設定です";
                lblAllKicks.Text = "";
                lblAllRate.Text = "";
                return;
            }
            lblAllGames.Text = "取得中...";
            lblAllKicks.Text = "";
            lblAllRate.Text = "";
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                int ag, ak;
                string err;
                bool ok = Sharer.Summary(url, key, shown, out ag, out ak, out err);
                SafeInvoke(delegate
                {
                    if (ticket != statsTicket) return;
                    if (ok) SetCounts(lblAllGames, lblAllKicks, lblAllRate, ag, ak);
                    else
                    {
                        lblAllGames.Text = "取得できません";
                        lblAllKicks.Text = err ?? "";
                        lblAllRate.Text = "";
                    }
                });
            });
        }

        // ------------------------------------------------------------
        // OCR
        // ------------------------------------------------------------

        void ReadOnce()
        {
            if (ocrBusy) return;
            ocrBusy = true;
            UpdateButtons();
            AppSettings snap = new AppSettings();
            snap.RegionX = st.RegionX;
            snap.RegionY = st.RegionY;
            snap.RegionW = st.RegionW;
            snap.RegionH = st.RegionH;
            Thread t = new Thread(delegate()
            {
                string text = null;
                string err = null;
                try
                {
                    using (Bitmap bmp = OcrReader.Capture(snap))
                    {
                        text = OcrReader.Recognize(bmp, out err);
                    }
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
                SafeInvoke(delegate { OnOcrDone(text, err); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnOcrDone(string text, string err)
        {
            ocrBusy = false;
            UpdateButtons();
            if (err != null)
            {
                SetStatus("読み取りに失敗しました: " + err);
                return;
            }
            Observe(OcrReader.ExtractId(text));
        }

        // ------------------------------------------------------------
        // 試合の開始・終了の判定
        // ------------------------------------------------------------

        /// <summary>OCR で読めた ID（読めなければ空文字）を受け取り、試合の開始・終了を判断する。</summary>
        void Observe(string raw)
        {
            if (raw.Length == 0)
            {
                pendingCount = 0;
                pendingKey = "";
                if (matchActive && seenByOcr)
                {
                    missCount++;
                    if (missCount >= 2)
                    {
                        EndMatch("相手IDが読み取れなくなったため、試合が終わったと判断しました");
                        return;
                    }
                }
                if (!matchActive) SetStatus("相手IDが見つかりません（待機中）");
                return;
            }

            missCount = 0;
            string id = raw;
            string a;
            if (alias.TryGetValue(Norm.Key(raw), out a)) id = a; // 手動で直した ID に読み替え
            string key = Norm.Key(id);

            if (!matchActive)
            {
                StartMatch(id, raw, true);
                return;
            }

            if (key == matchKey)
            {
                seenByOcr = true;
                pendingCount = 0;
                pendingKey = "";
                return;
            }

            // 別の ID。誤読を避けるため、2回続けて同じ別 ID を読んだら次の試合とみなす
            if (key == pendingKey) pendingCount++;
            else
            {
                pendingKey = key;
                pendingId = id;
                pendingCount = 1;
            }
            if (pendingCount >= 2)
            {
                string nextId = pendingId;
                EndMatch("相手IDが変わったため、前の試合が終わったと判断しました");
                StartMatch(nextId, raw, true);
            }
        }

        void StartMatch(string id, string raw, bool byOcr)
        {
            matchActive = true;
            matchId = Norm.Id(id);
            matchKey = Norm.Key(id);
            matchRaw = raw;
            matchHandled = false;
            seenByOcr = byOcr;
            missCount = 0;
            pendingCount = 0;
            pendingKey = "";
            txtId.Text = matchId;
            SetStatus("対戦中: " + matchId);
            UpdateButtons();
            RefreshStats(matchId);
        }

        /// <summary>試合を終える。「死体蹴りされた」を押していなければ「されなかった」を1回記録する。</summary>
        void EndMatch(string reason)
        {
            if (!matchActive) return;
            string id = matchId;
            bool handled = matchHandled;
            matchActive = false;
            matchHandled = false;
            matchId = "";
            matchKey = "";
            matchRaw = null;
            seenByOcr = false;
            missCount = 0;
            pendingCount = 0;
            pendingKey = "";

            string msg;
            if (handled)
            {
                msg = id + " との試合を終了しました（記録済み）";
            }
            else
            {
                bool ok = AddRecord(id, false);
                msg = ok
                    ? id + " との試合を終了し、「死体蹴りされなかった」を記録しました"
                    : id + " との試合を終了しました（同じ相手への記録が続いたため、記録しませんでした）";
            }
            SetStatus(msg + "\r\n（" + reason + "）");
            UpdateButtons();
            RefreshStats(id);
        }

        void OnKicked()
        {
            if (!matchActive)
            {
                MessageBox.Show(this, "対戦中の相手がいません。先に相手のIDを読み取ってください。", "死体蹴りされた");
                return;
            }
            if (matchHandled) return;
            matchHandled = true; // 記録が制限で弾かれた場合も、終了時に重ねて数えない
            bool ok = AddRecord(matchId, true);
            if (ok) SetStatus("対戦中: " + matchId + "\r\n「死体蹴りされた」を記録しました");
            else SetStatus("対戦中: " + matchId + "\r\n同じ相手への記録が続いたため、記録しませんでした");
            UpdateButtons();
            RefreshStats(matchId);
        }

        /// <summary>手入力で ID を修正・確定する。対戦中なら相手を差し替え、対戦中でなければその相手との試合を開始する。</summary>
        void ApplyManualId()
        {
            string id = Norm.Id(txtId.Text);
            if (id.Length == 0) return;
            if (matchActive)
            {
                matchId = id;
                matchKey = Norm.Key(id);
                // 以後、OCR が同じ誤読をしても同じ試合として扱う
                if (matchRaw != null && Norm.Key(matchRaw) != matchKey) alias[Norm.Key(matchRaw)] = id;
                pendingCount = 0;
                pendingKey = "";
                SetStatus("対戦中: " + matchId + "（IDを修正しました）");
                RefreshStats(matchId);
            }
            else
            {
                StartMatch(id, null, false);
            }
        }

        bool AddRecord(string id, bool kicked)
        {
            Rec r;
            bool ok = store.TryAdd(id, kicked, st.CooldownSec, out r);
            UpdatePending();
            if (ok) FlushPending();
            return ok;
        }

        // ------------------------------------------------------------
        // 共有先への送信
        // ------------------------------------------------------------

        void FlushPending()
        {
            if (flushing) return;
            string url = st.ShareUrl.Trim();
            if (url.Length == 0) { UpdatePending(); return; }
            string key = st.ShareKey.Trim();
            string client = st.ClientId;
            flushing = true;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    foreach (Rec r in store.GetUnsent())
                    {
                        string err;
                        if (!Sharer.Send(url, key, client, r, out err)) break;
                        store.MarkSent(r.Rid);
                    }
                }
                finally
                {
                    SafeInvoke(delegate
                    {
                        flushing = false;
                        UpdatePending();
                        if (matchActive) RefreshStats(matchId);
                    });
                }
            });
        }

        void OpenSettings()
        {
            using (SettingsForm f = new SettingsForm(st))
            {
                f.ShowDialog(this);
            }
            ApplyTimerSettings();
            UpdatePending();
            FlushPending();
            RefreshStats(txtId.Text);
        }
    }
}
