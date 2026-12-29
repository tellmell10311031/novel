using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // 簡易 HTTP サーバー。1リクエストにつき操作は最大1回。自動実行の仕組みは持たない。
    public class RemoteServer
    {
        readonly AppSettings S;
        readonly Action<string> Log;
        TcpListener listener;
        Thread thread;
        volatile bool running;
        readonly object actLock = new object();
        long lastActTicks;

        public RemoteServer(AppSettings settings, Action<string> log)
        {
            S = settings;
            Log = log;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, S.Port);
            listener.Start();
            running = true;
            thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { break; }
                ThreadPool.QueueUserWorkItem(delegate(object o) { Handle((TcpClient)o); }, c);
            }
        }

        bool IsAllowed(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true; // Tailscale 100.64.0.0/10
            if (S.AllowLan)
            {
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
            }
            return false;
        }

        static bool SameText(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(q)) return d;
            foreach (string pair in q.Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string k = eq < 0 ? pair : pair.Substring(0, eq);
                string v = eq < 0 ? "" : pair.Substring(eq + 1);
                try
                {
                    d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                }
                catch (Exception) { }
            }
            return d;
        }

        void Handle(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = 5000;
                c.SendTimeout = 10000;
                IPAddress ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                NetworkStream ns = c.GetStream();

                // ヘッダーを読む
                MemoryStream ms = new MemoryStream();
                byte[] buf = new byte[2048];
                int headEnd = -1;
                while (headEnd < 0 && ms.Length < 16384)
                {
                    int n = ns.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    ms.Write(buf, 0, n);
                    byte[] all = ms.GetBuffer();
                    int len = (int)ms.Length;
                    for (int i = 3; i < len; i++)
                    {
                        if (all[i - 3] == 13 && all[i - 2] == 10 && all[i - 1] == 13 && all[i] == 10) { headEnd = i + 1; break; }
                    }
                }
                if (headEnd < 0) return;

                string head = Encoding.ASCII.GetString(ms.GetBuffer(), 0, headEnd);
                string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                string[] rl = lines[0].Split(' ');
                if (rl.Length < 2) return;
                string method = rl[0].ToUpperInvariant();
                string target = rl[1];
                Dictionary<string, string> headers = new Dictionary<string, string>();
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon > 0) headers[lines[i].Substring(0, colon).Trim().ToLowerInvariant()] = lines[i].Substring(colon + 1).Trim();
                }

                // 本文は使わないので読み捨てる
                int clen = 0;
                string cl;
                if (headers.TryGetValue("content-length", out cl)) int.TryParse(cl, out clen);
                int have = (int)ms.Length - headEnd;
                while (clen > have && clen < 65536)
                {
                    int n = ns.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    have += n;
                }

                string path = target;
                string query = "";
                int qm = target.IndexOf('?');
                if (qm >= 0) { path = target.Substring(0, qm); query = target.Substring(qm + 1); }
                Dictionary<string, string> q = ParseQuery(query);

                if (!IsAllowed(ip))
                {
                    Send(ns, 403, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("このアドレスからは使えません"));
                    Log("拒否（許可されていないアドレス）: " + ip);
                    return;
                }

                string token = null;
                q.TryGetValue("token", out token);
                if (string.IsNullOrEmpty(token) && headers.ContainsKey("x-token")) token = headers["x-token"];
                if (string.IsNullOrEmpty(token) && headers.ContainsKey("authorization"))
                {
                    string a = headers["authorization"];
                    if (a.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = a.Substring(7).Trim();
                }
                if (!SameText(token, S.Token))
                {
                    Send(ns, 401, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("合言葉が違います"));
                    Log("拒否（合言葉が違います）: " + ip);
                    return;
                }

                Route(ns, method, path, q);
            }
            catch (Exception)
            {
                // 切断などは無視
            }
            finally
            {
                try { c.Close(); } catch (Exception) { }
            }
        }

        void Route(NetworkStream ns, string method, string path, Dictionary<string, string> q)
        {
            if (path == "/ping" && method == "GET")
            {
                SendText(ns, 200, "ok");
                return;
            }
            if (path == "/screenshot" && method == "GET")
            {
                Rectangle r;
                lock (S.Sync)
                {
                    if (!S.HasRegion) { SendText(ns, 400, "ゲーム画面の範囲が未設定です"); return; }
                    r = S.Region;
                }
                byte[] jpg = Capture(r);
                Send(ns, 200, "image/jpeg", jpg);
                return;
            }
            if (path == "/view" && method == "GET")
            {
                Send(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(ViewPage()));
                return;
            }
            if (path == "/click")
            {
                if (method != "POST") { SendText(ns, 405, "POST で送ってください"); return; }
                string id;
                q.TryGetValue("button", out id);
                RemoteButton b = id == null ? null : S.Find(id);
                if (b == null) { SendText(ns, 404, "そのボタンはありません"); return; }
                int x, y;
                string target;
                lock (S.Sync) { x = b.X; y = b.Y; target = S.Target; }
                if (!b.IsKey && !b.HasPos) { SendText(ns, 400, "位置が未設定です"); return; }
                if (!TryAct()) { SendText(ns, 429, "操作の間隔が短すぎます"); return; }
                Log("操作: " + b.Name);
                if (b.IsKey) Native.PressF5(target); else Native.ClickOnce(target, x, y);
                SendText(ns, 200, "ok");
                return;
            }
            if (path == "/tap")
            {
                if (method != "POST") { SendText(ns, 405, "POST で送ってください"); return; }
                double rx, ry;
                string sx, sy;
                q.TryGetValue("x", out sx);
                q.TryGetValue("y", out sy);
                if (!double.TryParse(sx, NumberStyles.Float, CultureInfo.InvariantCulture, out rx) ||
                    !double.TryParse(sy, NumberStyles.Float, CultureInfo.InvariantCulture, out ry) ||
                    rx < 0 || rx > 1 || ry < 0 || ry > 1)
                {
                    SendText(ns, 400, "x と y は 0〜1 で指定してください");
                    return;
                }
                Rectangle r;
                string target;
                lock (S.Sync)
                {
                    if (!S.HasRegion) { SendText(ns, 400, "ゲーム画面の範囲が未設定です"); return; }
                    r = S.Region;
                    target = S.Target;
                }
                if (!TryAct()) { SendText(ns, 429, "操作の間隔が短すぎます"); return; }
                int px = r.X + (int)Math.Round(rx * (r.Width - 1));
                int py = r.Y + (int)Math.Round(ry * (r.Height - 1));
                Log("タップ: (" + rx.ToString("0.00", CultureInfo.InvariantCulture) + ", " + ry.ToString("0.00", CultureInfo.InvariantCulture) + ")");
                Native.ClickOnce(target, px, py);
                SendText(ns, 200, "ok");
                return;
            }
            SendText(ns, 404, "not found");
        }

        // 0.4秒以内の続けての操作は断る（二重タップ対策。連打しても操作は増えない）
        bool TryAct()
        {
            lock (actLock)
            {
                long now = DateTime.UtcNow.Ticks;
                if (now - lastActTicks < 4000000L) return false;
                lastActTicks = now;
                return true;
            }
        }

        static byte[] Capture(Rectangle r)
        {
            using (Bitmap bmp = new Bitmap(r.Width, r.Height))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
                }
                ImageCodecInfo codec = null;
                foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders())
                    if (ci.MimeType == "image/jpeg") codec = ci;
                using (MemoryStream o = new MemoryStream())
                {
                    if (codec != null)
                    {
                        EncoderParameters ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 75L);
                        bmp.Save(o, codec, ep);
                    }
                    else
                    {
                        bmp.Save(o, ImageFormat.Jpeg);
                    }
                    return o.ToArray();
                }
            }
        }

        static string Esc(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        string ViewPage()
        {
            StringBuilder sb = new StringBuilder();
            string t = Uri.EscapeDataString(S.Token);
            sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\">");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append("<title>リモコン</title><style>");
            sb.Append("body{margin:0;background:#fff;color:#222;font-family:sans-serif}");
            sb.Append("img{display:block;width:100%;height:auto}");
            sb.Append("button{width:100%;margin:0;padding:14px 0;font-size:16px;background:#f2f2f2;color:#222;border:1px solid #ccc}");
            sb.Append("</style></head><body>");
            sb.Append("<img id=\"i\" alt=\"画面\" src=\"/screenshot?token=" + t + "\">");
            lock (S.Sync)
            {
                foreach (RemoteButton b in S.Buttons)
                {
                    sb.Append("<button onclick=\"p('/click?button=" + Uri.EscapeDataString(b.Id) + "')\">" + Esc(b.Name) + "</button>");
                }
            }
            sb.Append("<button onclick=\"r()\">画面を更新</button>");
            sb.Append("<script>");
            sb.Append("var T='" + t + "',I=document.getElementById('i');");
            sb.Append("function r(){I.src='/screenshot?token='+T+'&t='+Date.now()}");
            sb.Append("function p(u){fetch(u+(u.indexOf('?')<0?'?':'&')+'token='+T,{method:'POST'}).then(function(){setTimeout(r,1200)})}");
            sb.Append("I.onclick=function(e){var b=I.getBoundingClientRect();p('/tap?x='+((e.clientX-b.left)/b.width)+'&y='+((e.clientY-b.top)/b.height))};");
            sb.Append("</script></body></html>");
            return sb.ToString();
        }

        static void SendText(NetworkStream ns, int code, string text)
        {
            Send(ns, code, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));
        }

        static void Send(NetworkStream ns, int code, string type, byte[] body)
        {
            string status = code == 200 ? "OK" : (code == 400 ? "Bad Request" : (code == 401 ? "Unauthorized" :
                (code == 403 ? "Forbidden" : (code == 404 ? "Not Found" : (code == 405 ? "Method Not Allowed" : "Too Many Requests")))));
            string h = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type +
                "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(h);
            ns.Write(hb, 0, hb.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }
}
