using System;
using System.Windows.Forms;
using VailITTopDisk.Core;
using VailITTopDisk.UI;

namespace VailITTopDisk
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ErrorBox.Show(e.Exception);

            string path = SettingsLocation.Resolve(AppContext.BaseDirectory);
            AppInfo.Init(".NET 10 edition", new JsonSettingsStore(path));
            Application.Run(new MainForm());
        }
    }
}
