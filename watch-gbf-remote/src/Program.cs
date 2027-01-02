using System;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    static class Program
    {
        static string MonitorSignature()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Screen sc in Screen.AllScreens)
                sb.Append(sc.Bounds.X + ":" + sc.Bounds.Y + ":" + sc.Bounds.Width + ":" + sc.Bounds.Height + ";");
            return sb.ToString();
        }

        [STAThread]
        static void Main()
        {
            bool created;
            using (Mutex mutex = new Mutex(true, "GbfRemote-SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("GbfRemote はすでに起動しています。", "GbfRemote");
                    return;
                }

                try { Native.SetProcessDPIAware(); }
                catch (Exception) { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Logger.Log("予期しないエラー: " + e.Exception.GetType().Name);
                };

                AppSettings.Load();
                AppSettings s = AppSettings.Cur;

                // モニター構成が前回と違うときは、絶対座標で持っているゲーム画面範囲だけをリセットする。
                // （ボタン位置と目印は範囲に対する割合なので、そのまま使える）
                string sig = MonitorSignature();
                if (s.Monitors.Length > 0 && s.Monitors != sig && AppSettings.AreaValid(s.GetArea()))
                {
                    s.SetArea(System.Drawing.Rectangle.Empty);
                    s.LoadNotes.Add("モニターの構成が前回と違うため、ゲーム画面の範囲をリセットしました。「Chromeに合わせる」か「範囲を手動で指定」をやり直してください。");
                }
                s.Monitors = sig;
                s.Save();

                HttpServer server = new HttpServer();
                server.Start();
                Application.Run(new MainForm(server));
            }
        }
    }
}
