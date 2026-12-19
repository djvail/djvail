using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VailITQuickDeploy.Core.Scheduling
{
    /// <summary>What a Windows Scheduled Task should do and when.</summary>
    public sealed class ScheduledTaskOptions
    {
        public ScheduledTaskOptions()
        {
            TaskName = @"VailITQuickDeploy\NetInfo";
            ExePath = Path.Combine(AppInfo.DefaultInstallFolder, AppInfo.ExeName);
            Arguments = "netinfo";
            Every = "daily";
            StartTime = "02:00";
            RunAs = "SYSTEM";
        }

        /// <summary>Task Scheduler name; a backslash puts it in a folder, e.g. VailITQuickDeploy\NetInfo.</summary>
        public string TaskName { get; set; }

        /// <summary>The full path of VailITQuickDeploy.exe on the computer that runs the task.</summary>
        public string ExePath { get; set; }

        /// <summary>The VailITQuickDeploy command line, e.g. <c>netinfo --out "\\srv\share"</c>.</summary>
        public string Arguments { get; set; }

        /// <summary>minute:N, hourly, hourly:N, daily, daily:N, weekly:MON,FRI, monthly:1, onstart, onlogon.</summary>
        public string Every { get; set; }

        /// <summary>Start time HH:mm (for minute/hourly/daily/weekly/monthly).</summary>
        public string StartTime { get; set; }

        /// <summary>SYSTEM (default), or DOMAIN\user.</summary>
        public string RunAs { get; set; }

        public string RunAsPassword { get; set; }

        /// <summary>Wait a random 0..N minutes before each run so many servers don't hit a share at the same second.</summary>
        public int RandomDelayMinutes { get; set; }
    }

    /// <summary>Builds schtasks.exe command lines (identical output to the .NET 10 edition).</summary>
    public static class ScheduledTaskBuilder
    {
        public const int MaxTaskRunLength = 261;

        public static string BuildTaskRun(ScheduledTaskOptions o)
        {
            return (Quote(o.ExePath) + " " + o.Arguments).Trim();
        }

        public static List<string> BuildCreateArguments(ScheduledTaskOptions o, bool hidePassword = false)
        {
            var args = new List<string> { "/Create", "/F", "/TN", o.TaskName, "/TR", BuildTaskRun(o) };
            string every = (o.Every ?? "daily").Trim().ToLowerInvariant();
            string kind = every, modifier = "";
            int colon = every.IndexOf(':');
            if (colon > 0) { kind = every.Substring(0, colon); modifier = every.Substring(colon + 1); }

            switch (kind)
            {
                case "minute":
                case "minutes":
                    args.AddRange(new[] { "/SC", "MINUTE", "/MO", Number(modifier, 1, 1439, 15) });
                    break;
                case "hourly":
                    args.AddRange(new[] { "/SC", "HOURLY", "/MO", Number(modifier, 1, 23, 1) });
                    break;
                case "daily":
                    args.AddRange(new[] { "/SC", "DAILY", "/MO", Number(modifier, 1, 365, 1) });
                    break;
                case "weekly":
                    args.AddRange(new[] { "/SC", "WEEKLY", "/D", modifier.Length == 0 ? "MON" : modifier.ToUpperInvariant() });
                    break;
                case "monthly":
                    args.AddRange(new[] { "/SC", "MONTHLY", "/D", Number(modifier, 1, 31, 1) });
                    break;
                case "onstart":
                    args.AddRange(new[] { "/SC", "ONSTART" });
                    break;
                case "onlogon":
                    args.AddRange(new[] { "/SC", "ONLOGON" });
                    break;
                default:
                    throw new ArgumentException("Unknown schedule '" + o.Every + "'. Use minute:N, hourly[:N], daily[:N], weekly:MON,WED, monthly:DAY, onstart or onlogon.");
            }

            bool hasTime = kind != "onstart" && kind != "onlogon";
            if (hasTime && !string.IsNullOrWhiteSpace(o.StartTime))
            {
                TimeSpan t;
                if (!TimeSpan.TryParseExact(o.StartTime.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out t))
                    throw new ArgumentException("'" + o.StartTime + "' is not a time (HH:mm).");
                args.AddRange(new[] { "/ST", t.ToString(@"hh\:mm") });
            }
            if (o.RandomDelayMinutes > 0 && kind != "minute" && kind != "minutes" && kind != "hourly")
                args.AddRange(new[] { "/DELAY", (o.RandomDelayMinutes / 60).ToString("0000") + ":" + (o.RandomDelayMinutes % 60).ToString("00") });

            string ru = string.IsNullOrWhiteSpace(o.RunAs) ? "SYSTEM" : o.RunAs.Trim();
            args.AddRange(new[] { "/RU", ru });
            if (!ru.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(o.RunAsPassword))
                args.AddRange(new[] { "/RP", hidePassword ? "<password>" : o.RunAsPassword });
            args.AddRange(new[] { "/RL", "HIGHEST" });
            return args;
        }

        public static List<string> BuildDeleteArguments(string taskName) { return new List<string> { "/Delete", "/F", "/TN", taskName }; }
        public static List<string> BuildRunArguments(string taskName) { return new List<string> { "/Run", "/TN", taskName }; }
        public static List<string> BuildQueryArguments(string taskName) { return new List<string> { "/Query", "/TN", taskName, "/V", "/FO", "LIST" }; }

        public static string ToCommandLine(IEnumerable<string> args)
        {
            return "schtasks.exe " + JoinArguments(args);
        }

        /// <summary>Quotes and joins arguments (what ProcessStartInfo.ArgumentList does for you in modern .NET).</summary>
        public static string JoinArguments(IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(QuoteArgument));
        }

        public static List<string> ForRemote(List<string> args, string computer)
        {
            var copy = new List<string>(args);
            copy.InsertRange(1, new[] { "/S", computer });
            return copy;
        }

        private static string Number(string text, int min, int max, int fallback)
        {
            int n;
            if (!int.TryParse(text, out n)) return fallback.ToString();
            return Math.Max(min, Math.Min(max, n)).ToString();   // no Math.Clamp in .NET Framework
        }

        private static string Quote(string path)
        {
            return path.Contains(" ") && !path.StartsWith("\"", StringComparison.Ordinal) ? "\"" + path + "\"" : path;
        }

        /// <summary>Quotes one argument using the Windows (C runtime) rules.</summary>
        public static string QuoteArgument(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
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
}
