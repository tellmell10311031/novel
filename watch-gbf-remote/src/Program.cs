using System;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Input.EnableDpiAwareness(); // フォームを作る前に呼ぶ（座標をピクセルのまま扱うため）
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
