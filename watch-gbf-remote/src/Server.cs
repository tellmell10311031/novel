using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace WatchGbfRemote
{
    /// <summary>
    /// 最小限のHTTPサーバー（管理者権限・URL予約が不要なように TcpListener で実装）。
    /// 1リクエスト = 最大1回の操作。サーバー側に自動で繰り返す仕組みは無い。
    /// </summary>
    class Server
    {
        readonly Settings settings;
        readonly Action<string> log;
        TcpListener listener;
        Thread thread;
        volatile bool running;

        public Server(Settings settings, Action<string> log)
        {
            this.settings = settings;
            this.log = log;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, settings.Port);
            listener.Start();
            running = true;
            thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            try { listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { break; }
                ThreadPool.QueueUserWorkItem(Handle, c);
            }
        }

        void Handle(object state)
        {
            TcpClient c = (TcpClient)state;
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 5000;
                    c.SendTimeout = 5000;
                    NetworkStream ns = c.GetStream();
                    string head = ReadHead(ns);
                    if (head == null) return;
                    IPAddress ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                    Route(ns, ip, head);
                }
            }
            catch (Exception) { }
        }

        static string ReadHead(NetworkStream ns)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[2048];
            while (ms.Length < 16384)
            {
                int n = ns.Read(buf, 0, buf.Length);
                if (n <= 0) return null;
                ms.Write(buf, 0, n);
                string s = Encoding.UTF8.GetString(ms.ToArray());
                if (s.Contains("\r\n\r\n")) return s;
            }
            return null;
        }

        bool IsAllowedAddress(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true; // Tailscale (100.64.0.0/10)
            if (settings.AllowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
            return false;
        }

        static bool SafeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(q)) return d;
            foreach (string part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = eq < 0 ? part : part.Substring(0, eq);
                string v = eq < 0 ? "" : part.Substring(eq + 1);
                try
                {
                    d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                }
                catch (Exception) { }
            }
            return d;
        }

        void Route(NetworkStream ns, IPAddress ip, string head)
        {
            string[] lines = head.Split('\n');
            string[] first = lines[0].Trim().Split(' ');
            if (first.Length < 2) { Respond(ns, 400, "text/plain", "Bad Request"); return; }
            string method = first[0].ToUpperInvariant();
            string target = first[1];
            string path = target;
            string query = "";
            int qi = target.IndexOf('?');
            if (qi >= 0) { path = target.Substring(0, qi); query = target.Substring(qi + 1); }

            Dictionary<string, string> headers = new Dictionary<string, string>();
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c > 0) headers[lines[i].Substring(0, c).Trim().ToLowerInvariant()] = lines[i].Substring(c + 1).Trim();
            }
            Dictionary<string, string> q = ParseQuery(query);

            if (!IsAllowedAddress(ip))
            {
                log("拒否: " + ip + "（Tailscale以外の接続元）");
                Respond(ns, 403, "text/plain", "Forbidden");
                return;
            }

            // 合言葉：ヘッダー X-Token、Authorization: Bearer、またはクエリ token
            string given = null;
            if (!q.TryGetValue("token", out given))
            {
                if (!headers.TryGetValue("x-token", out given))
                {
                    string auth;
                    if (headers.TryGetValue("authorization", out auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                        given = auth.Substring(7).Trim();
                }
            }
            if (!SafeEquals(given, settings.Token))
            {
                log("拒否: " + ip + " 合言葉が違います");
                Thread.Sleep(500); // 総当たり対策のため少し待たせる
                Respond(ns, 401, "text/plain; charset=utf-8", "合言葉が違います");
                return;
            }

            try
            {
                if (method == "GET" && path == "/ping")
                {
                    log("疎通確認 (" + ip + ")");
                    Respond(ns, 200, "text/plain; charset=utf-8", "OK");
                }
                else if (method == "GET" && path == "/view")
                {
                    log("操作ページを表示 (" + ip + ")");
                    Respond(ns, 200, "text/html; charset=utf-8", BuildPage());
                }
                else if (method == "GET" && path == "/screenshot")
                {
                    Rectangle cap = GetCapture();
                    int w = 0;
                    string ws;
                    if (q.TryGetValue("w", out ws)) int.TryParse(ws, out w);
                    if (w <= 0 || w > 1600) w = 800;
                    byte[] jpg = Input.CaptureJpeg(cap, w);
                    log("画面を取得 (" + ip + ")");
                    Respond(ns, 200, "image/jpeg", jpg);
                }
                else if (path == "/click" || path == "/tap")
                {
                    if (method != "POST")
                    {
                        // リンクの先読みなどで勝手にクリックされないよう、操作は POST だけ受け付ける
                        Respond(ns, 405, "text/plain; charset=utf-8", "このURLは POST で呼び出してください");
                        return;
                    }
                    if (path == "/click") DoClick(ns, ip, q); else DoTap(ns, ip, q);
                }
                else
                {
                    Respond(ns, 404, "text/plain", "Not Found");
                }
            }
            catch (RemoteException ex)
            {
                log("失敗: " + ex.Message);
                Respond(ns, ex.Status, "text/plain; charset=utf-8", ex.Message);
            }
            catch (Exception ex)
            {
                log("エラー: " + ex.Message);
                Respond(ns, 500, "text/plain; charset=utf-8", "エラーが起きました: " + ex.Message);
            }
        }

        Rectangle GetCapture()
        {
            lock (settings.Sync)
            {
                if (!settings.HasCapture)
                    throw new RemoteException(409, "ゲーム画面の範囲が未設定です。PC側の設定画面で「範囲を指定」を押してください");
                return settings.Capture;
            }
        }

        void DoClick(NetworkStream ns, IPAddress ip, Dictionary<string, string> q)
        {
            string id;
            q.TryGetValue("button", out id);
            ButtonDef b = id == null ? null : settings.Find(id);
            if (b == null) throw new RemoteException(404, "そのボタンはありません");

            string name;
            int x = 0, y = 0;
            lock (settings.Sync)
            {
                name = b.Name;
                if (b.Kind == "click")
                {
                    if (!b.HasPos) throw new RemoteException(409, "「" + name + "」の位置が未設定です。PC側で位置を指定してください");
                    x = b.X;
                    y = b.Y;
                }
            }
            if (b.Kind == "key") Input.PressF5(GetCapture());
            else Input.ClickAt(x, y);
            log(name + " (" + ip + ")");
            Respond(ns, 200, "text/plain; charset=utf-8", "OK: " + name);
        }

        void DoTap(NetworkStream ns, IPAddress ip, Dictionary<string, string> q)
        {
            double rx, ry;
            string xs, ys;
            if (!q.TryGetValue("x", out xs) || !q.TryGetValue("y", out ys)
                || !double.TryParse(xs, NumberStyles.Float, CultureInfo.InvariantCulture, out rx)
                || !double.TryParse(ys, NumberStyles.Float, CultureInfo.InvariantCulture, out ry)
                || rx < 0 || rx > 1 || ry < 0 || ry > 1)
                throw new RemoteException(400, "x と y は 0〜1 の数字で指定してください");

            Rectangle cap = GetCapture();
            int px = cap.X + Math.Min(cap.Width - 1, (int)(rx * cap.Width));
            int py = cap.Y + Math.Min(cap.Height - 1, (int)(ry * cap.Height));
            Input.ClickAt(px, py);
            log("タップ (" + rx.ToString("0.000", CultureInfo.InvariantCulture) + ", "
                + ry.ToString("0.000", CultureInfo.InvariantCulture) + ") (" + ip + ")");
            Respond(ns, 200, "text/plain; charset=utf-8", "OK: タップ");
        }

        static string Html(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        /// <summary>
        /// Apple Watch の「Webページを表示」で開く操作ページ。
        /// JavaScript は最小限：タップ位置(0〜1)の送信と、操作後に画像を1回だけ差し替える処理のみ。
        /// 定期的な更新（setInterval など）や自動クリックは一切入れない。
        /// </summary>
        string BuildPage()
        {
            StringBuilder btns = new StringBuilder();
            lock (settings.Sync)
            {
                foreach (ButtonDef b in settings.Buttons)
                    btns.Append("<button onclick=\"post('/click?button=" + b.Id + "')\">" + Html(b.Name) + "</button>");
            }
            string token = settings.Token;

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\">");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1,user-scalable=no\">");
            sb.Append("<title>リモコン</title><style>");
            sb.Append("body{margin:0;background:#fff;color:#333;font:14px sans-serif;touch-action:manipulation}");
            sb.Append("#s{display:block;width:100%;height:auto;background:#eee}");
            sb.Append("#m{padding:4px 8px;color:#777;font-size:12px;min-height:16px}");
            sb.Append("#b{display:flex;flex-wrap:wrap;gap:4px;padding:0 4px 8px}");
            sb.Append("button{flex:1 1 30%;min-height:44px;font-size:15px;color:#333;background:#f2f2f2;border:1px solid #ccc;border-radius:6px}");
            sb.Append("</style></head><body>");
            sb.Append("<img id=\"s\" alt=\"ゲーム画面\" src=\"/screenshot?token=" + token + "\">");
            sb.Append("<div id=\"m\">画像をタップするとその位置を1回クリックします</div>");
            sb.Append("<div id=\"b\">" + btns + "<button onclick=\"reload()\">画面を更新</button></div>");
            sb.Append("<script>");
            sb.Append("var T='" + token + "',img=document.getElementById('s'),msg=document.getElementById('m'),busy=false;");
            sb.Append("function q(p){return p+(p.indexOf('?')<0?'?':'&')+'token='+T}");
            sb.Append("function reload(){img.src=q('/screenshot?t='+Date.now())}");
            sb.Append("function post(u){if(busy)return;busy=true;msg.textContent='送信中…';");
            sb.Append("fetch(q(u),{method:'POST'}).then(function(r){return r.text()}).then(function(t){msg.textContent=t;");
            sb.Append("setTimeout(function(){reload();busy=false},1200)}).catch(function(){msg.textContent='通信エラー';busy=false})}");
            sb.Append("img.onclick=function(e){var r=img.getBoundingClientRect();");
            sb.Append("post('/tap?x='+((e.clientX-r.left)/r.width).toFixed(4)+'&y='+((e.clientY-r.top)/r.height).toFixed(4))};");
            sb.Append("</script></body></html>");
            return sb.ToString();
        }

        static void Respond(NetworkStream ns, int status, string type, string body)
        {
            Respond(ns, status, type, Encoding.UTF8.GetBytes(body));
        }

        static void Respond(NetworkStream ns, int status, string type, byte[] body)
        {
            string reason = status == 200 ? "OK" : "Error";
            string head = "HTTP/1.1 " + status + " " + reason + "\r\n"
                + "Content-Type: " + type + "\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            ns.Write(h, 0, h.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }
}
