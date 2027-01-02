using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    public sealed class OpResult
    {
        public int Status;
        public string Message;

        public static OpResult Ok(string m) { OpResult r = new OpResult(); r.Status = 200; r.Message = m; return r; }
        public static OpResult Fail(int status, string m) { OpResult r = new OpResult(); r.Status = status; r.Message = m; return r; }
        public bool IsOk { get { return Status == 200; } }
    }

    // 受け付けた操作の実行。1 回の呼び出しで操作は 1 回だけ。自動で繰り返す仕組みは持たない。
    public static class Actions
    {
        const int MinGapMs = 400;

        static readonly object gate = new object();
        static readonly object opLock = new object();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long lastOpMs = -100000;

        // 0.4 秒以内の続けての操作は断る
        static bool TryBegin()
        {
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                if (now - lastOpMs < MinGapMs) return false;
                lastOpMs = now;
                return true;
            }
        }

        const string TooFast = "操作が続けて届いたので断りました。少し待ってからもう一度押してください。";

        public static OpResult Click(string id)
        {
            AppSettings s = AppSettings.Cur;
            RemoteButton b = s.FindButton(id ?? "");
            if (b == null) return OpResult.Fail(404, "そのボタンはありません。");
            if (!TryBegin()) return OpResult.Fail(429, TooFast);

            Logger.Log("ボタン: " + b.Name);
            OpResult res;
            lock (opLock)
            {
                if (b.Kind == RemoteButton.KindUrl) res = OpenUrl(b);
                else if (b.Kind == RemoteButton.KindKey) res = SendKey(b);
                else res = ClickButton(b);
            }
            if (!res.IsOk)
            {
                Logger.Log("実行できませんでした: " + res.Message);
                return res;
            }
            if (b.StartsWatch)
            {
                string err = BattleWatcher.Start(b.Name);
                if (err != null) Logger.Log(err);
            }
            // 操作ページへ戻る前の待ち時間（URL を開くだけのボタンは待たない）
            if (b.Kind != RemoteButton.KindUrl && s.DelayMs > 0) Thread.Sleep(s.DelayMs);
            return res;
        }

        static OpResult OpenUrl(RemoteButton b)
        {
            Uri u;
            if (!Uri.TryCreate(b.Url ?? "", UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                return OpResult.Fail(409, "URL が正しくありません（http:// か https:// で始まる URL を指定してください）。");
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(u.AbsoluteUri);
                psi.UseShellExecute = true; // 既定のブラウザで開く
                Process.Start(psi);
                return OpResult.Ok("URL を開きました。");
            }
            catch (Exception ex)
            {
                return OpResult.Fail(500, "URL を開けませんでした（" + ex.GetType().Name + "）。");
            }
        }

        static OpResult SendKey(RemoteButton b)
        {
            Keys k;
            if (!Enum.TryParse<Keys>(b.Key ?? "", true, out k) || k == Keys.None)
                return OpResult.Fail(409, "キーの指定が正しくありません。");
            ChromeLink.RefreshArea();
            IntPtr w = ChromeLink.TargetWindow();
            if (w == IntPtr.Zero) return OpResult.Fail(409, "操作するウィンドウが見つかりません。Chrome を開いてください。");
            Native.PressKeyOnce(w, (byte)((int)k & 0xFF));
            return OpResult.Ok("キーを送りました。");
        }

        static OpResult ClickButton(RemoteButton b)
        {
            if (!b.HasPosition) return OpResult.Fail(409, "このボタンの位置が未設定です。PC の設定画面で「位置を指定」してください。");
            return ClickRatio(b.Rx, b.Ry);
        }

        // ゲーム画面範囲に対する割合（0〜10000）の位置を 1 回クリックする
        static OpResult ClickRatio(int rx, int ry)
        {
            ChromeLink.RefreshArea();
            Rectangle a = AppSettings.Cur.GetArea();
            if (!AppSettings.AreaValid(a))
                return OpResult.Fail(409, "ゲーム画面の範囲が未設定です。PC の設定画面で「Chromeに合わせる」を押してください。");
            Point p = AppSettings.PointFromRatio(a, rx, ry);
            IntPtr w = ChromeLink.TargetWindow();
            Native.ClickOnce(w, p.X, p.Y);
            return OpResult.Ok("クリックしました。");
        }

        // 画面タップ。x, y は 0〜1 の相対座標。
        public static OpResult Tap(string xs, string ys)
        {
            double x, y;
            if (!double.TryParse(xs ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !double.TryParse(ys ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || double.IsNaN(x) || double.IsNaN(y) || x < 0 || x > 1 || y < 0 || y > 1)
                return OpResult.Fail(400, "位置の指定が正しくありません。");
            if (!TryBegin()) return OpResult.Fail(429, TooFast);

            int rx = (int)Math.Round(x * 10000), ry = (int)Math.Round(y * 10000);
            Logger.Log("画面タップ: 横 " + (rx / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "% 縦 " + (ry / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%");
            OpResult res;
            lock (opLock) { res = ClickRatio(rx, ry); }
            if (!res.IsOk) Logger.Log("実行できませんでした: " + res.Message);
            return res;
        }

        public static OpResult WatchStart()
        {
            if (!TryBegin()) return OpResult.Fail(429, TooFast);
            Logger.Log("操作: 終了通知の監視を開始");
            string err = BattleWatcher.Start("手動");
            if (err != null) { Logger.Log(err); return OpResult.Fail(409, err); }
            return OpResult.Ok("監視を開始しました。");
        }

        public static OpResult WatchCancel()
        {
            Logger.Log("操作: 終了通知の監視をキャンセル");
            BattleWatcher.Cancel();
            return OpResult.Ok("監視をキャンセルしました。");
        }
    }
}
