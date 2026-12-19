using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using VailITNetInfo.Cli;
using VailITNetInfo.Collection;
using VailITNetInfo.Reporting;
using SaveOptions = VailITNetInfo.Reporting.SaveOptions;

namespace VailITNetInfo.Scheduling;

public enum TaskTrigger { Daily, Weekly, Interval, Startup, Logon, NetworkChange }

/// <summary>The scheduled-task settings from the command line or the Schedule window.</summary>
public sealed class TaskOptions
{
    public const string DefaultTaskName = "VailITNetInfo";

    public string TaskName { get; set; } = DefaultTaskName;
    public List<TaskTrigger> Triggers { get; set; } = [TaskTrigger.Daily, TaskTrigger.Startup, TaskTrigger.NetworkChange];
    public TimeOnly Time { get; set; } = new(8, 0);
    public int EveryMinutes { get; set; } = 60;
    public DayOfWeek Day { get; set; } = DayOfWeek.Monday;

    /// <summary>SYSTEM (default), "user" for the signed-in user, or DOMAIN\name for a service account.</summary>
    public string RunAs { get; set; } = "SYSTEM";
    public string? XmlOutput { get; set; }

    internal bool ScheduleGiven { get; set; }
    internal bool RunAsGiven { get; set; }

    public bool RunsAsSystem => RunAs.Trim().ToUpperInvariant() is "SYSTEM" or "LOCALSYSTEM" or "NT AUTHORITY\\SYSTEM" or "S-1-5-18";
    public bool RunsAsCurrentUser => RunAs.Trim().ToLowerInvariant() is "user" or "me" or "current" or "currentuser";
    public bool NeedsPassword => !RunsAsSystem && !RunsAsCurrentUser;

    /// <summary>Only an administrator can create tasks that run as someone else or at start-up.</summary>
    public bool NeedsAdministrator => !RunsAsCurrentUser || Triggers.Contains(TaskTrigger.Startup);

    public static List<TaskTrigger> ParseTriggers(string text)
    {
        var list = new List<TaskTrigger>();
        foreach (var part in text.Split([',', ';', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            list.Add(part.ToLowerInvariant() switch
            {
                "daily" => TaskTrigger.Daily,
                "weekly" => TaskTrigger.Weekly,
                "hourly" or "interval" or "minutes" => TaskTrigger.Interval,
                "startup" or "boot" or "onstart" => TaskTrigger.Startup,
                "logon" or "onlogon" => TaskTrigger.Logon,
                "networkchange" or "network" or "onnetworkchange" => TaskTrigger.NetworkChange,
                _ => throw new FormatException(
                    $"Schedule '{part}' is not known. Use daily, weekly, hourly, interval, startup, logon or networkchange."),
            });
        }
        return list.Count > 0 ? list.Distinct().ToList() : throw new FormatException("/schedule needs at least one entry.");
    }

    public static DayOfWeek ParseDay(string text)
    {
        foreach (var day in Enum.GetValues<DayOfWeek>())
            if (day.ToString().StartsWith(text.Trim(), StringComparison.OrdinalIgnoreCase) && text.Trim().Length >= 2)
                return day;
        throw new FormatException($"/day:{text} is not a day of the week. Use Mon, Tue, Wed, Thu, Fri, Sat or Sun.");
    }
}

/// <summary>
/// Creates, removes and inspects the Windows scheduled task, using schtasks.exe and a task XML file.
/// </summary>
/// <remarks>
/// The XML route (rather than schtasks /SC ... /TR ...) is used because it allows several triggers
/// in one task, an event trigger for network changes, and arguments longer than 261 characters.
/// The same XML can be exported with /task:xml and deployed with Group Policy.
/// </remarks>
public static class ScheduledTask
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>The program's own path (what the task runs).</summary>
    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VailITNetInfo.exe");

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>The arguments the task passes to VailITNetInfo.exe each time it runs.</summary>
    public static string BuildRunArguments(SaveOptions s, string? logPath, List<string> notes) =>
        string.Join(" ", ["/save", "/quiet", .. SaveArguments(s, logPath, notes)]);

    /// <summary>The command line that creates this task (shown in the Schedule window, ready to copy).</summary>
    public static string BuildCreateArguments(TaskOptions t, SaveOptions s, string? logPath, List<string> notes)
    {
        var args = new List<string> { "/task:create" };
        if (!string.Equals(t.TaskName, TaskOptions.DefaultTaskName, StringComparison.OrdinalIgnoreCase))
            args.Add("/taskname:" + Quote(t.TaskName));
        args.Add("/schedule:" + string.Join(",", t.Triggers.Select(x => x.ToString().ToLowerInvariant())));
        if (t.Triggers.Contains(TaskTrigger.Daily) || t.Triggers.Contains(TaskTrigger.Weekly))
            args.Add($"/time:{t.Time:HH:mm}");
        if (t.Triggers.Contains(TaskTrigger.Weekly))
            args.Add("/day:" + t.Day.ToString()[..3]);
        if (t.Triggers.Contains(TaskTrigger.Interval))
            args.Add("/every:" + t.EveryMinutes);
        if (!t.RunsAsSystem)
            args.Add("/runas:" + Quote(t.RunAs));
        args.AddRange(SaveArguments(s, logPath, notes));
        return string.Join(" ", args);
    }

    private static List<string> SaveArguments(SaveOptions s, string? logPath, List<string> notes)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.Path))
            args.Add("/path:" + Quote(ForTask(s.Path, notes)));
        if (!string.Equals(s.Name, SaveOptions.DefaultName, StringComparison.OrdinalIgnoreCase))
            args.Add("/name:" + Quote(s.Name));
        if (s.Formats is not [ReportFormat.Text])
            args.Add("/format:" + CommandLine.FormatList(s.Formats));
        if (s.ChangesOnly) args.Add("/changesonly");
        if (s.History) args.Add("/history");
        if (s.History && s.Keep != 30) args.Add("/keep:" + s.Keep);
        if (s.ChangeLog) args.Add("/changelog");
        if (s.Retries != 2) args.Add("/retries:" + s.Retries);
        if (logPath is null) args.Add("/log:none");
        else if (!string.Equals(logPath, Log.DefaultPath, StringComparison.OrdinalIgnoreCase))
            args.Add("/log:" + Quote(ForTask(logPath, notes)));
        return args;
    }

    /// <summary>A full path the task can use: no relative paths, and no mapped drive letters
    /// (they do not exist in the session a scheduled task runs in).</summary>
    private static string ForTask(string path, List<string> notes)
    {
        var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        var unc = ToUncPath(full);
        if (!string.Equals(unc, full, StringComparison.OrdinalIgnoreCase))
            notes.Add($"{full} is on a mapped drive, so the task uses {unc} (scheduled tasks do not see mapped drives).");
        return unc;
    }

    /// <summary>Turns Z:\folder into \\server\share\folder when Z: is a mapped network drive.</summary>
    public static string ToUncPath(string path)
    {
        if (path.Length < 2 || path[1] != ':' || path.StartsWith(@"\\"))
            return path;
        try
        {
            var buffer = new char[1024];
            var length = buffer.Length;
            if (NativeMethods.WNetGetConnection(path[..2], buffer, ref length) == NativeMethods.ErrorSuccess)
            {
                var share = new string(buffer).TrimEnd('\0');
                return share.TrimEnd('\\') + path[2..];
            }
        }
        catch (Exception)
        {
            // mpr.dll missing (Server Core) or not a network drive: keep the path as it is.
        }
        return path;
    }

    /// <summary>Quotes one argument the way Windows programs split command lines (CommandLineToArgvW).</summary>
    public static string Quote(string value)
    {
        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '"']) < 0)
            return value;
        var text = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\') { backslashes++; continue; }
            text.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        return text.Append('\\', backslashes * 2).Append('"').ToString();
    }

    /// <summary>The full task definition, in Task Scheduler's XML format.</summary>
    public static string BuildXml(TaskOptions t, string exePath, string arguments)
    {
        var start = DateTime.Today.Add(t.Time.ToTimeSpan()).ToString("yyyy-MM-dd'T'HH:mm:ss");
        var triggers = new XElement(Ns + "Triggers");
        foreach (var trigger in t.Triggers)
        {
            triggers.Add(trigger switch
            {
                TaskTrigger.Daily => new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", start),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByDay", new XElement(Ns + "DaysInterval", 1))),

                TaskTrigger.Weekly => new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", start),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByWeek",
                        new XElement(Ns + "DaysOfWeek", new XElement(Ns + t.Day.ToString())),
                        new XElement(Ns + "WeeksInterval", 1))),

                TaskTrigger.Interval => new XElement(Ns + "TimeTrigger",
                    new XElement(Ns + "Repetition",
                        new XElement(Ns + "Interval", $"PT{t.EveryMinutes}M"),
                        new XElement(Ns + "StopAtDurationEnd", "false")),
                    new XElement(Ns + "StartBoundary", start),
                    new XElement(Ns + "Enabled", "true")),

                // Wait a little after start-up so the network (and any share) is ready.
                TaskTrigger.Startup => new XElement(Ns + "BootTrigger",
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Delay", "PT2M")),

                TaskTrigger.Logon => new XElement(Ns + "LogonTrigger",
                    new XElement(Ns + "Enabled", "true"),
                    t.RunsAsCurrentUser ? new XElement(Ns + "UserId", CurrentUserName()) : null,
                    new XElement(Ns + "Delay", "PT1M")),

                // "Network connected" / "Network disconnected" events. The delay lets a burst of
                // events (and DHCP) settle; the task then runs once.
                _ => new XElement(Ns + "EventTrigger",
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Subscription",
                        "<QueryList><Query Id=\"0\" Path=\"Microsoft-Windows-NetworkProfile/Operational\">" +
                        "<Select Path=\"Microsoft-Windows-NetworkProfile/Operational\">" +
                        "*[System[(EventID=10000 or EventID=10001)]]</Select></Query></QueryList>"),
                    new XElement(Ns + "Delay", "PT30S")),
            });
        }

        var principal = new XElement(Ns + "Principal", new XAttribute("id", "Author"));
        if (t.RunsAsSystem)
        {
            principal.Add(new XElement(Ns + "UserId", "S-1-5-18"),
                          new XElement(Ns + "RunLevel", "HighestAvailable"));
        }
        else
        {
            principal.Add(new XElement(Ns + "UserId", t.RunsAsCurrentUser ? CurrentUserName() : t.RunAs.Trim()),
                          new XElement(Ns + "LogonType", t.RunsAsCurrentUser ? "InteractiveToken" : "Password"),
                          new XElement(Ns + "RunLevel", "LeastPrivilege"));
        }

        var document = new XDocument(
            new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", "VailITNetInfo"),
                    new XElement(Ns + "Description",
                        "Saves this computer's network settings with VailITNetInfo, so changes are recorded.")),
                triggers,
                new XElement(Ns + "Principals", principal),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    new XElement(Ns + "StartWhenAvailable", "true"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "false"),
                        new XElement(Ns + "RestartOnIdle", "false")),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "false"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT10M"),
                    new XElement(Ns + "Priority", 7)),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", exePath),
                        new XElement(Ns + "Arguments", arguments),
                        new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(exePath))))));

        // XDocument.ToString() leaves out the declaration; a StringWriter is UTF-16, matching it.
        using var writer = new StringWriter();
        document.Save(writer);
        return writer.ToString();
    }

    private static string CurrentUserName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }

    /// <summary>Registers (or replaces) the task. Returns schtasks' exit code and output.</summary>
    public static (int ExitCode, string Output) Create(TaskOptions t, string xml)
    {
        var file = Path.Combine(Path.GetTempPath(), $"VailITNetInfo-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            var args = $"/Create /TN {Quote(t.TaskName)} /XML {Quote(file)} /F";
            if (!t.NeedsPassword)
                return RunSchtasks(args);

            // A password is needed. schtasks asks for it in its own window, so the password
            // never passes through this program, the command line or the log.
            var window = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = $"/c \"\"{Path.Combine(Environment.SystemDirectory, "schtasks.exe")}\" {args} /RU {Quote(t.RunAs.Trim())} /RP * & echo. & pause\"",
                UseShellExecute = true,
            });
            window?.WaitForExit();
            var check = RunSchtasks($"/Query /TN {Quote(t.TaskName)}");
            return check.ExitCode == 0
                ? (0, $"SUCCESS: The scheduled task \"{t.TaskName}\" was created.")
                : (1, "The task was not created (wrong password, or the window was closed).");
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    public static (int ExitCode, string Output) Delete(string taskName) => RunSchtasks($"/Delete /TN {Quote(taskName)} /F");

    public static (int ExitCode, string Output) Query(string taskName) => RunSchtasks($"/Query /TN {Quote(taskName)} /V /FO LIST");

    public static (int ExitCode, string Output) Run(string taskName) => RunSchtasks($"/Run /TN {Quote(taskName)}");

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, (output + error.Result).Trim());
    }
}
