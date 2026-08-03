using System;
using System.Windows.Forms;

namespace LastPickChecker
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            try { Native.SetProcessDPIAware(); }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    MessageBox.Show("Непредвиденная ошибка:\r\n\r\n" + e.ExceptionObject,
                        "LastPick Checker", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };

            Application.Run(new MainForm());
        }
    }
}
