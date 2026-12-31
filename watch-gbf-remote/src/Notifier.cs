using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace GbfRemote
{
    // ntfy（https://ntfy.sh）へ通知を送る。失敗しても再送は最大 2 回まで。
    // トピック名は合言葉と同じ扱いなので、ログにも例外メッセージにも出さない。
    public class Notifier
    {
        private const int MaxRetries = 2;
        private readonly Settings settings;

        public Action<string> Log;

        public Notifier(Settings settings)
        {
            this.settings = settings;
        }

        private void Say(string text)
        {
            Action<string> log = Log;
            if (log != null) log(text);
        }

        private static string EncodeHeader(string text)
        {
            // HTTP ヘッダーに日本語を入れるための書き方（RFC 2047）。ntfy が対応している。
            return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";
        }

        // 送信に成功したら true。呼び出したスレッドで完了まで待つ。
        public bool Send(string title, string body)
        {
            string topic;
            lock (settings.Sync)
            {
                topic = settings.Topic;
            }
            if (topic.Length == 0)
            {
                Say("通知トピック名が空のため、通知を送れません。");
                return false;
            }
            string lastError = "";
            for (int attempt = 0; attempt <= MaxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    Say("通知を再送します（" + attempt + "/" + MaxRetries + "）");
                    Thread.Sleep(3000);
                }
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://ntfy.sh/" + topic);
                    req.Method = "POST";
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.UserAgent = "GbfRemote";
                    req.ContentType = "text/plain; charset=utf-8";
                    req.Headers["Title"] = EncodeHeader(title);
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream())
                    {
                        s.Write(data, 0, data.Length);
                    }
                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    {
                        if ((int)res.StatusCode >= 200 && (int)res.StatusCode < 300)
                        {
                            return true;
                        }
                        lastError = "応答コード " + (int)res.StatusCode;
                    }
                }
                catch (WebException ex)
                {
                    HttpWebResponse r = ex.Response as HttpWebResponse;
                    if (r != null)
                    {
                        lastError = "応答コード " + (int)r.StatusCode;
                        r.Close();
                    }
                    else
                    {
                        lastError = ex.Status.ToString();
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.GetType().Name;
                }
            }
            Say("通知の送信に失敗しました（" + lastError + "）。再送は上限に達したため止めます。");
            return false;
        }

        public void SendAsync(string title, string body, string doneMessage)
        {
            Thread t = new Thread(delegate ()
            {
                if (Send(title, body) && doneMessage != null) Say(doneMessage);
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
