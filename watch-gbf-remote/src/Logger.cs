using System;
using System.Collections.Generic;
using System.Globalization;

namespace GbfRemote
{
    // 画面に出すログ。合言葉・通知トピック名・URL は絶対にここへ渡さないこと。
    public static class Logger
    {
        static readonly List<string> lines = new List<string>();
        static readonly object sync = new object();

        public static event Action<string> Added;

        public static void Log(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message;
            lock (sync)
            {
                lines.Add(line);
                if (lines.Count > 500) lines.RemoveAt(0);
            }
            Action<string> h = Added;
            if (h != null)
            {
                try { h(line); }
                catch (Exception) { }
            }
        }

        public static string[] Snapshot()
        {
            lock (sync) { return lines.ToArray(); }
        }
    }

    public static class AppEvents
    {
        public static event Action Changed;

        public static void RaiseChanged()
        {
            Action h = Changed;
            if (h != null)
            {
                try { h(); }
                catch (Exception) { }
            }
        }
    }
}
