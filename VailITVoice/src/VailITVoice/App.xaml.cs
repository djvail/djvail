using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using VailITVoice.Models;
using VailITVoice.Storage;
using VailITVoice.Views;

namespace VailITVoice
{
    public partial class App : Application
    {
        public static AppSettings Settings { get; private set; } = new AppSettings();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnUiError;
            TaskScheduler.UnobservedTaskException += (s, a) => a.SetObserved();

            Settings = AppSettings.Load();

            var unlock = new UnlockWindow(Settings.DatabasePath);
            if (unlock.ShowDialog() != true || unlock.Database == null) { Shutdown(); return; }
            var db = unlock.Database;

            try
            {
                var (a, c) = db.Purge(Settings.AudioRetentionDays, Settings.ConversationRetentionDays);
                if (a + c > 0) System.Diagnostics.Debug.WriteLine($"Retention: removed audio of {a} lines, {c} conversations.");
            }
            catch { /* never block start-up on clean-up */ }

            var main = new MainWindow(db, Settings);
            MainWindow = main;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            if (Settings.StartMinimized) { main.WindowState = WindowState.Minimized; }
            main.Show();
        }

        void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.Message, "VailITVoice", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
