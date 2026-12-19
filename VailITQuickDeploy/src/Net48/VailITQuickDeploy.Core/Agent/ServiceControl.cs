using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Core.Agent
{
    /// <summary>Installs and removes the service with sc.exe - locally, or on another server (sc \\server ...).</summary>
    public static class ServiceControl
    {
        public static List<List<string>> InstallCommands(string exePath, string server = null)
        {
            var commands = new List<List<string>>
            {
                // The quotes must be stored IN the path, or Windows has an "unquoted service path" with spaces in it.
                new List<string> { "create", AppInfo.ServiceName, "binPath=", "\"\\\"" + exePath + "\\\"\"", "start=", "delayed-auto", "DisplayName=", AppInfo.ServiceDisplayName },
                new List<string> { "description", AppInfo.ServiceName, AppInfo.ServiceDescription },
                new List<string> { "failure", AppInfo.ServiceName, "reset=", "86400", "actions=", "restart/60000/restart/60000/restart/60000" },
            };
            if (server != null) foreach (var c in commands) c.Insert(0, @"\\" + server);
            return commands;
        }

        public static List<string> DeleteCommand(string server = null)
        {
            return server == null
                ? new List<string> { "delete", AppInfo.ServiceName }
                : new List<string> { @"\\" + server, "delete", AppInfo.ServiceName };
        }

        public static Tuple<int, string> RunSc(IEnumerable<string> args)
        {
            string line = string.Join(" ", args.Select(a => a.EndsWith("=", StringComparison.Ordinal) || a.StartsWith("\"", StringComparison.Ordinal) ? a : ScheduledTaskBuilder.QuoteArgument(a)));
            return Run("sc.exe", line);
        }

        public static Tuple<int, string> RunSchtasks(IEnumerable<string> args)
        {
            return Run("schtasks.exe", ScheduledTaskBuilder.JoinArguments(args));
        }

        // C# 7 tuples (int, string) need the System.ValueTuple types; .NET Framework 4.7+ has them,
        // but Tuple<int,string> is the classic Framework way, so it is shown here.
        private static Tuple<int, string> Run(string exe, string arguments)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                return Tuple.Create(p.ExitCode, output.Trim());
            }
        }
    }
}
