using System;
using System.Windows.Forms;

namespace GbfRemote
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // 画面の座標を実際のピクセルで扱う（拡大表示の設定でもずれないように）
            try { Native.SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
