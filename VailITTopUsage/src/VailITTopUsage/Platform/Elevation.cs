using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace VailITTopUsage.Platform;

/// <summary>Administrator rights: checking for them and restarting with them (a UAC prompt).</summary>
internal static class Elevation
{
    public static bool IsAdministrator
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>
    /// Starts a new copy of the app as administrator. Returns false if the user said No at the UAC
    /// prompt (the current copy then carries on as a standard user).
    /// </summary>
    public static bool RestartAsAdministrator(IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            foreach (var a in args.Where(a => a != "--elevated")) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--elevated");   // stops a restart loop if elevation somehow fails
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)   // ERROR_CANCELLED: user clicked No
        {
            Log.Info("Administrator rights were declined at the UAC prompt; running as a standard user.");
            return false;
        }
    }
}
