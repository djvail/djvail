using System.Diagnostics;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Core.Agent;

/// <summary>Installs and removes the service with sc.exe - locally, or on another server (sc \\server ...).</summary>
public static class ServiceControl
{
    public static List<List<string>> InstallCommands(string exePath, string? server = null)
    {
        string target = server is null ? "" : $@"\\{server}";
        List<List<string>> commands =
        [
            // The quotes must be stored IN the path (binPath= "\"C:\Program Files\...\"") or Windows has an
            // "unquoted service path" with spaces in it.
            ["create", AppInfo.ServiceName, "binPath=", $"\"\\\"{exePath}\\\"\"", "start=", "delayed-auto", "DisplayName=", AppInfo.ServiceDisplayName],
            ["description", AppInfo.ServiceName, AppInfo.ServiceDescription],
            // Restart after 1 minute if it ever stops unexpectedly; reset the failure count after a day.
            ["failure", AppInfo.ServiceName, "reset=", "86400", "actions=", "restart/60000/restart/60000/restart/60000"],
        ];
        if (target.Length > 0) foreach (var c in commands) c.Insert(0, target);
        return commands;
    }

    public static List<string> DeleteCommand(string? server = null) =>
        server is null ? ["delete", AppInfo.ServiceName] : [$@"\\{server}", "delete", AppInfo.ServiceName];

    /// <summary>Runs sc.exe and returns (exit code, output).</summary>
    public static (int ExitCode, string Output) RunSc(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // sc.exe has its own parser ("binPath= value"), so build the line by hand rather than with ArgumentList.
        psi.Arguments = string.Join(" ", args.Select(a => a.EndsWith('=') || a.StartsWith('"') ? a : ScheduledTaskBuilder.QuoteArgument(a)));
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output.Trim());
    }

    /// <summary>Runs schtasks.exe with the given arguments.</summary>
    public static (int ExitCode, string Output) RunSchtasks(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);   // .NET Core 2.1+: quoting is done for us
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output.Trim());
    }
}
