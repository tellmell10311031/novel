using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // ntfy への通知。通知トピック名は合言葉と同じ扱いで、ログやエラー文には出さない。
    public static class Notifier
    {
        public const string Title = "グラブル";
        public const string BattleEndMessage = "グラブル：戦闘が終わりました";
        public const string TestMessage = "グラブル：テスト通知です";

        static string EncodeHeader(string s)
        {
            // HTTP ヘッダーに日本語を入れるための RFC 2047 形式
            return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";
        }

        // 失敗しても再送は最大 2 回まで（合計 3 回）。無限リトライはしない。
        public static bool Send(string title, string message)
        {
            string topic = AppSettings.Cur.Topic;
            if (string.IsNullOrEmpty(topic))
            {
                Logger.Log("通知を送れませんでした（通知トピック名が未設定です）。");
                return false;
            }
            try
            {
                ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072; // TLS 1.2
            }
            catch (Exception) { }

            const int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                string reason;
                if (TrySend(topic, title, message, out reason)) return true;
                if (attempt < maxAttempts)
                {
                    Logger.Log("通知の送信に失敗しました（" + reason + "）。2 秒後に再送します（" + attempt + "/" + (maxAttempts - 1) + "）。");
                    Thread.Sleep(2000);
                }
                else
                {
                    Logger.Log("通知の送信に失敗しました（" + reason + "）。再送の上限に達したので、あきらめます。");
                }
            }
            return false;
        }

        static bool TrySend(string topic, string title, string message, out string reason)
        {
            reason = "";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://ntfy.sh/" + Uri.EscapeDataString(topic));
                req.Method = "POST";
                req.Timeout = 15000;
                req.UserAgent = "GbfRemote";
                req.ContentType = "text/plain; charset=utf-8";
                req.Headers["Title"] = EncodeHeader(title);
                byte[] body = Encoding.UTF8.GetBytes(message);
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) { s.Write(body, 0, body.Length); }
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse()) { }
                return true;
            }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                // ex.Message は使わない（宛先の情報が入る可能性があるため）
                reason = r != null ? "HTTP " + (int)r.StatusCode : "通信エラー: " + ex.Status;
                return false;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name;
                return false;
            }
        }
    }

    // 戦闘終了の監視。検知して通知するだけで、検知後にクリックなどの操作は一切しない。
    public static class BattleWatcher
    {
        const int IntervalMs = 4000;     // 3〜5 秒間隔
        const int IgnoreFirstSec = 10;   // 開始直後は判定しない
        const int TimeoutSec = 1800;     // 30 分
        const int NeedHits = 2;          // 2 回連続で一致したときだけ通知

        sealed class Session
        {
            public volatile bool Cancelled;
            public readonly ManualResetEvent Wake = new ManualResetEvent(false);
            public readonly Stopwatch Clock = Stopwatch.StartNew();
        }

        static readonly object gate = new object();
        static Session current;

        public static bool IsRunning
        {
            get { lock (gate) { return current != null; } }
        }

        public static int RemainingSeconds
        {
            get
            {
                lock (gate)
                {
                    if (current == null) return 0;
                    int left = TimeoutSec - (int)current.Clock.Elapsed.TotalSeconds;
                    return left < 0 ? 0 : left;
                }
            }
        }

        public static string RemainingText()
        {
            int s = RemainingSeconds;
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        // 開始。目印が未登録なら開始せず、理由を返す（成功時は null）。
        public static string Start(string reason)
        {
            if (!AppSettings.Cur.MarkSet)
                return "戦闘終了画面の目印が未登録です。設定画面で「目印を登録」をしてください。";
            Session s = new Session();
            lock (gate)
            {
                if (current != null) { current.Cancelled = true; current.Wake.Set(); }
                current = s;
            }
            Logger.Log("終了通知の監視を開始しました（" + reason + "）。");
            AppEvents.RaiseChanged();
            Thread t = new Thread(delegate() { Run(s); });
            t.IsBackground = true;
            t.Start();
            return null;
        }

        public static bool Cancel()
        {
            lock (gate)
            {
                if (current == null) return false;
                current.Cancelled = true;
                current.Wake.Set();
                current = null;
            }
            Logger.Log("終了通知の監視をキャンセルしました。");
            AppEvents.RaiseChanged();
            return true;
        }

        static void Finish(Session s)
        {
            lock (gate) { if (current == s) current = null; }
            AppEvents.RaiseChanged();
        }

        // 現在の画面で、登録した目印の色を調べる。調べられたら true。
        public static bool Probe(out Color now, out int diff)
        {
            now = Color.Empty;
            diff = 255;
            AppSettings s = AppSettings.Cur;
            if (!s.MarkSet) return false;
            ChromeLink.RefreshArea();
            Rectangle a = s.GetArea();
            if (!AppSettings.AreaValid(a)) return false;
            Point p = AppSettings.PointFromRatio(a, s.MarkRx, s.MarkRy);
            try { now = Native.GetPixel(p.X, p.Y); }
            catch (Exception) { return false; }
            diff = Math.Max(Math.Abs(now.R - s.MarkR), Math.Max(Math.Abs(now.G - s.MarkG), Math.Abs(now.B - s.MarkB)));
            return true;
        }

        static void Run(Session s)
        {
            try
            {
                int hits = 0;
                while (!s.Cancelled)
                {
                    if (s.Wake.WaitOne(IntervalMs)) break; // キャンセルされた
                    double elapsed = s.Clock.Elapsed.TotalSeconds;
                    if (elapsed >= TimeoutSec)
                    {
                        Logger.Log("30 分たっても戦闘終了を検知できなかったので、監視を止めました（通知は送っていません）。");
                        Finish(s);
                        return;
                    }
                    if (elapsed < IgnoreFirstSec) continue;

                    Color now; int diff;
                    bool ok = Probe(out now, out diff);
                    if (ok && diff <= AppSettings.Cur.Tolerance) hits++; else hits = 0;
                    if (hits >= NeedHits)
                    {
                        if (s.Cancelled) break;
                        Logger.Log("戦闘終了を検知しました。通知を送ります。");
                        bool sent = Notifier.Send(Notifier.Title, Notifier.BattleEndMessage);
                        Logger.Log(sent ? "通知を送りました。監視を止めます。" : "通知を送れませんでした。監視を止めます。");
                        Finish(s);
                        return;
                    }
                }
                // キャンセル時は Cancel() 側で current を外している
                Finish(s);
            }
            catch (Exception ex)
            {
                Logger.Log("監視中にエラーが起きたので止めました（" + ex.GetType().Name + "）。");
                Finish(s);
            }
        }
    }
}
