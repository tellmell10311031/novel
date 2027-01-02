using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // TcpListener 製の簡易 HTTP サーバー（管理者権限は不要）。
    public sealed class HttpServer
    {
        sealed class Req
        {
            public string Method = "";
            public string Path = "";
            public Dictionary<string, string> Query = new Dictionary<string, string>();
            public Dictionary<string, string> Headers = new Dictionary<string, string>();

            public string Q(string k)
            {
                string v;
                return Query.TryGetValue(k, out v) ? v : "";
            }
        }

        TcpListener listener;
        volatile bool stopping;
        public string StartError = "";

        public bool Start()
        {
            try
            {
                listener = new TcpListener(IPAddress.Any, AppSettings.Cur.Port);
                listener.Start();
            }
            catch (Exception ex)
            {
                StartError = "ポート " + AppSettings.Cur.Port + " で待ち受けを始められませんでした（" + ex.GetType().Name + "）。他のアプリが使っていないか確認してください。";
                Logger.Log(StartError);
                return false;
            }
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
            Logger.Log("ポート " + AppSettings.Cur.Port + " で待ち受けを始めました。");
            return true;
        }

        public void Stop()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); }
            catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (!stopping)
            {
                try
                {
                    TcpClient c = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(new WaitCallback(HandleCallback), c);
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (stopping) break; }
                catch (Exception) { if (stopping) break; }
            }
        }

        void HandleCallback(object o)
        {
            TcpClient c = (TcpClient)o;
            try { Handle(c); }
            catch (Exception) { }
            finally { try { c.Close(); } catch (Exception) { } }
        }

        // ---- 接続元の確認 ----
        static IPAddress[] localAddrs;
        static DateTime localAddrsAt = DateTime.MinValue;

        static bool IsOwnAddress(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if ((DateTime.UtcNow - localAddrsAt).TotalSeconds > 60 || localAddrs == null)
            {
                try { localAddrs = Dns.GetHostAddresses(Dns.GetHostName()); }
                catch (Exception) { localAddrs = new IPAddress[0]; }
                localAddrsAt = DateTime.UtcNow;
            }
            foreach (IPAddress a in localAddrs) if (a.Equals(ip)) return true;
            return false;
        }

        public static bool IsAllowedSource(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork) return IPAddress.IsLoopback(ip);
            if (IsOwnAddress(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return true; // Tailscale 100.64.0.0/10
            if (AppSettings.Cur.AllowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
            return false;
        }

        static bool SameString(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static string FindToken(Req r)
        {
            string t = r.Q("token");
            if (t.Length > 0) return t;
            string v;
            if (r.Headers.TryGetValue("x-token", out v) && v.Length > 0) return v.Trim();
            if (r.Headers.TryGetValue("authorization", out v))
            {
                v = v.Trim();
                if (v.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return v.Substring(7).Trim();
            }
            return "";
        }

        // ---- リクエスト処理 ----
        void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 5000;
            c.SendTimeout = 15000;
            IPEndPoint remote = c.Client.RemoteEndPoint as IPEndPoint;
            NetworkStream ns = c.GetStream();
            if (remote == null || !IsAllowedSource(remote.Address))
            {
                Logger.Log("許可されていない接続元からのアクセスを断りました: " + (remote == null ? "不明" : remote.Address.ToString()));
                SendText(ns, 403, "このアドレスからは使えません。");
                return;
            }
            Req r = ReadRequest(ns);
            if (r == null) { SendText(ns, 400, "リクエストを読めませんでした。"); return; }

            if (!SameString(FindToken(r), AppSettings.Cur.Token))
            {
                Logger.Log("合言葉が違うアクセスを断りました。");
                SendText(ns, 401, "合言葉が違います。");
                return;
            }

            string path = r.Path.ToLowerInvariant();
            bool back = r.Q("back") == "1";
            switch (path)
            {
                case "/ping":
                    if (!RequireMethod(ns, r, "GET")) return;
                    SendText(ns, 200, "ok");
                    return;
                case "/view":
                    if (!RequireMethod(ns, r, "GET")) return;
                    SendBytes(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(BuildViewPage()));
                    return;
                case "/screenshot":
                    if (!RequireMethod(ns, r, "GET")) return;
                    HandleScreenshot(ns);
                    return;
                case "/click":
                    if (!RequireMethod(ns, r, "POST")) return;
                    Respond(ns, Actions.Click(r.Q("button")), back);
                    return;
                case "/tap":
                    if (!RequireMethod(ns, r, "POST")) return;
                    Respond(ns, Actions.Tap(r.Q("x"), r.Q("y")), false);
                    return;
                case "/watch/start":
                    if (!RequireMethod(ns, r, "POST")) return;
                    Respond(ns, Actions.WatchStart(), back);
                    return;
                case "/watch/cancel":
                    if (!RequireMethod(ns, r, "POST")) return;
                    Respond(ns, Actions.WatchCancel(), back);
                    return;
                default:
                    SendText(ns, 404, "見つかりません。");
                    return;
            }
        }

        static bool RequireMethod(NetworkStream ns, Req r, string method)
        {
            if (r.Method == method) return true;
            SendBytes(ns, 405, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("このアドレスには " + method + " で送ってください。"), "Allow: " + method);
            return false;
        }

        static void Respond(NetworkStream ns, OpResult res, bool back)
        {
            if (!back) { SendText(ns, res.Status, res.Message); return; }
            string view = "/view?token=" + Uri.EscapeDataString(AppSettings.Cur.Token);
            if (res.IsOk)
            {
                SendBytes(ns, 303, "text/plain; charset=utf-8", new byte[0], "Location: " + view);
                return;
            }
            string html = PageHead("エラー") + "<p class=\"err\">" + H(res.Message) + "</p><p><a class=\"btn\" href=\"" + view + "\">操作ページへ戻る</a></p></body></html>";
            SendBytes(ns, res.Status, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
        }

        void HandleScreenshot(NetworkStream ns)
        {
            ChromeLink.RefreshArea();
            Rectangle a = AppSettings.Cur.GetArea();
            if (!AppSettings.AreaValid(a))
            {
                SendText(ns, 409, "ゲーム画面の範囲が未設定です。PC の設定画面で「Chromeに合わせる」を押してください。");
                return;
            }
            try
            {
                using (Bitmap bmp = Native.Capture(a))
                {
                    SendBytes(ns, 200, "image/jpeg", Native.ToJpeg(bmp, 900, 70L));
                }
            }
            catch (Exception ex)
            {
                Logger.Log("スクリーンショットを撮れませんでした（" + ex.GetType().Name + "）。");
                SendText(ns, 500, "スクリーンショットを撮れませんでした。");
            }
        }

        // ---- 操作ページ（/view）。JavaScript は画像タップの送信と再読み込みだけ。 ----
        static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        static string PageHead(string title)
        {
            return "<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<title>" + H(title) + "</title><style>"
                + "body{margin:0;padding:0 0 16px;background:#fff;color:#222;font:16px/1.5 -apple-system,'Hiragino Sans',sans-serif}"
                + "img{display:block;width:100%;height:auto;background:#eee}"
                + "p,form,div.row{margin:8px 6px}"
                + ".btn,button{display:block;box-sizing:border-box;width:100%;padding:12px 8px;border:1px solid #999;border-radius:6px;"
                + "background:#f2f2f2;color:#222;font-size:17px;text-align:center;text-decoration:none}"
                + "button[disabled]{color:#aaa;border-color:#ddd}"
                + ".note{color:#666;font-size:14px}.ok{color:#1a7f37}.err{color:#b42318}"
                + "</style></head><body>";
        }

        static string BuildViewPage()
        {
            AppSettings s = AppSettings.Cur;
            string tok = Uri.EscapeDataString(s.Token);
            ChromeLink.RefreshArea();
            bool hasArea = AppSettings.AreaValid(s.GetArea());

            StringBuilder sb = new StringBuilder();
            sb.Append(PageHead("操作ページ"));
            if (hasArea)
            {
                long stamp = DateTime.UtcNow.Ticks;
                sb.Append("<img id=\"s\" alt=\"ゲーム画面\" src=\"/screenshot?token=" + tok + "&t=" + stamp.ToString(CultureInfo.InvariantCulture) + "\">");
            }
            else
            {
                sb.Append("<p class=\"err\">ゲーム画面の範囲が未設定です。PC の設定画面で「Chromeに合わせる」を押してください。</p>");
            }
            sb.Append("<p id=\"m\" class=\"note\">画像をタップすると、その位置を 1 回だけクリックします。</p>");

            // 終了通知の監視
            if (BattleWatcher.IsRunning)
            {
                sb.Append("<p class=\"ok\">終了通知を監視中（残り " + BattleWatcher.RemainingText() + "）</p>");
                sb.Append("<form method=\"post\" action=\"/watch/cancel?back=1&amp;token=" + tok + "\"><button type=\"submit\">監視をキャンセル</button></form>");
            }
            else
            {
                sb.Append("<form method=\"post\" action=\"/watch/start?back=1&amp;token=" + tok + "\"><button type=\"submit\""
                    + (s.MarkSet ? "" : " disabled") + ">終了通知の監視を開始</button></form>");
                if (!s.MarkSet) sb.Append("<p class=\"note\">戦闘終了画面の目印が未登録です（PC の設定画面で登録します）。</p>");
            }

            // ボタン（クリック・キー送信・URL を開く）
            foreach (RemoteButton b in s.ButtonSnapshot())
            {
                bool disabled = b.Kind == RemoteButton.KindClick && !b.HasPosition;
                sb.Append("<form method=\"post\" action=\"/click?back=1&amp;button=" + Uri.EscapeDataString(b.Id) + "&amp;token=" + tok + "\">");
                sb.Append("<button type=\"submit\"" + (disabled ? " disabled" : "") + ">" + H(b.Name) + (disabled ? "（位置が未設定）" : "") + "</button></form>");
            }

            sb.Append("<div class=\"row\"><a class=\"btn\" href=\"/view?token=" + tok + "\">画面を更新</a></div>");

            // 画像タップを 1 回送り、少し待ってから画面を 1 回だけ読み込み直す（自動更新の繰り返しはしない）
            sb.Append("<script>(function(){var i=document.getElementById('s');if(!i)return;var b=false;"
                + "i.addEventListener('click',function(e){if(b)return;b=true;var r=i.getBoundingClientRect();"
                + "var x=(e.clientX-r.left)/r.width,y=(e.clientY-r.top)/r.height;"
                + "var q=new XMLHttpRequest();q.open('POST','/tap?token=" + tok + "&x='+x+'&y='+y);"
                + "q.onload=function(){if(q.status==200){setTimeout(function(){location.reload()},1200)}"
                + "else{document.getElementById('m').textContent=q.responseText;b=false}};"
                + "q.onerror=function(){document.getElementById('m').textContent='送れませんでした';b=false};q.send()})})();</script>");
            sb.Append("</body></html>");
            return sb.ToString();
        }

        // ---- HTTP の読み書き ----
        static Req ReadRequest(NetworkStream ns)
        {
            byte[] buf = new byte[16384];
            int len = 0, end = -1;
            while (len < buf.Length)
            {
                int n = ns.Read(buf, len, buf.Length - len);
                if (n <= 0) return null;
                len += n;
                end = FindHeaderEnd(buf, len);
                if (end >= 0) break;
            }
            if (end < 0) return null;

            string head = Encoding.UTF8.GetString(buf, 0, end);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return null;

            Req r = new Req();
            r.Method = first[0].ToUpperInvariant();
            string target = first[1];
            int qi = target.IndexOf('?');
            string rawPath = qi >= 0 ? target.Substring(0, qi) : target;
            string rawQuery = qi >= 0 ? target.Substring(qi + 1) : "";
            r.Path = Unesc(rawPath);
            foreach (string pair in rawQuery.Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string k = Unesc(eq >= 0 ? pair.Substring(0, eq) : pair);
                string v = eq >= 0 ? Unesc(pair.Substring(eq + 1)) : "";
                r.Query[k] = v;
            }
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c <= 0) continue;
                r.Headers[lines[i].Substring(0, c).Trim().ToLowerInvariant()] = lines[i].Substring(c + 1).Trim();
            }

            // 本文は使わないが、読み捨てる（途中で切ると接続がリセットされることがあるため）
            string cl;
            int bodyLen;
            if (r.Headers.TryGetValue("content-length", out cl) && int.TryParse(cl, out bodyLen) && bodyLen > 0)
            {
                int have = len - (end + 4);
                byte[] tmp = new byte[1024];
                while (have < bodyLen && have < 65536)
                {
                    int n = ns.Read(tmp, 0, tmp.Length);
                    if (n <= 0) break;
                    have += n;
                }
            }
            return r;
        }

        static string Unesc(string s)
        {
            try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
            catch (Exception) { return s; }
        }

        static int FindHeaderEnd(byte[] b, int len)
        {
            for (int i = 0; i + 3 < len; i++)
                if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10) return i;
            return -1;
        }

        static void SendText(NetworkStream ns, int code, string text)
        {
            SendBytes(ns, code, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));
        }

        static void SendBytes(NetworkStream ns, int code, string contentType, byte[] body)
        {
            SendBytes(ns, code, contentType, body, null);
        }

        static string Reason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 303: return "See Other";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 409: return "Conflict";
                case 429: return "Too Many Requests";
                default: return code >= 500 ? "Internal Server Error" : "Error";
            }
        }

        static void SendBytes(NetworkStream ns, int code, string contentType, byte[] body, string extraHeader)
        {
            StringBuilder h = new StringBuilder();
            h.Append("HTTP/1.1 " + code + " " + Reason(code) + "\r\n");
            h.Append("Content-Type: " + contentType + "\r\n");
            h.Append("Content-Length: " + body.Length + "\r\n");
            h.Append("Cache-Control: no-store\r\n");
            h.Append("X-Content-Type-Options: nosniff\r\n");
            h.Append("Connection: close\r\n");
            if (extraHeader != null) h.Append(extraHeader + "\r\n");
            h.Append("\r\n");
            byte[] head = Encoding.ASCII.GetBytes(h.ToString());
            ns.Write(head, 0, head.Length);
            if (body.Length > 0) ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }
}
