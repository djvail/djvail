using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using VailITNetInfo.Cli;
using VailITNetInfo.Collection;
using VailITNetInfo.Reporting;
using SaveOptions = VailITNetInfo.Reporting.SaveOptions;

namespace VailITNetInfo.Scheduling
{
    public enum TaskTrigger { Daily, Weekly, Interval, Startup, Logon, NetworkChange }

    /// <summary>The scheduled-task settings from the command line or the Schedule window.</summary>
    public sealed class TaskOptions
    {
        public const string DefaultTaskName = "VailITNetInfo";

        public TaskOptions()
        {
            TaskName = DefaultTaskName;
            Triggers = new List<TaskTrigger> { TaskTrigger.Daily, TaskTrigger.Startup, TaskTrigger.NetworkChange };
            Time = new TimeSpan(8, 0, 0);
            EveryMinutes = 60;
            Day = DayOfWeek.Monday;
            RunAs = "SYSTEM";
        }

        public string TaskName { get; set; }
        public List<TaskTrigger> Triggers { get; set; }

        /// <summary>Time of day. (.NET 6+ has a TimeOnly type for this; the Framework uses TimeSpan.)</summary>
        public TimeSpan Time { get; set; }
        public int EveryMinutes { get; set; }
        public DayOfWeek Day { get; set; }

        /// <summary>SYSTEM (default), "user" for the signed-in user, or DOMAIN\name for a service account.</summary>
        public string RunAs { get; set; }
        public string XmlOutput { get; set; }

        internal bool ScheduleGiven { get; set; }
        internal bool RunAsGiven { get; set; }

        public bool RunsAsSystem
        {
            get
            {
                var r = RunAs.Trim().ToUpperInvariant();
                return r == "SYSTEM" || r == "LOCALSYSTEM" || r == @"NT AUTHORITY\SYSTEM" || r == "S-1-5-18";
            }
        }

        public bool RunsAsCurrentUser
        {
            get
            {
                var r = RunAs.Trim().ToLowerInvariant();
                return r == "user" || r == "me" || r == "current" || r == "currentuser";
            }
        }

        public bool NeedsPassword { get { return !RunsAsSystem && !RunsAsCurrentUser; } }

        /// <summary>Only an administrator can create tasks that run as someone else or at start-up.</summary>
        public bool NeedsAdministrator { get { return !RunsAsCurrentUser || Triggers.Contains(TaskTrigger.Startup); } }

        public static List<TaskTrigger> ParseTriggers(string text)
        {
            var list = new List<TaskTrigger>();
            foreach (var part in text.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim().ToLowerInvariant()))
            {
                switch (part)
                {
                    case "daily": list.Add(TaskTrigger.Daily); break;
                    case "weekly": list.Add(TaskTrigger.Weekly); break;
                    case "hourly": case "interval": case "minutes": list.Add(TaskTrigger.Interval); break;
                    case "startup": case "boot": case "onstart": list.Add(TaskTrigger.Startup); break;
                    case "logon": case "onlogon": list.Add(TaskTrigger.Logon); break;
                    case "networkchange": case "network": case "onnetworkchange": list.Add(TaskTrigger.NetworkChange); break;
                    case "": break;
                    default:
                        throw new FormatException("Schedule '" + part +
                            "' is not known. Use daily, weekly, hourly, interval, startup, logon or networkchange.");
                }
            }
            if (list.Count == 0)
                throw new FormatException("/schedule needs at least one entry.");
            return list.Distinct().ToList();
        }

        public static TimeSpan ParseTime(string text)
        {
            DateTime time;
            if (DateTime.TryParseExact(text.Trim(), new[] { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                return time.TimeOfDay;
            throw new FormatException("/time:" + text + " is not a time. Use 24-hour HH:mm, for example /time:07:30.");
        }

        public static DayOfWeek ParseDay(string text)
        {
            var t = text.Trim();
            foreach (DayOfWeek day in Enum.GetValues(typeof(DayOfWeek)))
                if (t.Length >= 2 && day.ToString().StartsWith(t, StringComparison.OrdinalIgnoreCase))
                    return day;
            throw new FormatException("/day:" + text + " is not a day of the week. Use Mon, Tue, Wed, Thu, Fri, Sat or Sun.");
        }
    }

    /// <summary>The exit code and text output of schtasks.exe.</summary>
    public sealed class CommandResult
    {
        public CommandResult(int exitCode, string output)
        {
            ExitCode = exitCode;
            Output = output;
        }

        public int ExitCode { get; private set; }
        public string Output { get; private set; }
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

        /// <summary>The program's own path (what the task runs). .NET 6+ has Environment.ProcessPath for this.</summary>
        public static string ExecutablePath
        {
            get
            {
                using (var process = Process.GetCurrentProcess())
                    return process.MainModule.FileName;
            }
        }

        public static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>The arguments the task passes to VailITNetInfo.exe each time it runs.</summary>
        public static string BuildRunArguments(SaveOptions s, string logPath, List<string> notes)
        {
            var args = new List<string> { "/save", "/quiet" };
            args.AddRange(SaveArguments(s, logPath, notes));
            return string.Join(" ", args);
        }

        /// <summary>The command line that creates this task (shown in the Schedule window, ready to copy).</summary>
        public static string BuildCreateArguments(TaskOptions t, SaveOptions s, string logPath, List<string> notes)
        {
            var args = new List<string> { "/task:create" };
            if (!string.Equals(t.TaskName, TaskOptions.DefaultTaskName, StringComparison.OrdinalIgnoreCase))
                args.Add("/taskname:" + Quote(t.TaskName));
            args.Add("/schedule:" + string.Join(",", t.Triggers.Select(x => x.ToString().ToLowerInvariant())));
            if (t.Triggers.Contains(TaskTrigger.Daily) || t.Triggers.Contains(TaskTrigger.Weekly))
                args.Add("/time:" + t.Time.ToString(@"hh\:mm"));
            if (t.Triggers.Contains(TaskTrigger.Weekly))
                args.Add("/day:" + t.Day.ToString().Substring(0, 3));
            if (t.Triggers.Contains(TaskTrigger.Interval))
                args.Add("/every:" + t.EveryMinutes);
            if (!t.RunsAsSystem)
                args.Add("/runas:" + Quote(t.RunAs));
            args.AddRange(SaveArguments(s, logPath, notes));
            return string.Join(" ", args);
        }

        private static List<string> SaveArguments(SaveOptions s, string logPath, List<string> notes)
        {
            var args = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.Path))
                args.Add("/path:" + Quote(ForTask(s.Path, notes)));
            if (!string.Equals(s.Name, SaveOptions.DefaultName, StringComparison.OrdinalIgnoreCase))
                args.Add("/name:" + Quote(s.Name));
            if (!(s.Formats.Count == 1 && s.Formats[0] == ReportFormat.Text))
                args.Add("/format:" + CommandLine.FormatList(s.Formats));
            if (s.ChangesOnly) args.Add("/changesonly");
            if (s.History) args.Add("/history");
            if (s.History && s.Keep != 30) args.Add("/keep:" + s.Keep);
            if (s.ChangeLog) args.Add("/changelog");
            if (s.Retries != 2) args.Add("/retries:" + s.Retries);
            if (logPath == null) args.Add("/log:none");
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
                notes.Add(full + " is on a mapped drive, so the task uses " + unc + " (scheduled tasks do not see mapped drives).");
            return unc;
        }

        /// <summary>Turns Z:\folder into \\server\share\folder when Z: is a mapped network drive.</summary>
        public static string ToUncPath(string path)
        {
            if (path.Length < 2 || path[1] != ':' || path.StartsWith(@"\\"))
                return path;
            try
            {
                var buffer = new StringBuilder(1024);
                var length = buffer.Capacity;
                if (NativeMethods.WNetGetConnection(path.Substring(0, 2), buffer, ref length) == NativeMethods.ErrorSuccess)
                    return buffer.ToString().TrimEnd('\\') + path.Substring(2);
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
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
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
            var start = DateTime.Today.Add(t.Time).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            var triggers = new XElement(Ns + "Triggers");
            foreach (var trigger in t.Triggers)
            {
                switch (trigger)
                {
                    case TaskTrigger.Daily:
                        triggers.Add(new XElement(Ns + "CalendarTrigger",
                            new XElement(Ns + "StartBoundary", start),
                            new XElement(Ns + "Enabled", "true"),
                            new XElement(Ns + "ScheduleByDay", new XElement(Ns + "DaysInterval", 1))));
                        break;

                    case TaskTrigger.Weekly:
                        triggers.Add(new XElement(Ns + "CalendarTrigger",
                            new XElement(Ns + "StartBoundary", start),
                            new XElement(Ns + "Enabled", "true"),
                            new XElement(Ns + "ScheduleByWeek",
                                new XElement(Ns + "DaysOfWeek", new XElement(Ns + t.Day.ToString())),
                                new XElement(Ns + "WeeksInterval", 1))));
                        break;

                    case TaskTrigger.Interval:
                        triggers.Add(new XElement(Ns + "TimeTrigger",
                            new XElement(Ns + "Repetition",
                                new XElement(Ns + "Interval", "PT" + t.EveryMinutes + "M"),
                                new XElement(Ns + "StopAtDurationEnd", "false")),
                            new XElement(Ns + "StartBoundary", start),
                            new XElement(Ns + "Enabled", "true")));
                        break;

                    case TaskTrigger.Startup:
                        // Wait a little after start-up so the network (and any share) is ready.
                        triggers.Add(new XElement(Ns + "BootTrigger",
                            new XElement(Ns + "Enabled", "true"),
                            new XElement(Ns + "Delay", "PT2M")));
                        break;

                    case TaskTrigger.Logon:
                        triggers.Add(new XElement(Ns + "LogonTrigger",
                            new XElement(Ns + "Enabled", "true"),
                            t.RunsAsCurrentUser ? new XElement(Ns + "UserId", CurrentUserName()) : null,
                            new XElement(Ns + "Delay", "PT1M")));
                        break;

                    default:
                        // "Network connected" / "Network disconnected" events. The delay lets a burst of
                        // events (and DHCP) settle; the task then runs once.
                        triggers.Add(new XElement(Ns + "EventTrigger",
                            new XElement(Ns + "Enabled", "true"),
                            new XElement(Ns + "Subscription",
                                "<QueryList><Query Id=\"0\" Path=\"Microsoft-Windows-NetworkProfile/Operational\">" +
                                "<Select Path=\"Microsoft-Windows-NetworkProfile/Operational\">" +
                                "*[System[(EventID=10000 or EventID=10001)]]</Select></Query></QueryList>"),
                            new XElement(Ns + "Delay", "PT30S")));
                        break;
                }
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
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                document.Save(writer);
                return writer.ToString();
            }
        }

        private static string CurrentUserName()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return identity.Name;
        }

        /// <summary>Registers (or replaces) the task. Returns schtasks' exit code and output.</summary>
        public static CommandResult Create(TaskOptions t, string xml)
        {
            var file = Path.Combine(Path.GetTempPath(), "VailITNetInfo-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, xml, Encoding.Unicode);
            try
            {
                var args = "/Create /TN " + Quote(t.TaskName) + " /XML " + Quote(file) + " /F";
                if (!t.NeedsPassword)
                    return RunSchtasks(args);

                // A password is needed. schtasks asks for it in its own window, so the password
                // never passes through this program, the command line or the log.
                var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
                using (var window = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    Arguments = "/c \"\"" + schtasks + "\" " + args + " /RU " + Quote(t.RunAs.Trim()) + " /RP * & echo. & pause\"",
                    UseShellExecute = true,
                }))
                {
                    if (window != null)
                        window.WaitForExit();
                }
                var check = RunSchtasks("/Query /TN " + Quote(t.TaskName));
                return check.ExitCode == 0
                    ? new CommandResult(0, "SUCCESS: The scheduled task \"" + t.TaskName + "\" was created.")
                    : new CommandResult(1, "The task was not created (wrong password, or the window was closed).");
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        public static CommandResult Delete(string taskName) { return RunSchtasks("/Delete /TN " + Quote(taskName) + " /F"); }

        public static CommandResult Query(string taskName) { return RunSchtasks("/Query /TN " + Quote(taskName) + " /V /FO LIST"); }

        public static CommandResult Run(string taskName) { return RunSchtasks("/Run /TN " + Quote(taskName)); }

        private static CommandResult RunSchtasks(string arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(start))
            {
                var error = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return new CommandResult(process.ExitCode, (output + error.Result).Trim());
            }
        }
    }
}
