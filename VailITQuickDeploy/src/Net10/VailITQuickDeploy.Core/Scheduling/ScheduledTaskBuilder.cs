using System.Text;

namespace VailITQuickDeploy.Core.Scheduling;

/// <summary>What a Windows Scheduled Task should do and when.</summary>
public sealed class ScheduledTaskOptions
{
    /// <summary>Task Scheduler name; a backslash puts it in a folder, e.g. VailITQuickDeploy\NetInfo.</summary>
    public string TaskName { get; set; } = @"VailITQuickDeploy\NetInfo";

    /// <summary>The full path of VailITQuickDeploy.exe on the computer that runs the task.</summary>
    public string ExePath { get; set; } = Path.Combine(AppInfo.DefaultInstallFolder, AppInfo.ExeName);

    /// <summary>The VailITQuickDeploy command line, e.g. <c>netinfo --out "\\srv\share"</c>.</summary>
    public string Arguments { get; set; } = "netinfo";

    /// <summary>minute:N, hourly, hourly:N, daily, daily:N, weekly:MON,FRI, monthly:1, onstart, onlogon.</summary>
    public string Every { get; set; } = "daily";

    /// <summary>Start time HH:mm (for minute/hourly/daily/weekly/monthly).</summary>
    public string? StartTime { get; set; } = "02:00";

    /// <summary>SYSTEM (default), or DOMAIN\user. A user account is needed to write to a share the computer account cannot reach.</summary>
    public string RunAs { get; set; } = "SYSTEM";

    public string? RunAsPassword { get; set; }

    /// <summary>Wait a random 0..N minutes before each run so many servers don't hit a share at the same second.</summary>
    public int RandomDelayMinutes { get; set; }
}

/// <summary>
/// Builds schtasks.exe command lines. Use them as they are (copy into a deployment script or GPO), or let
/// 'VailITQuickDeploy.exe schedule' run them for you.
/// </summary>
public static class ScheduledTaskBuilder
{
    public const int MaxTaskRunLength = 261;   // schtasks /TR limit

    /// <summary>The value of /TR: the program and its arguments as one string.</summary>
    public static string BuildTaskRun(ScheduledTaskOptions o) => $"{Quote(o.ExePath)} {o.Arguments}".Trim();

    /// <summary>The schtasks arguments, one element per argument (not yet quoted).</summary>
    public static List<string> BuildCreateArguments(ScheduledTaskOptions o, bool hidePassword = false)
    {
        var args = new List<string> { "/Create", "/F", "/TN", o.TaskName, "/TR", BuildTaskRun(o) };
        string every = (o.Every ?? "daily").Trim().ToLowerInvariant();
        string kind = every, modifier = "";
        int colon = every.IndexOf(':');
        if (colon > 0) { kind = every[..colon]; modifier = every[(colon + 1)..]; }

        switch (kind)
        {
            case "minute": case "minutes":
                args.AddRange(["/SC", "MINUTE", "/MO", Number(modifier, 1, 1439, 15)]);
                break;
            case "hourly":
                args.AddRange(["/SC", "HOURLY", "/MO", Number(modifier, 1, 23, 1)]);
                break;
            case "daily":
                args.AddRange(["/SC", "DAILY", "/MO", Number(modifier, 1, 365, 1)]);
                break;
            case "weekly":
                args.AddRange(["/SC", "WEEKLY", "/D", modifier.Length == 0 ? "MON" : modifier.ToUpperInvariant()]);
                break;
            case "monthly":
                args.AddRange(["/SC", "MONTHLY", "/D", Number(modifier, 1, 31, 1)]);
                break;
            case "onstart":
                args.AddRange(["/SC", "ONSTART"]);
                break;
            case "onlogon":
                args.AddRange(["/SC", "ONLOGON"]);
                break;
            default:
                throw new ArgumentException($"Unknown schedule '{o.Every}'. Use minute:N, hourly[:N], daily[:N], weekly:MON,WED, monthly:DAY, onstart or onlogon.");
        }

        if (kind is not ("onstart" or "onlogon") && !string.IsNullOrWhiteSpace(o.StartTime))
        {
            if (!TimeOnly.TryParse(o.StartTime, out var t)) throw new ArgumentException($"'{o.StartTime}' is not a time (HH:mm).");
            args.AddRange(["/ST", t.ToString("HH:mm")]);
        }
        if (o.RandomDelayMinutes > 0 && kind is not ("minute" or "minutes" or "hourly"))
            args.AddRange(["/DELAY", $"{o.RandomDelayMinutes / 60:0000}:{o.RandomDelayMinutes % 60:00}"]);

        string ru = string.IsNullOrWhiteSpace(o.RunAs) ? "SYSTEM" : o.RunAs.Trim();
        args.AddRange(["/RU", ru]);
        if (!ru.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(o.RunAsPassword))
            args.AddRange(["/RP", hidePassword ? "<password>" : o.RunAsPassword]);
        args.AddRange(["/RL", "HIGHEST"]);
        return args;
    }

    public static List<string> BuildDeleteArguments(string taskName) => ["/Delete", "/F", "/TN", taskName];
    public static List<string> BuildRunArguments(string taskName) => ["/Run", "/TN", taskName];
    public static List<string> BuildQueryArguments(string taskName) => ["/Query", "/TN", taskName, "/V", "/FO", "LIST"];

    /// <summary>A command line you can paste into cmd.exe or PowerShell.</summary>
    public static string ToCommandLine(IEnumerable<string> args) =>
        "schtasks.exe " + string.Join(" ", args.Select(QuoteArgument));

    /// <summary>The same command lines, for a remote computer (schtasks /S).</summary>
    public static List<string> ForRemote(List<string> args, string computer)
    {
        var copy = new List<string>(args);
        copy.InsertRange(1, ["/S", computer]);
        return copy;
    }

    private static string Number(string text, int min, int max, int fallback) =>
        int.TryParse(text, out int n) ? Math.Clamp(n, min, max).ToString() : fallback.ToString();

    private static string Quote(string path) => path.Contains(' ') && !path.StartsWith('"') ? $"\"{path}\"" : path;

    /// <summary>
    /// Quotes one argument using the Windows (C runtime) rules - the same rules ProcessStartInfo.ArgumentList uses:
    /// wrap in quotes if needed, write a quote inside as \" and double the backslashes in front of a quote.
    /// </summary>
    public static string QuoteArgument(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; continue; }
            sb.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
