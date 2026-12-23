using System;
using System.Windows.Forms;

namespace VailITQuickDeploy.Manager
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // The two classic calls (in .NET 10: ApplicationConfiguration.Initialize()).
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(e.Exception.Message, "VailITQuickDeploy Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);

            Application.Run(new MainForm());
        }
    }
}
