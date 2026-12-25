using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TekkenCorpseKick
{
    /// <summary>
    /// 共有先（Google Apps Script の Web アプリ）との通信。
    /// アプリが使うのは「1件追記 (add)」と「相手ごとの合計を見る (summary)」だけ。
    /// </summary>
    public static class Sharer
    {
        static string Post(string url, Dictionary<string, string> form, out string error)
        {
            error = null;
            try
            {
                // 古い Windows でも TLS 1.2 で接続できるようにする
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)(3072 | 768);

                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string> kv in form)
                {
                    if (sb.Length > 0) sb.Append('&');
                    sb.Append(Uri.EscapeDataString(kv.Key));
                    sb.Append('=');
                    sb.Append(Uri.EscapeDataString(kv.Value ?? ""));
                }
                byte[] body = Encoding.UTF8.GetBytes(sb.ToString());

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.ContentLength = body.Length;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                req.AllowAutoRedirect = true; // Apps Script は結果を 302 で返す
                req.UserAgent = "TekkenCorpseKick";
                using (Stream rs = req.GetRequestStream())
                {
                    rs.Write(body, 0, body.Length);
                }
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        static string ErrorOf(string text)
        {
            Match m = Regex.Match(text ?? "", "\"error\"\\s*:\\s*\"([^\"]*)\"");
            if (m.Success)
            {
                if (m.Groups[1].Value == "auth") return "共有キーが違います";
                return m.Groups[1].Value;
            }
            return "共有先から想定外の返事がありました（URLを確認してください）";
        }

        static bool IsOk(string text)
        {
            return text != null && Regex.IsMatch(text, "\"ok\"\\s*:\\s*true");
        }

        /// <summary>記録を1件送る。成功（サーバー側で無視された場合も含む）で true。</summary>
        public static bool Send(string url, string key, string clientId, Rec r, out string error)
        {
            Dictionary<string, string> f = new Dictionary<string, string>();
            f["action"] = "add";
            f["key"] = key;
            f["client"] = clientId;
            f["rid"] = r.Rid;
            f["id"] = r.Id;
            f["kicked"] = r.Kicked ? "1" : "0";
            f["ts"] = r.TimeMs.ToString();
            string err;
            string text = Post(url, f, out err);
            if (text == null) { error = err; return false; }
            if (IsOk(text)) { error = null; return true; }
            error = ErrorOf(text);
            return false;
        }

        /// <summary>全体の記録（相手ごとの対戦数・死体蹴り回数）を取得する。</summary>
        public static bool Summary(string url, string key, string id, out int games, out int kicks, out string error)
        {
            games = 0;
            kicks = 0;
            Dictionary<string, string> f = new Dictionary<string, string>();
            f["action"] = "summary";
            f["key"] = key;
            f["id"] = id;
            string err;
            string text = Post(url, f, out err);
            if (text == null) { error = err; return false; }
            if (!IsOk(text)) { error = ErrorOf(text); return false; }
            Match g = Regex.Match(text, "\"games\"\\s*:\\s*(\\d+)");
            Match k = Regex.Match(text, "\"kicks\"\\s*:\\s*(\\d+)");
            if (g.Success) games = int.Parse(g.Groups[1].Value);
            if (k.Success) kicks = int.Parse(k.Groups[1].Value);
            error = null;
            return true;
        }
    }
}
