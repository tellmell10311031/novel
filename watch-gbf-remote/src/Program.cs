using System;
using System.Windows.Forms;

namespace GbfRemote
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Native.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
