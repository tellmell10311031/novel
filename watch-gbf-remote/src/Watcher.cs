using System;
using System.Drawing;
using System.Threading;

namespace GbfRemote
{
    // 戦闘終了の監視。通知を送るためだけに使う。検知してもクリックなどの操作は一切しない。
    //  - 開始は「フルオート」ボタン、または「終了通知の監視を開始」を押したときだけ
    //  - 開始から 10 秒は判定しない / 4 秒ごとに確認 / 2 回続けて一致したら通知 1 回で自動停止
    //  - 30 分たっても検知できなければ、通知せずに停止
    public class Watcher
    {
        public const int IntervalMs = 4000;
        public const int GraceSeconds = 10;
        public const int TimeoutSeconds = 30 * 60;

        private readonly Settings settings;
        private readonly Notifier notifier;
        private readonly object sync = new object();
        private int generation;
        private bool running;
        private DateTime startedUtc;

        public Action<string> Log;

        public Watcher(Settings settings, Notifier notifier)
        {
            this.settings = settings;
            this.notifier = notifier;
        }

        private void Say(string text)
        {
            Action<string> log = Log;
            if (log != null) log(text);
        }

        public bool Running
        {
            get { lock (sync) { return running; } }
        }

        public int RemainingSeconds
        {
            get
            {
                lock (sync)
                {
                    if (!running) return 0;
                    int left = TimeoutSeconds - (int)(DateTime.UtcNow - startedUtc).TotalSeconds;
                    return Math.Max(0, left);
                }
            }
        }

        // 開始できなければ理由の文を返す。成功なら null。
        public string Start()
        {
            Rectangle r;
            Point p;
            Color c;
            int tol;
            if (!settings.GetRect(out r)) return "ゲーム画面の範囲が未指定です。";
            if (!settings.GetMark(out p, out c, out tol)) return "戦闘終了画面の目印が未登録です。";
            if (!r.Contains(p)) return "目印がゲーム画面の範囲の外にあります。登録し直してください。";

            int myGen;
            lock (sync)
            {
                generation++;
                myGen = generation;
                running = true;
                startedUtc = DateTime.UtcNow;
            }
            Thread t = new Thread(delegate () { Loop(myGen); });
            t.IsBackground = true;
            t.Start();
            return null;
        }

        public void Cancel()
        {
            bool was;
            lock (sync)
            {
                was = running;
                running = false;
                generation++;
            }
            if (was) Say("終了通知の監視をキャンセルしました。");
        }

        private bool Alive(int myGen)
        {
            lock (sync)
            {
                return running && generation == myGen;
            }
        }

        private bool Finish(int myGen)
        {
            lock (sync)
            {
                if (!running || generation != myGen) return false;
                running = false;
                generation++;
                return true;
            }
        }

        // 現在の画面で目印の色が一致するか。report があれば現在の色も返す。
        public bool CheckNow(out Color current, out bool inRange)
        {
            current = Color.Black;
            inRange = false;
            Rectangle r;
            Point p;
            Color c;
            int tol;
            if (!settings.GetRect(out r) || !settings.GetMark(out p, out c, out tol)) return false;
            if (!r.Contains(p)) return false;
            inRange = true;
            using (Bitmap bmp = Native.Capture(r))
            {
                current = bmp.GetPixel(p.X - r.X, p.Y - r.Y);
            }
            return Matches(current, c, tol);
        }

        public static bool Matches(Color a, Color b, int tol)
        {
            return Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
        }

        private void Loop(int myGen)
        {
            int consecutive = 0;
            while (Alive(myGen))
            {
                double elapsed;
                lock (sync)
                {
                    elapsed = (DateTime.UtcNow - startedUtc).TotalSeconds;
                }
                if (elapsed >= TimeoutSeconds)
                {
                    if (Finish(myGen)) Say("30分たっても戦闘終了を検知できなかったため、監視を止めました（通知は送っていません）。");
                    return;
                }
                if (elapsed >= GraceSeconds)
                {
                    bool match = false;
                    try
                    {
                        Color cur;
                        bool inRange;
                        match = CheckNow(out cur, out inRange);
                    }
                    catch (Exception)
                    {
                        match = false;
                    }
                    if (match) consecutive++;
                    else consecutive = 0;

                    if (consecutive >= 2)
                    {
                        if (Finish(myGen))
                        {
                            Say("戦闘終了を検知しました。通知を送ります。");
                            if (notifier.Send("グラブル", "グラブル：戦闘が終わりました"))
                            {
                                Say("通知を送りました。監視を終了しました。");
                            }
                        }
                        return;
                    }
                }
                // 4 秒待つ（キャンセルにすぐ反応できるよう短く区切る）
                for (int i = 0; i < IntervalMs / 200 && Alive(myGen); i++)
                {
                    Thread.Sleep(200);
                }
            }
        }
    }
}
