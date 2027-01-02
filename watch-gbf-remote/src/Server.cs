using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // 簡易 HTTP サーバー（TcpListener 製。管理者権限は不要）。
    // 1 回のリクエストで操作は 1 回だけ。0.4 秒以内に続けて届いた操作は断る。
    // 自動で繰り返す仕組みはない。
    public class Server
    {
        private const int MinActionGapMs = 400;

        private readonly Settings settings;
        private readonly Watcher watcher;
        private TcpListener listener;
        private volatile bool stopped;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long lastActionMs = -100000;
        private readonly object actionLock = new object();

        public Action<string> Log;

        private class Resp
        {
            public int Code = 200;
            public string ContentType = "text/plain; charset=utf-8";
            public byte[] Body = new byte[0];
            public string Location;
        }

        public Server(Settings settings, Watcher watcher)
        {
            this.settings = settings;
            this.watcher = watcher;
        }

        private void Say(string text)
        {
            Action<string> log = Log;
            if (log != null) log(text);
        }

        // 失敗したら理由の文を返す。成功なら null。
        public string Start()
        {
            try
            {
                listener = new TcpListener(IPAddress.Any, settings.Port);
                listener.Start();
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
            return null;
        }

        public void Stop()
        {
            stopped = true;
            try
            {
                if (listener != null) listener.Stop();
            }
            catch (Exception)
            {
            }
        }

        private void AcceptLoop()
        {
            while (!stopped)
            {
                try
                {
                    TcpClient c = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate (object o) { Handle(c); });
                }
                catch (Exception)
                {
                    if (stopped) return;
                }
            }
        }

        // ---- 接続元の確認 ----

        private bool IsAllowed(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 127) return true;
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true; // Tailscale 100.64.0.0/10
            if (IsOwnAddress(ip)) return true;
            bool allowLan;
            lock (settings.Sync)
            {
                allowLan = settings.AllowLan;
            }
            if (allowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 169 && b[1] == 254) return true;
            }
            return false;
        }

        private static bool IsOwnAddress(IPAddress ip)
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.Equals(ip)) return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        // ---- リクエストの読み取り ----

        private void Handle(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 5000;
                    c.SendTimeout = 5000;
                    IPEndPoint remote = (IPEndPoint)c.Client.RemoteEndPoint;
                    if (!IsAllowed(remote.Address))
                    {
                        Say("許可されていない接続元からのアクセスを断りました。");
                        return;
                    }
                    NetworkStream ns = c.GetStream();
                    string head = ReadHead(ns);
                    if (head == null) return;

                    string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    string[] first = lines[0].Split(' ');
                    if (first.Length < 2) return;
                    string method = first[0].ToUpperInvariant();
                    string target = first[1];

                    Dictionary<string, string> headers = new Dictionary<string, string>();
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int colon = lines[i].IndexOf(':');
                        if (colon > 0)
                        {
                            headers[lines[i].Substring(0, colon).Trim().ToLowerInvariant()] = lines[i].Substring(colon + 1).Trim();
                        }
                    }

                    string path = target;
                    string query = "";
                    int qm = target.IndexOf('?');
                    if (qm >= 0)
                    {
                        path = target.Substring(0, qm);
                        query = target.Substring(qm + 1);
                    }
                    Dictionary<string, string> q = ParseQuery(query);

                    Resp resp;
                    try
                    {
                        resp = Route(method, path, q, headers);
                    }
                    catch (Exception ex)
                    {
                        resp = Text(500, "内部エラー: " + ex.GetType().Name);
                    }
                    WriteResponse(ns, resp);
                }
            }
            catch (Exception)
            {
                // 切断などは無視
            }
        }

        private static string ReadHead(NetworkStream ns)
        {
            byte[] buf = new byte[16384];
            int len = 0;
            while (len < buf.Length)
            {
                int n = ns.Read(buf, len, buf.Length - len);
                if (n <= 0) return null;
                len += n;
                string s = Encoding.ASCII.GetString(buf, 0, len);
                int end = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end >= 0)
                {
                    // 本文は使わないが、読み捨てて接続を正しく閉じる
                    int bodyHave = len - (end + 4);
                    int contentLength = 0;
                    foreach (string line in s.Substring(0, end).Split(new string[] { "\r\n" }, StringSplitOptions.None))
                    {
                        if (line.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase))
                        {
                            int.TryParse(line.Substring(15).Trim(), out contentLength);
                        }
                    }
                    int remain = Math.Min(contentLength, 65536) - bodyHave;
                    byte[] sink = new byte[1024];
                    while (remain > 0)
                    {
                        int m = ns.Read(sink, 0, Math.Min(sink.Length, remain));
                        if (m <= 0) break;
                        remain -= m;
                    }
                    return s.Substring(0, end);
                }
            }
            return null;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string part in query.Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = eq >= 0 ? part.Substring(0, eq) : part;
                string v = eq >= 0 ? part.Substring(eq + 1) : "";
                try
                {
                    d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                }
                catch (Exception)
                {
                }
            }
            return d;
        }

        private static void WriteResponse(NetworkStream ns, Resp r)
        {
            string status;
            switch (r.Code)
            {
                case 200: status = "OK"; break;
                case 303: status = "See Other"; break;
                case 400: status = "Bad Request"; break;
                case 401: status = "Unauthorized"; break;
                case 404: status = "Not Found"; break;
                case 405: status = "Method Not Allowed"; break;
                case 409: status = "Conflict"; break;
                case 429: status = "Too Many Requests"; break;
                default: status = "Error"; break;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(r.Code).Append(' ').Append(status).Append("\r\n");
            sb.Append("Content-Type: ").Append(r.ContentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(r.Body.Length).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Referrer-Policy: no-referrer\r\n");
            if (r.Location != null) sb.Append("Location: ").Append(r.Location).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(head, 0, head.Length);
            if (r.Body.Length > 0) ns.Write(r.Body, 0, r.Body.Length);
            ns.Flush();
        }

        private static Resp Text(int code, string text)
        {
            Resp r = new Resp();
            r.Code = code;
            r.Body = Encoding.UTF8.GetBytes(text);
            return r;
        }

        // ---- 認証 ----

        private static bool SameText(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private bool TokenOk(Dictionary<string, string> q, Dictionary<string, string> headers)
        {
            string expected;
            lock (settings.Sync)
            {
                expected = settings.Token;
            }
            string given;
            if (q.TryGetValue("token", out given) && SameText(given, expected)) return true;
            if (headers.TryGetValue("x-token", out given) && SameText(given, expected)) return true;
            if (headers.TryGetValue("authorization", out given) && given.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                if (SameText(given.Substring(7).Trim(), expected)) return true;
            }
            return false;
        }

        // ---- ルーティング ----

        private Resp Route(string method, string path, Dictionary<string, string> q, Dictionary<string, string> headers)
        {
            if (!TokenOk(q, headers))
            {
                Say("合言葉が違うリクエストを断りました。");
                return Text(401, "合言葉が違います。");
            }

            string token;
            lock (settings.Sync)
            {
                token = settings.Token;
            }

            Resp r;
            switch (path)
            {
                case "/ping":
                    return Text(200, "ok");

                case "/view":
                    r = new Resp();
                    r.ContentType = "text/html; charset=utf-8";
                    r.Body = Encoding.UTF8.GetBytes(BuildViewPage(token));
                    return r;

                case "/screenshot":
                    return Screenshot();

                case "/click":
                    if (method != "POST") return Text(405, "POST で呼び出してください。");
                    r = DoClick(q);
                    break;

                case "/tap":
                    if (method != "POST") return Text(405, "POST で呼び出してください。");
                    r = DoTap(q);
                    break;

                case "/watch/start":
                    if (method != "POST") return Text(405, "POST で呼び出してください。");
                    r = DoWatchStart();
                    break;

                case "/watch/cancel":
                    if (method != "POST") return Text(405, "POST で呼び出してください。");
                    watcher.Cancel();
                    r = Text(200, "監視をキャンセルしました。");
                    break;

                default:
                    return Text(404, "見つかりません。");
            }

            // 操作ページ（/view）のボタンから呼ばれたときは、ページに戻す
            if (r.Code == 200 && q.ContainsKey("redirect"))
            {
                // ボタン押下直後のロード画面を撮らないよう、設定した時間だけ画面取得を待つ
                if (path == "/click")
                {
                    int delayMs;
                    lock (settings.Sync) { delayMs = settings.ClickDelayMs; }
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }

                Resp back = new Resp();
                back.Code = 303;
                back.Location = "/view?token=" + Uri.EscapeDataString(token);
                return back;
            }
            return r;
        }

        private Resp Screenshot()
        {
            Rectangle rect;
            if (!settings.GetRect(out rect)) return Text(409, "ゲーム画面の範囲が未指定です。PC の設定画面で指定してください。");
            byte[] jpeg;
            using (Bitmap bmp = Native.Capture(rect))
            {
                jpeg = Native.ToJpeg(bmp, 900);
            }
            Resp r = new Resp();
            r.ContentType = "image/jpeg";
            r.Body = jpeg;
            return r;
        }

        // ---- 操作（1 リクエスト = 1 回）----

        private bool TooFast()
        {
            return clock.ElapsedMilliseconds - lastActionMs < MinActionGapMs;
        }

        private Resp DoClick(Dictionary<string, string> q)
        {
            string id;
            if (!q.TryGetValue("button", out id)) return Text(400, "button を指定してください。");
            ButtonDef b = settings.FindButton(id);
            if (b == null) return Text(404, "そのボタンはありません。");

            lock (actionLock)
            {
                if (TooFast())
                {
                    Say("「" + b.Name + "」を断りました（続けての操作）");
                    return Text(429, "続けての操作は受け付けません。少し待ってください。");
                }
                Resp r;
                if (b.Kind == "url")
                {
                    if (!EditForm.IsValidUrl(b.Url)) return Text(409, "URL が正しくありません。");
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(b.Url);
                        psi.UseShellExecute = true;
                        Process.Start(psi);
                    }
                    catch (Exception)
                    {
                        return Text(409, "URL を開けませんでした。");
                    }
                    r = Text(200, "開きました。");
                }
                else if (b.Kind == "key")
                {
                    Rectangle rect;
                    if (!settings.GetRect(out rect)) return Text(409, "ゲーム画面の範囲が未指定です。");
                    if (!Native.PressFunctionKey(b.Key, rect.X + rect.Width / 2, rect.Y + rect.Height / 2))
                    {
                        return Text(409, "このキーは送れません。");
                    }
                    r = Text(200, "送りました。");
                }
                else
                {
                    if (!b.PosSet) return Text(409, "クリック位置が未指定です。PC の設定画面で指定してください。");
                    Native.ClickAt(b.X, b.Y);
                    r = Text(200, "クリックしました。");
                }
                lastActionMs = clock.ElapsedMilliseconds;
                Say("操作: " + b.Name);

                // 「フルオート」を押したときだけ、終了通知の監視を始める（目印が登録済みの場合）
                if (b.Id == "fullauto")
                {
                    string err = watcher.Start();
                    if (err == null) Say("終了通知の監視を開始しました。");
                    else Say("終了通知の監視は始めませんでした：" + err);
                }
                return r;
            }
        }

        private Resp DoTap(Dictionary<string, string> q)
        {
            string xs, ys;
            double x, y;
            if (!q.TryGetValue("x", out xs) || !q.TryGetValue("y", out ys)
                || !double.TryParse(xs, NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !double.TryParse(ys, NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || x < 0 || x > 1 || y < 0 || y > 1)
            {
                return Text(400, "x と y は 0〜1 で指定してください。");
            }
            Rectangle rect;
            if (!settings.GetRect(out rect)) return Text(409, "ゲーム画面の範囲が未指定です。");

            lock (actionLock)
            {
                if (TooFast())
                {
                    Say("タップを断りました（続けての操作）");
                    return Text(429, "続けての操作は受け付けません。少し待ってください。");
                }
                int px = rect.X + (int)Math.Round(x * (rect.Width - 1));
                int py = rect.Y + (int)Math.Round(y * (rect.Height - 1));
                Native.ClickAt(px, py);
                lastActionMs = clock.ElapsedMilliseconds;
                Say("タップ: 画面の " + ((int)Math.Round(x * 100)) + "% , " + ((int)Math.Round(y * 100)) + "% の位置");
                return Text(200, "クリックしました。");
            }
        }

        private Resp DoWatchStart()
        {
            string err = watcher.Start();
            if (err != null) return Text(409, err);
            Say("終了通知の監視を開始しました（/view から）。");
            return Text(200, "監視を開始しました。");
        }

        // ---- 操作ページ ----

        private string BuildViewPage(string token)
        {
            string t = Uri.EscapeDataString(token);
            StringBuilder sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"ja\"><head><meta charset=\"utf-8\">");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append("<meta name=\"referrer\" content=\"no-referrer\"><title>リモコン</title><style>");
            sb.Append("body{margin:0;background:#fff;color:#222;font:16px sans-serif}");
            sb.Append("img{display:block;width:100%;height:auto;background:#eee}");
            sb.Append("p{margin:8px;font-size:14px;color:#555}");
            sb.Append("form{margin:6px 8px}");
            sb.Append("button,a.b{display:block;box-sizing:border-box;width:100%;min-height:48px;padding:10px;");
            sb.Append("border:1px solid #bbb;border-radius:6px;background:#f3f3f3;color:#222;font-size:16px;text-align:center;text-decoration:none}");
            sb.Append(".ok{color:#1a7f37}");
            sb.Append("</style></head><body>");
            sb.Append("<img id=\"s\" alt=\"画面\" src=\"/screenshot?token=").Append(t).Append("\">");
            sb.Append("<p id=\"m\">画像をタップすると、その位置を1回クリックします。</p>");
            sb.Append("<noscript><p>タップ操作には JavaScript が必要です。下のボタンは使えます。</p></noscript>");
            sb.Append("<form method=\"get\" action=\"/view\"><input type=\"hidden\" name=\"token\" value=\"").Append(t).Append("\">");
            sb.Append("<button type=\"submit\">画面を更新</button></form>");

            foreach (ButtonDef b in settings.GetButtons())
            {
                sb.Append("<form method=\"post\" action=\"/click?button=").Append(Uri.EscapeDataString(b.Id));
                sb.Append("&amp;redirect=1&amp;token=").Append(t).Append("\"><button type=\"submit\">");
                sb.Append(WebUtility.HtmlEncode(b.Name));
                if (b.Kind == "url") sb.Append("（URLを開く）");
                sb.Append("</button></form>");
            }

            // 終了通知の監視
            sb.Append("<p>終了通知の監視：");
            if (watcher.Running)
            {
                int left = watcher.RemainingSeconds;
                sb.Append("<span class=\"ok\">監視中</span>（残り約 ").Append(left / 60).Append(" 分 ").Append(left % 60).Append(" 秒）</p>");
                sb.Append("<form method=\"post\" action=\"/watch/cancel?redirect=1&amp;token=").Append(t).Append("\">");
                sb.Append("<button type=\"submit\">監視をキャンセル</button></form>");
            }
            else
            {
                Point p;
                Color c;
                int tol;
                if (settings.GetMark(out p, out c, out tol))
                {
                    sb.Append("していません</p>");
                    sb.Append("<form method=\"post\" action=\"/watch/start?redirect=1&amp;token=").Append(t).Append("\">");
                    sb.Append("<button type=\"submit\">終了通知の監視を開始</button></form>");
                }
                else
                {
                    sb.Append("目印が未登録です（PC の設定画面で登録してください）</p>");
                }
            }

            sb.Append("<script>");
            sb.Append("var i=document.getElementById('s'),m=document.getElementById('m'),T='").Append(t).Append("';");
            sb.Append("function f(){i.src='/screenshot?token='+T+'&t='+new Date().getTime()}");
            sb.Append("i.onclick=function(e){var r=i.getBoundingClientRect(),q=new XMLHttpRequest();");
            sb.Append("q.open('POST','/tap?token='+T+'&x='+((e.clientX-r.left)/r.width)+'&y='+((e.clientY-r.top)/r.height));");
            sb.Append("q.onload=function(){m.textContent=q.status==200?'クリックしました':'受け付けられませんでした ('+q.status+')';setTimeout(f,1200)};");
            sb.Append("q.onerror=function(){m.textContent='送信できませんでした'};q.send()};");
            sb.Append("</script></body></html>");
            return sb.ToString();
        }
    }
}
