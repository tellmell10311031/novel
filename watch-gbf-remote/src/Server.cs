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
    class Request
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

    /// <summary>TcpListener だけで作った簡易 HTTP サーバー（管理者権限は不要）。</summary>
    public class Server
    {
        TcpListener listener;
        Thread thread;
        volatile bool stopped;

        public bool Start(out string err)
        {
            err = null;
            try
            {
                listener = new TcpListener(IPAddress.Any, Core.S.Port);
                listener.Start();
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
            thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Start();
            return true;
        }

        public void Stop()
        {
            stopped = true;
            try { listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (!stopped)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception)
                {
                    if (stopped) return;
                    Thread.Sleep(50);
                    continue;
                }
                ThreadPool.QueueUserWorkItem(Handle, c);
            }
        }

        // ---- 接続元の確認 ----
        static bool Allowed(IPAddress ip, IPAddress local)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (local != null && ip.Equals(local)) return true;   // このPC自身
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true;   // Tailscale 100.64.0.0/10
            if (Core.S.AllowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
            return false;
        }

        static bool FixedEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        // ---- リクエスト処理 ----
        void Handle(object state)
        {
            using (TcpClient c = (TcpClient)state)
            {
                try
                {
                    c.ReceiveTimeout = 5000;
                    c.SendTimeout = 15000;
                    IPEndPoint remote = (IPEndPoint)c.Client.RemoteEndPoint;
                    IPEndPoint local = (IPEndPoint)c.Client.LocalEndPoint;
                    if (!Allowed(remote.Address, local.Address)) return;   // 許可外は何も返さず閉じる

                    NetworkStream ns = c.GetStream();
                    Request req = ReadRequest(ns);
                    if (req == null) return;
                    Route(ns, req);
                }
                catch (Exception) { }
            }
        }

        static Request ReadRequest(NetworkStream ns)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[4096];
            int headEnd = -1;
            while (headEnd < 0)
            {
                int n = ns.Read(buf, 0, buf.Length);
                if (n <= 0) return null;
                ms.Write(buf, 0, n);
                if (ms.Length > 16384) return null;
                byte[] all = ms.GetBuffer();
                int len = (int)ms.Length;
                for (int i = 3; i < len; i++)
                {
                    if (all[i - 3] == 13 && all[i - 2] == 10 && all[i - 1] == 13 && all[i] == 10) { headEnd = i + 1; break; }
                }
            }
            string head = Encoding.ASCII.GetString(ms.GetBuffer(), 0, headEnd);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return null;

            Request r = new Request();
            r.Method = first[0].ToUpperInvariant();
            string target = first[1];
            int qi = target.IndexOf('?');
            r.Path = qi >= 0 ? target.Substring(0, qi) : target;
            if (qi >= 0) ParseQuery(target.Substring(qi + 1), r.Query);
            for (int i = 1; i < lines.Length; i++)
            {
                int ci = lines[i].IndexOf(':');
                if (ci > 0) r.Headers[lines[i].Substring(0, ci).Trim().ToLowerInvariant()] = lines[i].Substring(ci + 1).Trim();
            }

            // 本文は使わないが、読み捨てておく（接続を乱暴に閉じないため）
            string cl;
            int contentLen;
            if (r.Headers.TryGetValue("content-length", out cl) && int.TryParse(cl, out contentLen) && contentLen > 0 && contentLen <= 65536)
            {
                int have = (int)ms.Length - headEnd;
                while (have < contentLen)
                {
                    int n = ns.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    have += n;
                }
            }
            return r;
        }

        static void ParseQuery(string q, Dictionary<string, string> into)
        {
            foreach (string part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int e = part.IndexOf('=');
                string k = e >= 0 ? part.Substring(0, e) : part;
                string v = e >= 0 ? part.Substring(e + 1) : "";
                try
                {
                    into[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                }
                catch (Exception) { }
            }
        }

        bool Authorized(Request req)
        {
            string token = Core.S.Token;
            if (FixedEquals(req.Q("token"), token)) return true;
            string h;
            if (req.Headers.TryGetValue("x-token", out h) && FixedEquals(h, token)) return true;
            if (req.Headers.TryGetValue("authorization", out h))
            {
                if (h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && FixedEquals(h.Substring(7).Trim(), token)) return true;
            }
            return false;
        }

        void Route(NetworkStream ns, Request req)
        {
            if (!Authorized(req)) { SendText(ns, 401, "Unauthorized", "401 合言葉が違います。"); return; }

            string p = req.Path;
            bool post = (req.Method == "POST");
            bool get = (req.Method == "GET");

            if (p == "/ping") { if (!get) { SendText(ns, 405, "Method Not Allowed", "GET で呼んでください。"); return; } SendText(ns, 200, "OK", "ok"); return; }
            if (p == "/view") { if (!get) { SendText(ns, 405, "Method Not Allowed", "GET で呼んでください。"); return; } SendHtml(ns, BuildView()); return; }
            if (p == "/watch/status") { if (!get) { SendText(ns, 405, "Method Not Allowed", "GET で呼んでください。"); return; } SendHtml(ns, BuildWatchFragment()); return; }
            if (p == "/screenshot") { if (!get) { SendText(ns, 405, "Method Not Allowed", "GET で呼んでください。"); return; } DoScreenshot(ns); return; }

            if (p == "/click" || p == "/tap" || p == "/watch/start" || p == "/watch/cancel")
            {
                // 操作は POST だけ（リンクの先読みなどで勝手に動かないように）
                if (!post) { SendText(ns, 405, "Method Not Allowed", "POST で呼んでください。"); return; }
                DoOperation(ns, req);
                return;
            }
            SendText(ns, 404, "Not Found", "404");
        }

        void DoScreenshot(NetworkStream ns)
        {
            try
            {
                Core.RefreshRect();
                if (!Core.S.HasRect) { SendText(ns, 409, "Conflict", "ゲーム画面の範囲が未設定です。"); return; }
                using (Bitmap bmp = Native.Capture(Core.S.Rect))
                {
                    byte[] jpg = Native.EncodeJpeg(bmp, 900);
                    SendBytes(ns, 200, "OK", "image/jpeg", jpg, null);
                }
            }
            catch (Exception ex)
            {
                SendText(ns, 500, "Internal Server Error", "スクリーンショットに失敗しました: " + ex.Message);
            }
        }

        void DoOperation(NetworkStream ns, Request req)
        {
            if (!Core.TryBeginOp())
            {
                Log.Write("操作を断りました（続けて届いたため）");
                SendText(ns, 429, "Too Many Requests", "操作が続けて届いたため断りました。少し待ってからもう一度押してください。");
                return;
            }
            bool ok = false;
            string msg = "";
            try
            {
                if (req.Path == "/click")
                {
                    BtnDef b = Core.S.FindButton(req.Q("button"));
                    if (b == null) msg = "そのボタンはありません。";
                    else ok = Core.ExecuteButton(b, out msg);
                }
                else if (req.Path == "/tap")
                {
                    double fx, fy;
                    if (double.TryParse(req.Q("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out fx)
                        && double.TryParse(req.Q("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out fy))
                        ok = Core.Tap(fx, fy, out msg);
                    else msg = "x と y を 0〜1 で指定してください。";
                }
                else if (req.Path == "/watch/start")
                {
                    ok = Watcher.Start(out msg);
                    if (msg == null) msg = "";
                }
                else if (req.Path == "/watch/cancel")
                {
                    Watcher.Cancel();
                    ok = true;
                }
            }
            catch (Exception ex)
            {
                ok = false;
                msg = "操作に失敗しました: " + ex.Message;
                Log.Write(msg);
            }
            finally
            {
                Core.EndOp();
            }

            if (!ok)
            {
                if (msg.Length > 0) Log.Write("失敗: " + msg);
                SendText(ns, 400, "Bad Request", msg);
                return;
            }
            if (req.Q("back") == "1")
            {
                // 操作ページへ戻る前に、設定した時間だけ待つ
                Thread.Sleep(Core.S.DelayMs);
                Dictionary<string, string> h = new Dictionary<string, string>();
                h["Location"] = "/view?token=" + Uri.EscapeDataString(Core.S.Token);
                SendBytes(ns, 303, "See Other", "text/plain; charset=utf-8", new byte[0], h);
                return;
            }
            SendText(ns, 200, "OK", "ok");
        }

        // ---- 応答 ----
        static void SendText(NetworkStream ns, int code, string reason, string body)
        {
            SendBytes(ns, code, reason, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(body), null);
        }

        static void SendHtml(NetworkStream ns, string html)
        {
            SendBytes(ns, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html), null);
        }

        static void SendBytes(NetworkStream ns, int code, string reason, string type, byte[] body, Dictionary<string, string> extra)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 " + code + " " + reason + "\r\n");
            sb.Append("Content-Type: " + type + "\r\n");
            sb.Append("Content-Length: " + body.Length + "\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Referrer-Policy: no-referrer\r\n");
            if (extra != null) foreach (KeyValuePair<string, string> kv in extra) sb.Append(kv.Key + ": " + kv.Value + "\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(head, 0, head.Length);
            if (body.Length > 0) ns.Write(body, 0, body.Length);
            ns.Flush();
        }

        // ---- /view ページ ----
        static string Esc(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }

        static string BuildWatchFragment()
        {
            string tq = Uri.EscapeDataString(Core.S.Token);
            StringBuilder sb = new StringBuilder();
            if (Watcher.Running)
            {
                int sec = Watcher.RemainingSec;
                sb.Append("<div class=\"m on\">終了通知を監視中（残り "
                    + (sec / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (sec % 60).ToString("00", CultureInfo.InvariantCulture) + "）</div>");
                sb.Append("<form method=\"post\" action=\"/watch/cancel?back=1&amp;token=" + tq + "\"><button>監視をキャンセル</button></form>");
            }
            else if (Core.S.HasMark)
            {
                sb.Append("<div class=\"m\">終了通知は監視していません</div>");
                sb.Append("<form method=\"post\" action=\"/watch/start?back=1&amp;token=" + tq + "\"><button>終了通知の監視を開始</button></form>");
            }
            else
            {
                sb.Append("<div class=\"m\">終了通知の目印が未登録です（PC の設定画面で登録してください）</div>");
            }
            return sb.ToString();
        }

        static string BuildView()
        {
            string tq = Uri.EscapeDataString(Core.S.Token);
            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\">");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append("<meta name=\"referrer\" content=\"no-referrer\"><title>GbfRemote</title><style>");
            sb.Append("body{margin:0;padding-top:44px;background:#fff;color:#222;font:16px/1.4 -apple-system,'Hiragino Sans',sans-serif}");
            sb.Append("#s{display:block;width:100%;height:auto}");
            // Apple Watchではposition:fixedが効かないため、スクロール量に合わせて上部バーを移動させる。
            sb.Append("#bar{position:absolute;top:0;left:0;right:0;z-index:10;display:flex;gap:6px;box-sizing:border-box;height:44px;padding:4px;background:#fff;border-bottom:1px solid #bbb}");
            sb.Append("#r{flex:0 0 64px;box-sizing:border-box;height:36px;line-height:34px;text-align:center;background:#fff;border:1px solid #888;border-radius:6px;");
            sb.Append("color:#222;text-decoration:none;font-size:16px}");
            sb.Append(".topbtn{flex:1;margin:0}.topbtn button{height:36px;min-height:36px;font-size:16px}");
            sb.Append(".p{padding:8px}form{margin:0 0 8px}");
            sb.Append("button{width:100%;min-height:48px;font-size:18px;background:#f2f2f2;border:1px solid #999;border-radius:6px;color:#222}");
            sb.Append(".m{padding:4px 0;color:#555;font-size:14px}.on{color:#1a7f37}.ng{color:#b3261e}");
            sb.Append("</style></head><body>");

            List<BtnDef> list;
            lock (Core.S.Sync) { list = new List<BtnDef>(Core.S.Buttons); }
            BtnDef fullAuto = null;
            BtnDef urlButton = null;
            foreach (BtnDef b in list)
            {
                if (b.Id == "fullauto") fullAuto = b;
                if (urlButton == null && b.Type == "url") urlButton = b;
            }

            sb.Append("<div id=\"bar\"><a id=\"r\" href=\"/view?token=" + tq + "\">更新</a>");
            if (fullAuto != null)
            {
                string faLabel = "FA";
                if (fullAuto.Type == "click" && !fullAuto.HasPos) faLabel += "（未設定）";
                sb.Append("<form class=\"topbtn\" method=\"post\" action=\"/click?button=" + Uri.EscapeDataString(fullAuto.Id) + "&amp;back=1&amp;token=" + tq + "\"><button>" + faLabel + "</button></form>");
            }
            if (urlButton != null)
            {
                sb.Append("<form class=\"topbtn\" method=\"post\" action=\"/click?button=" + Uri.EscapeDataString(urlButton.Id) + "&amp;back=1&amp;token=" + tq + "\"><button>URL</button></form>");
            }
            sb.Append("</div>");
            sb.Append("<img id=\"s\" alt=\"\" src=\"/screenshot?token=" + tq + "&amp;t=" + Environment.TickCount + "\">");
            sb.Append("<div class=\"p\"><div id=\"w\">" + BuildWatchFragment() + "</div>");

            foreach (BtnDef b in list)
            {
                if ((fullAuto != null && b.Id == fullAuto.Id) || (urlButton != null && b.Id == urlButton.Id)) continue;
                string label = Esc(b.Name);
                if (b.Type == "click" && !b.HasPos) label += "（位置が未設定）";
                sb.Append("<form method=\"post\" action=\"/click?button=" + Uri.EscapeDataString(b.Id) + "&amp;back=1&amp;token=" + tq + "\"><button>" + label + "</button></form>");
            }
            sb.Append("</div>");

            // JavaScript は最小限：画像のタップ位置の送信と、画像・状態の取り直しだけ。自動更新や自動操作はしない。
            sb.Append("<script>");
            sb.Append("var T=\"" + tq + "\",i=document.getElementById(\"s\"),w=document.getElementById(\"w\");");
            sb.Append("function ld(){i.src=\"/screenshot?token=\"+T+\"&t=\"+Date.now();");
            sb.Append("var q=new XMLHttpRequest();q.open(\"GET\",\"/watch/status?token=\"+T);q.onload=function(){w.innerHTML=q.responseText};q.send()}");
            sb.Append("i.onclick=function(e){var r=i.getBoundingClientRect(),x=new XMLHttpRequest();");
            sb.Append("x.open(\"POST\",\"/tap?x=\"+((e.clientX-r.left)/r.width).toFixed(4)+\"&y=\"+((e.clientY-r.top)/r.height).toFixed(4)+\"&token=\"+T);");
            sb.Append("x.onload=function(){setTimeout(ld,1200)};x.send()};");
            sb.Append("document.getElementById(\"r\").onclick=function(e){e.preventDefault();ld()};");
            sb.Append("var bar=document.getElementById(\"bar\");function mv(){bar.style.transform=\"translateY(\"+(window.pageYOffset||document.documentElement.scrollTop||0)+\"px)\"}");
            sb.Append("window.onscroll=mv;setInterval(mv,100);mv();");
            sb.Append("</script></body></html>");
            return sb.ToString();
        }
    }
}
