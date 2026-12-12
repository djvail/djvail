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
            // High-DPI mode comes from App.config (DpiAwareness = PerMonitorV2) and app.manifest.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ErrorBox.Show(e.Exception);

            string path = SettingsLocation.Resolve(AppDomain.CurrentDomain.BaseDirectory);
            AppInfo.Init(".NET Framework 4.8 edition", new JsonSettingsStore(path));
            Application.Run(new MainForm());
        }
    }
}
