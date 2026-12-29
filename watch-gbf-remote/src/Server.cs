using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // 簡易 HTTP サーバー。1リクエストにつき操作は1回だけ。タイマーや自動繰り返しは持たない。
    public class RemoteServer
    {
        class Resp
        {
            public int Code;
            public string Type;
            public byte[] Body;
        }

        const int MinIntervalMs = 400; // 二重タップ対策。これより短い間隔の操作は断る

        readonly AppSettings s;
        readonly Action<string> log;
        readonly object actLock = new object();
        TcpListener listener;
        bool hasLast;
        int lastTick;

        public RemoteServer(AppSettings settings, Action<string> logger)
        {
            s = settings;
            log = logger;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, s.Port);
            listener.Start();
            Thread th = new Thread(AcceptLoop);
            th.IsBackground = true;
            th.Start();
        }

        public void Stop()
        {
            try { if (listener != null) listener.Stop(); }
            catch (SocketException) { }
        }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (InvalidOperationException) { break; }
                ThreadPool.QueueUserWorkItem(Handle, c);
            }
        }

        static Resp Text(int code, string text)
        {
            Resp r = new Resp();
            r.Code = code;
            r.Type = "text/plain; charset=utf-8";
            r.Body = Encoding.UTF8.GetBytes(text);
            return r;
        }

        static string Reason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 409: return "Conflict";
                case 429: return "Too Many Requests";
                default: return "Error";
            }
        }

        void Handle(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream ns = client.GetStream();
                IPEndPoint remote = client.Client.RemoteEndPoint as IPEndPoint;
                Resp resp;
                if (remote == null || !IsAllowedSource(remote.Address))
                {
                    log("許可されていない接続元を断りました: " + (remote == null ? "不明" : remote.Address.ToString()));
                    resp = Text(403, "この接続元は許可されていません");
                }
                else
                {
                    resp = HandleRequest(ns);
                }
                Write(ns, resp);
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                try { client.Close(); }
                catch (SocketException) { }
            }
        }

        bool IsAllowedSource(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return false;
            // Tailscale は 100.64.0.0/10
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true;
            bool allowLan;
            lock (s.Sync) { allowLan = s.AllowLan; }
            if (allowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
            return false;
        }

        static void Write(NetworkStream ns, Resp r)
        {
            string head = "HTTP/1.1 " + r.Code + " " + Reason(r.Code) + "\r\n"
                + "Content-Type: " + r.Type + "\r\n"
                + "Content-Length: " + r.Body.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            ns.Write(h, 0, h.Length);
            ns.Write(r.Body, 0, r.Body.Length);
            ns.Flush();
        }

        // リクエストの読み取りと振り分け
        Resp HandleRequest(NetworkStream ns)
        {
            byte[] buf = new byte[16384];
            int len = 0;
            int headEnd = -1;
            while (headEnd < 0 && len < buf.Length)
            {
                int n = ns.Read(buf, len, buf.Length - len);
                if (n <= 0) break;
                len += n;
                headEnd = IndexOfHeaderEnd(buf, len);
            }
            if (headEnd < 0) return Text(400, "リクエストを読み取れませんでした");

            string head = Encoding.ASCII.GetString(buf, 0, headEnd);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return Text(400, "リクエストが正しくありません");
            string method = first[0].ToUpperInvariant();
            string target = first[1];

            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c > 0) headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
            }

            string path = target;
            string query = "";
            int q = target.IndexOf('?');
            if (q >= 0)
            {
                path = target.Substring(0, q);
                query = target.Substring(q + 1);
            }
            Dictionary<string, string> qs = ParseQuery(query);

            string token = "";
            string v;
            if (qs.TryGetValue("token", out v)) token = v;
            else if (headers.TryGetValue("X-Token", out v)) token = v;
            else if (headers.TryGetValue("Authorization", out v) && v.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = v.Substring(7).Trim();

            string real;
            lock (s.Sync) { real = s.Token; }
            if (!SameText(token, real))
            {
                log("合言葉が違うリクエストを断りました: " + path);
                return Text(401, "合言葉が違います");
            }

            if (path == "/ping") return Text(200, "ok");
            if (path == "/view") return method == "GET" ? ViewPage() : Text(405, "GET で呼んでください");
            if (path == "/screenshot") return method == "GET" ? Screenshot() : Text(405, "GET で呼んでください");
            if (path == "/click")
            {
                // POST のみ。リンクの先読みなどで勝手に動かないようにする
                if (method != "POST") return Text(405, "POST で呼んでください");
                string id;
                qs.TryGetValue("button", out id);
                return DoClick(id);
            }
            if (path == "/tap")
            {
                if (method != "POST") return Text(405, "POST で呼んでください");
                string xs, ys;
                qs.TryGetValue("x", out xs);
                qs.TryGetValue("y", out ys);
                return DoTap(xs, ys);
            }
            return Text(404, "見つかりません");
        }

        static int IndexOfHeaderEnd(byte[] b, int len)
        {
            for (int i = 0; i + 3 < len; i++)
            {
                if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10) return i;
            }
            return -1;
        }

        static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string pair in query.Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string k = eq < 0 ? pair : pair.Substring(0, eq);
                string val = eq < 0 ? "" : pair.Substring(eq + 1);
                try
                {
                    d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(val.Replace('+', ' '));
                }
                catch (UriFormatException) { }
            }
            return d;
        }

        // 長さに関係なく同じ時間で比べる
        static bool SameText(string a, string b)
        {
            if (a == null || b == null) return false;
            int diff = a.Length ^ b.Length;
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        // ---- 操作 ----

        // 1リクエストにつき操作を1回だけ行う。続けて届いたものは断る。
        Resp DoClick(string id)
        {
            ButtonDef b = null;
            Rectangle region = Rectangle.Empty;
            bool hasRegion;
            lock (s.Sync)
            {
                foreach (ButtonDef x in s.Buttons)
                {
                    if (x.Id == id) b = x.Clone();
                }
                hasRegion = s.HasRegion;
                region = s.Region;
            }
            if (b == null) return Text(404, "そのボタンはありません");

            lock (actLock)
            {
                if (TooSoon()) return Text(429, "続けて操作できません。少し待ってください");

                if (b.Kind == ButtonDef.KindUrl)
                {
                    Uri u;
                    if (!Uri.TryCreate(b.Url, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                        return Text(409, "URL が設定されていません");
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(u.AbsoluteUri);
                        psi.UseShellExecute = true;
                        System.Diagnostics.Process.Start(psi);
                    }
                    catch (Exception ex)
                    {
                        if (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                        {
                            log("URL を開けませんでした: " + b.Name);
                            return Text(409, "URL を開けませんでした");
                        }
                        throw;
                    }
                }
                else if (b.Kind == ButtonDef.KindKey)
                {
                    if (!hasRegion) return Text(409, "ゲーム画面の範囲が未設定です");
                    Native.PressF5At(region.X + region.Width / 2, region.Y + region.Height / 2);
                }
                else
                {
                    if (!b.HasPos) return Text(409, "クリック位置が未設定です");
                    Native.ClickOnce(b.X, b.Y);
                }
                Mark();
            }
            log(b.Name);
            return Text(200, "ok");
        }

        Resp DoTap(string xs, string ys)
        {
            double fx, fy;
            if (!double.TryParse(xs, NumberStyles.Float, CultureInfo.InvariantCulture, out fx)
                || !double.TryParse(ys, NumberStyles.Float, CultureInfo.InvariantCulture, out fy)
                || fx < 0 || fx > 1 || fy < 0 || fy > 1)
                return Text(400, "x と y は 0〜1 で指定してください");

            Rectangle region;
            bool hasRegion;
            lock (s.Sync)
            {
                hasRegion = s.HasRegion;
                region = s.Region;
            }
            if (!hasRegion) return Text(409, "ゲーム画面の範囲が未設定です");

            int px = region.X + (int)(fx * (region.Width - 1));
            int py = region.Y + (int)(fy * (region.Height - 1));
            lock (actLock)
            {
                if (TooSoon()) return Text(429, "続けて操作できません。少し待ってください");
                Native.ClickOnce(px, py);
                Mark();
            }
            log("画面タップ (" + fx.ToString("0.00", CultureInfo.InvariantCulture) + ", " + fy.ToString("0.00", CultureInfo.InvariantCulture) + ")");
            return Text(200, "ok");
        }

        // actLock を持った状態で呼ぶ
        bool TooSoon()
        {
            return hasLast && unchecked(Environment.TickCount - lastTick) < MinIntervalMs;
        }

        void Mark()
        {
            hasLast = true;
            lastTick = Environment.TickCount;
        }

        Resp Screenshot()
        {
            Rectangle region;
            bool hasRegion;
            lock (s.Sync)
            {
                hasRegion = s.HasRegion;
                region = s.Region;
            }
            if (!hasRegion) return Text(409, "ゲーム画面の範囲が未設定です");
            byte[] jpg;
            try { jpg = Native.CaptureJpeg(region); }
            catch (System.ComponentModel.Win32Exception) { return Text(409, "画面を取得できませんでした"); }
            catch (ExternalException) { return Text(409, "画面を取得できませんでした"); }
            Resp r = new Resp();
            r.Code = 200;
            r.Type = "image/jpeg";
            r.Body = jpg;
            return r;
        }

        // ---- 操作ページ ----

        Resp ViewPage()
        {
            string token;
            bool hasRegion;
            List<ButtonDef> list = new List<ButtonDef>();
            lock (s.Sync)
            {
                token = s.Token;
                hasRegion = s.HasRegion;
                foreach (ButtonDef b in s.Buttons) list.Add(b.Clone());
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\">");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append("<title>リモコン</title><style>");
            sb.Append("body{margin:0;background:#fff;color:#222;font:16px sans-serif}");
            sb.Append("#shot{display:block;width:100%;height:auto;background:#eee}");
            sb.Append(".bar{padding:6px}");
            sb.Append("button{display:block;width:100%;margin:0 0 6px;padding:14px 8px;font-size:18px;");
            sb.Append("border:1px solid #bbb;border-radius:6px;background:#f3f3f3;color:#222}");
            sb.Append("#msg{color:#b00020;min-height:1.2em;padding:0 6px}");
            sb.Append("</style></head><body data-token=\"" + WebUtility.HtmlEncode(token) + "\">");
            if (hasRegion) sb.Append("<img id=\"shot\" alt=\"\" src=\"/screenshot?token=" + Uri.EscapeDataString(token) + "\">");
            else sb.Append("<p class=\"bar\" id=\"shot\">ゲーム画面の範囲が未設定です。PC の設定画面で「範囲を指定」を押してください。</p>");
            sb.Append("<div id=\"msg\"></div><div class=\"bar\">");
            foreach (ButtonDef b in list)
            {
                if (b.Kind == ButtonDef.KindUrl && b.Url.Length == 0) continue;
                sb.Append("<button data-id=\"" + WebUtility.HtmlEncode(b.Id) + "\" data-k=\"" + b.Kind + "\" onclick=\"act(this)\">"
                    + WebUtility.HtmlEncode(b.Name) + "</button>");
            }
            sb.Append("<button onclick=\"reload()\">画面を更新</button></div>");
            // 画面の差し替えは、操作の約1.2秒後に1回だけ。自動更新や自動操作はしない
            sb.Append("<script>");
            sb.Append("var T=document.body.getAttribute('data-token'),I=document.getElementById('shot'),M=document.getElementById('msg');");
            sb.Append("function reload(){if(I.tagName=='IMG')I.src='/screenshot?token='+encodeURIComponent(T)+'&t='+Date.now();}");
            sb.Append("function send(p,r){M.textContent='';var x=new XMLHttpRequest();x.open('POST',p+'&token='+encodeURIComponent(T));");
            sb.Append("x.onload=function(){if(x.status==200){if(r)setTimeout(reload,1200);}else{M.textContent=x.responseText;}};");
            sb.Append("x.onerror=function(){M.textContent='送信できませんでした';};x.send();}");
            sb.Append("I.onclick=function(e){if(I.tagName!='IMG')return;var b=I.getBoundingClientRect();");
            sb.Append("send('/tap?x='+((e.clientX-b.left)/b.width)+'&y='+((e.clientY-b.top)/b.height),true);};");
            sb.Append("function act(el){send('/click?button='+encodeURIComponent(el.getAttribute('data-id')),el.getAttribute('data-k')!='url');}");
            sb.Append("</script></body></html>");

            Resp r = new Resp();
            r.Code = 200;
            r.Type = "text/html; charset=utf-8";
            r.Body = Encoding.UTF8.GetBytes(sb.ToString());
            return r;
        }
    }
}
