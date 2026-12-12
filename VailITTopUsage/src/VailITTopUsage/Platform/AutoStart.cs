using System.Diagnostics;
using Microsoft.Win32;

namespace VailITTopUsage.Platform;

/// <summary>
/// "Start with Windows".
///
/// As a standard user: a value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run (no admin needed).
/// When General > Elevation is Always: a scheduled task "VailITTopUsage" that runs at sign-in with the
/// highest privileges, so there is no UAC prompt at every sign-in. Creating that task needs admin rights,
/// so it is done the first time the app runs elevated.
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "VailITTopUsage";

    public static void Apply(AppSettings settings)
    {
        try
        {
            string exe = Environment.ProcessPath!;
            string command = $"\"{exe}\" --minimized";
            bool wantTask = settings.General.StartWithWindows && settings.General.Elevation == ElevationMode.Always;
            bool admin = Elevation.IsAdministrator;

            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (settings.General.StartWithWindows && !(wantTask && admin))
            {
                if (run.GetValue(Name) as string != command) run.SetValue(Name, command);
            }
            else
            {
                run.DeleteValue(Name, throwOnMissingValue: false);
            }

            if (admin)
            {
                if (wantTask)
                    Schtasks($"/Create /F /TN \"{Name}\" /SC ONLOGON /RL HIGHEST /DELAY 0000:30 /TR \"\\\"{exe}\\\" --minimized\"");
                else if (TaskExists())
                    Schtasks($"/Delete /F /TN \"{Name}\"");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not update Start with Windows: {ex.Message}");
        }
    }

    private static bool TaskExists() => Schtasks($"/Query /TN \"{Name}\"") == 0;

    private static int Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.WaitForExit(10_000);
        return p.ExitCode;
    }
}
