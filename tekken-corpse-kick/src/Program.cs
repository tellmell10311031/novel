using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try
            {
                // 画面の拡大表示（125% など）でも、キャプチャ位置がずれないようにする
                SetProcessDPIAware();
            }
            catch (Exception)
            {
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("予期しないエラーが起きました：\r\n" + e.Exception.Message, "鉄拳8 死体蹴り率記録");
            };
            Application.Run(new MainForm());
        }
    }
}
