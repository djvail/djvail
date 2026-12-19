using VailITNotes.Core;
using VailITNotes.Core.Data;
using VailITNotes.Dialogs;
using VailITNotes.UI;

namespace VailITNotes;

internal static class Program
{
    private const string MutexName = @"Local\VailITNotes.SingleInstance";
    private const string ActivateEventName = @"Local\VailITNotes.Activate";

    [STAThread]
    private static int Main()
    {
        // One copy per Windows user: starting it again brings the running copy forward.
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool firstInstance);
        if (!firstInstance)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ActivateEventName);
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }
            return 0;
        }
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError(e.ExceptionObject as Exception);

        AppSettings settings = AppSettings.Load();
        Theme.SetCurrent(settings.Theme);

        NoteVault vault;
        try
        {
            vault = new NoteVault(settings.ResolvedVaultPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show("The note vault could not be opened:\n\n" + settings.ResolvedVaultPath + "\n\n" + ex.Message,
                "VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        using (vault)
        {
            using (PasswordDialog dlg = vault.IsInitialized ? PasswordDialog.ForUnlock(vault) : PasswordDialog.ForCreate(vault))
            {
                if (dlg.ShowDialog() != DialogResult.OK || !vault.IsUnlocked)
                    return 0;
            }

            using var app = new NotesApp(settings, vault, activate);
            app.Start();
            Application.Run(app);
        }
        return 0;
    }

    private static void ShowError(Exception ex)
    {
        LogError(ex);
        MessageBox.Show("Something went wrong:\n\n" + ex.Message + "\n\nYour notes are saved automatically. Details were written to error.log in "
            + AppSettings.DataFolder, "VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    /// <summary>Writes the error (never note text) to %APPDATA%\VailITNotes\error.log.</summary>
    private static void LogError(Exception? ex)
    {
        if (ex is null)
            return;
        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            string path = Path.Combine(AppSettings.DataFolder, "error.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                File.Delete(path);
            File.AppendAllText(path, $"[{DateTime.Now:u}] {ex.GetType().FullName}: {ex.Message}\r\n{ex.StackTrace}\r\n\r\n");
        }
        catch
        {
        }
    }
}
