using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // 画面の座標を実際のピクセルで扱うため、最初に DPI 対応を宣言する
            Native.EnableDpiAwareness();

            bool created;
            using (Mutex mutex = new Mutex(true, "GbfRemoteSingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("すでに起動しています。", "グラブル リモコン");
                    return;
                }
                try
                {
                    // ntfy.sh は TLS 1.2 以上が必要
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | ServicePointManager.SecurityProtocol;
                }
                catch (Exception)
                {
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}
