using System;
using System.Threading;
using System.Windows.Forms;

namespace GbfRemote
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            // 画面の拡大率に関係なく、実際のピクセル座標で扱う
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool created;
            using (Mutex mutex = new Mutex(true, "GbfRemote_SingleInstance_47615", out created))
            {
                if (!created)
                {
                    MessageBox.Show("GbfRemote はすでに起動しています。", "GbfRemote");
                    return;
                }
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Log.Write("予期しないエラー: " + e.Exception.Message);
                };
                Application.Run(new MainForm());
            }
        }
    }
}
