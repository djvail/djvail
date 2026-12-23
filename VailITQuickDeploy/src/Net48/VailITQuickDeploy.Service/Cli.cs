using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Execution;
using VailITQuickDeploy.Core.Network;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Service
{
    /// <summary>The command line (same commands as the .NET 10 edition). Run "VailITQuickDeploy.exe help".</summary>
    internal static class Cli
    {
        public static int Run(string[] rawArgs)
        {
            var args = new Args(rawArgs);
            Log.EchoToConsole = !args.Has("quiet");
            try
            {
                switch (args.Command)
                {
                    case "": case "help": case "-h": case "--help": case "/?": return Help();
                    case "version": return Print(AppInfo.ProductName + " " + AppInfo.Version + " (" + AppInfo.Edition + ")");
                    case "netinfo": return NetInfo(args);
                    case "run": return RunJobs(args);
                    case "trigger": return Trigger(args);
                    case "set-password": return SetPassword(args);
                    case "clear-password": return ClearPassword();
                    case "config": return ConfigCommand(args);
                    case "schedule": return Schedule(args);
                    case "unschedule": return Unschedule(args);
                    case "install": return Install(args);
                    case "uninstall": return Uninstall();
                    case "start": return StartStop(true);
                    case "stop": return StartStop(false);
                    case "status": return Status();
                    default: return Fail("Unknown command '" + args.Command + "'. Run 'VailITQuickDeploy.exe help'.");
                }
            }
            catch (Exception ex)
            {
                bool expected = ex is ArgumentException || ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException
                             || ex is WrongPasswordException || ex is Win32Exception;
                if (!expected) throw;
                return Fail(ex.Message + (ex is UnauthorizedAccessException ? "  (Try an elevated / 'Run as administrator' console.)" : ""));
            }
        }

        private static int Help()
        {
            // No raw string literals in C# 7.3: a verbatim string, with "" for a quote.
            Console.WriteLine(AppInfo.ProductName + " " + AppInfo.Version + " (" + AppInfo.Edition + " edition)" + @"

Started by Windows this program is the VailITQuickDeploy service. From a console:

NETWORK SETTINGS
  netinfo [--out <folder>] [--name <file name>] [--format text|json|both]
          [--no-ipconfig] [--all-adapters] [--no-changes] [--history]
      Collects this computer's network settings and saves them, by default as
      <folder>\<ComputerName>.txt and .json. <folder> may be local or a share
      (\\server\share\NetInfo). Default folder: " + DataPaths.Local.NetInfoFolder + @"
      Changes since the last run are appended to <name>_changes.log.
      --name may use {ComputerName}, {Date} and {Time}.

JOBS
  run [--job <name|id> | --all] [--config <file.vqd>] [password option]
      Runs job(s) now, in this console. Default config: the service's config.vqd.
  trigger [--job <name|id> | --all | --netinfo] [password option]
      Asks the running service to run a job (an encrypted command in its inbox).
  Password options: --password <pw> | --password-env <VARIABLE> | --stored-password
      (stored = the one saved with set-password; needs an administrator or SYSTEM).
      With none of these you are prompted.

PASSWORD AND CONFIGURATION
  set-password [--password <pw> | --password-env <VAR>]
                                   Store the configuration password on this computer.
  clear-password                   Remove it.
  config new    --out <file.vqd>                  Create an empty encrypted config.
  config show   --config <file.vqd>               Print it (passwords masked).
  config export --config <file.vqd> --out <file.json>   Decrypt to JSON (careful!).
  config import --in <file.json> --out <file.vqd>       Encrypt a JSON file.
  config deploy --config <file.vqd>               Copy to this computer's service.

SCHEDULED TASKS (keep the network information up to date)
  schedule [--task netinfo|run] [--job <name>] [--every <when>] [--time HH:mm]
           [--name <task name>] [--ru SYSTEM|DOMAIN\user] [--rp <password>]
           [--delay <minutes>] [--computer <server>] [--print]
           [netinfo options such as --out \\server\share\NetInfo]
      <when>: minute:N, hourly, hourly:N, daily, daily:N, weekly:MON,FRI,
              monthly:DAY, onstart, onlogon       (default: daily at 02:00)
      --print shows the schtasks.exe command without running it.
  unschedule --name <task name> [--computer <server>]

SERVICE
  install [--start]   Install the service from this folder.
  uninstall           Remove it (keeps " + DataPaths.Local.Root + @").
  start | stop | status

Add --quiet to any command to only print errors.");
            return 0;
        }

        // ---------------------------------------------------------------- netinfo

        private static int NetInfo(Args args)
        {
            var settings = NetInfoSettingsFrom(args);
            var snapshot = NetworkInfoCollector.Collect(settings.IncludeAllAdapters, settings.IncludeIpconfigAll);
            var result = NetworkInfoWriter.Save(snapshot, settings, DataPaths.Local.NetInfoFolder);
            foreach (var f in result.Files) Log.Info("Saved " + f);
            if (result.FirstCollection) Log.Info("First collection here - nothing to compare with yet.");
            else if (result.Changes.Count == 0) Log.Info("No changes since the previous collection.");
            else
            {
                Log.Warn(result.Changes.Count + " change(s) since the previous collection (logged in " + result.ChangeLogFile + "):");
                foreach (var c in result.Changes) Console.WriteLine("    " + c);
            }
            return 0;
        }

        private static NetworkInfoSettings NetInfoSettingsFrom(Args args)
        {
            var s = new NetworkInfoSettings
            {
                OutputFolder = args.Get("out") ?? "",
                FileName = args.Get("name") ?? "{ComputerName}",
                IncludeIpconfigAll = !args.Has("no-ipconfig"),
                IncludeAllAdapters = args.Has("all-adapters"),
                TrackChanges = !args.Has("no-changes"),
                KeepHistory = args.Has("history"),
            };
            string format = (args.Get("format") ?? "both").ToLowerInvariant();
            switch (format)
            {
                case "text": case "txt": s.Format = NetInfoFormat.Text; break;
                case "json": s.Format = NetInfoFormat.Json; break;
                case "both": s.Format = NetInfoFormat.Both; break;
                default: throw new ArgumentException("Unknown --format '" + format + "' (use text, json or both).");
            }
            return s;
        }

        // ---------------------------------------------------------------- jobs

        private static int RunJobs(Args args)
        {
            string configPath = args.Get("config") ?? DataPaths.Local.ConfigFile;
            string password = GetPassword(args, false);
            var config = ConfigStore.Load(configPath, password);
            var jobs = SelectJobs(config, args);
            if (jobs.Count == 0) return Fail("No matching enabled job for this computer.");

            using (var cts = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
                Log.Initialize(DataPaths.Local.LogFolder);
                string reason = "command line, " + WindowsIdentity.GetCurrent().Name;
                // Main is not async here (C# 7.1+ allows async Main, but the classic style blocks on the tasks).
                var results = Task.WhenAll(jobs.Select(j => JobRunner.RunAsync(j, DataPaths.Local, reason, cts.Token))).GetAwaiter().GetResult();
                foreach (var r in results)
                    Console.WriteLine((r.Success ? "OK     " : "FAILED ") + r.JobName + ": " + r.Summary + Environment.NewLine + "       log: " + r.LogFile);
                return results.All(r => r.Success) ? 0 : 1;
            }
        }

        private static List<DeployJob> SelectJobs(DeployConfig config, Args args)
        {
            var mine = config.Jobs.Where(j => j.Enabled && j.AppliesTo(Environment.MachineName)).ToList();
            string wanted = args.Get("job");
            if (wanted == null)
            {
                if (args.Has("all")) return mine;
                throw new ArgumentException("Say which job: --job <name|id>, or --all. Jobs: " + string.Join(", ", mine.Select(j => j.Name)));
            }
            return mine.Where(j => j.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase) || j.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private static int Trigger(Args args)
        {
            string password = GetPassword(args, false);
            AgentCommand command;
            if (args.Has("netinfo")) command = AgentCommand.Create(AgentCommand.NetInfo);
            else if (args.Has("all")) command = AgentCommand.Create(AgentCommand.RunAll);
            else if (args.Get("job") != null) command = AgentCommand.Create(AgentCommand.RunJob, args.Get("job"));
            else throw new ArgumentException("Say what to run: --job <name|id>, --all or --netinfo.");
            command.WriteTo(DataPaths.Local, password);
            return Print("Sent '" + command.Action + "' to the service. Follow it in " + DataPaths.Local.LogFolder + ".");
        }

        // ---------------------------------------------------------------- password & config

        private static int SetPassword(Args args)
        {
            var paths = DataPaths.Local;
            Directory.CreateDirectory(paths.Root);
            AgentEngine.SecureDataFolder(paths.Root);
            string password = args.Get("password")
                ?? (args.Get("password-env") != null ? Environment.GetEnvironmentVariable(args.Get("password-env")) : null)
                ?? Prompt("New configuration password: ", true);
            if (File.Exists(paths.ConfigFile)) ConfigStore.Load(paths.ConfigFile, password);
            new MachineSecrets(paths).StorePassword(password);
            return Print("Password stored (DPAPI, this computer only). The service picks it up within 30 seconds.");
        }

        private static int ClearPassword()
        {
            new MachineSecrets(DataPaths.Local).ClearPassword();
            return Print("Stored password removed.");
        }

        private static int ConfigCommand(Args args)
        {
            switch (args.Positional(1) ?? "")
            {
                case "new":
                {
                    string output = args.Require("out");
                    string password = args.Get("password") ?? Prompt("Password for the new configuration: ", true);
                    var config = new DeployConfig { ConfigName = Path.GetFileNameWithoutExtension(output) };
                    config.Jobs.Add(new DeployJob { Name = "Example job", Enabled = false });
                    ConfigStore.Save(config, output, password);
                    return Print("Created " + output + ". Edit it with the manager, or export/import as JSON.");
                }
                case "show":
                {
                    var config = ConfigStore.Load(args.Require("config"), GetPassword(args, false));
                    foreach (var j in config.Jobs) { j.RunAs.Password = Mask(j.RunAs.Password); j.Sql.SqlPassword = Mask(j.Sql.SqlPassword); }
                    return Print(ConfigStore.ToJson(config));
                }
                case "export":
                {
                    var config = ConfigStore.Load(args.Require("config"), GetPassword(args, false));
                    File.WriteAllText(args.Require("out"), ConfigStore.ToJson(config));
                    return Print("Written " + args.Require("out") + " - it contains passwords in clear text; delete it when done.");
                }
                case "import":
                {
                    var config = ConfigStore.FromJson(File.ReadAllText(args.Require("in")));
                    ConfigStore.Save(config, args.Require("out"), GetPassword(args, true));
                    return Print("Encrypted " + args.Require("in") + " -> " + args.Require("out"));
                }
                case "deploy":
                {
                    string source = args.Require("config");
                    ConfigStore.Load(source, GetPassword(args, false));
                    Directory.CreateDirectory(DataPaths.Local.Root);
                    File.Copy(source, DataPaths.Local.ConfigFile, true);
                    return Print("Copied to " + DataPaths.Local.ConfigFile + "; the service reloads it automatically.");
                }
                default:
                    return Fail("Use: config new | show | export | import | deploy");
            }
        }

        private static string Mask(string s) { return string.IsNullOrEmpty(s) ? "" : "********"; }

        // ---------------------------------------------------------------- scheduled tasks

        private static int Schedule(Args args)
        {
            string task = (args.Get("task") ?? "netinfo").ToLowerInvariant();
            // No Environment.ProcessPath in .NET Framework.
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            if (args.Get("computer") != null) exe = Path.Combine(AppInfo.DefaultInstallFolder, AppInfo.ExeName);

            string arguments;
            if (task == "netinfo")
                arguments = "netinfo --quiet" + PassThrough(args, "out", "name", "format") + Flags(args, "no-ipconfig", "all-adapters", "no-changes", "history");
            else if (task == "run")
                arguments = "run --stored-password --quiet " + (args.Get("job") != null ? "--job " + ScheduledTaskBuilder.QuoteArgument(args.Get("job")) : "--all");
            else
                throw new ArgumentException("--task must be netinfo or run.");

            int delay;
            var options = new ScheduledTaskOptions
            {
                TaskName = args.Get("name") ?? (task == "netinfo" ? @"VailITQuickDeploy\NetInfo" : @"VailITQuickDeploy\Run " + (args.Get("job") ?? "all")),
                ExePath = exe,
                Arguments = arguments,
                Every = args.Get("every") ?? "daily",
                StartTime = args.Get("time") ?? "02:00",
                RunAs = args.Get("ru") ?? "SYSTEM",
                RunAsPassword = args.Get("rp"),
                RandomDelayMinutes = int.TryParse(args.Get("delay"), out delay) ? delay : 0,
            };

            // schtasks cannot prompt for the password while its output is captured, so ask here.
            bool isSystem = options.RunAs.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase);
            if (!isSystem && !args.Has("print") && (options.RunAsPassword == null || options.RunAsPassword == "*"))
                options.RunAsPassword = Prompt("Password for " + options.RunAs + ": ", false);

            var create = ScheduledTaskBuilder.BuildCreateArguments(options);
            if (args.Get("computer") != null) create = ScheduledTaskBuilder.ForRemote(create, args.Get("computer"));
            string taskRun = ScheduledTaskBuilder.BuildTaskRun(options);
            if (taskRun.Length > ScheduledTaskBuilder.MaxTaskRunLength)
                Console.Error.WriteLine("Warning: the task command is " + taskRun.Length + " characters; schtasks allows " + ScheduledTaskBuilder.MaxTaskRunLength + ". Use a shorter path or share name.");

            Console.WriteLine(ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildCreateArguments(options, true)));
            if (args.Has("print")) return 0;

            var result = ServiceControl.RunSchtasks(create);
            Console.WriteLine(result.Item2);
            return result.Item1;
        }

        private static int Unschedule(Args args)
        {
            var del = ScheduledTaskBuilder.BuildDeleteArguments(args.Require("name"));
            if (args.Get("computer") != null) del = ScheduledTaskBuilder.ForRemote(del, args.Get("computer"));
            var result = ServiceControl.RunSchtasks(del);
            Console.WriteLine(result.Item2);
            return result.Item1;
        }

        private static string PassThrough(Args args, params string[] names)
        {
            return string.Concat(names.Where(n => args.Get(n) != null).Select(n => " --" + n + " " + ScheduledTaskBuilder.QuoteArgument(args.Get(n).TrimEnd('\\'))));
        }

        private static string Flags(Args args, params string[] names)
        {
            return string.Concat(names.Where(args.Has).Select(n => " --" + n));
        }

        // ---------------------------------------------------------------- service

        private static int Install(Args args)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            foreach (var command in ServiceControl.InstallCommands(exe))
            {
                var result = ServiceControl.RunSc(command);
                if (result.Item1 != 0 && command[0] == "create") return Fail(result.Item2);
            }
            Directory.CreateDirectory(DataPaths.Local.Root);
            AgentEngine.SecureDataFolder(DataPaths.Local.Root);
            Print("Installed the " + AppInfo.ServiceName + " service (" + exe + ").");
            return args.Has("start") ? StartStop(true) : 0;
        }

        private static int Uninstall()
        {
            StartStop(false);
            var result = ServiceControl.RunSc(ServiceControl.DeleteCommand());
            return result.Item1 == 0 ? Print("Service removed. Data kept in " + DataPaths.Local.Root) : Fail(result.Item2);
        }

        private static int StartStop(bool start)
        {
            using (var sc = new ServiceController(AppInfo.ServiceName))
            {
                try
                {
                    if (start && sc.Status != ServiceControllerStatus.Running) { sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30)); }
                    if (!start && sc.Status != ServiceControllerStatus.Stopped) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60)); }
                    return Print("Service is " + sc.Status + ".");
                }
                catch (InvalidOperationException ex) { return Fail(ex.Message); }
                catch (System.ServiceProcess.TimeoutException) { return Fail("The service did not respond in time."); }
            }
        }

        private static int Status()
        {
            try
            {
                using (var sc = new ServiceController(AppInfo.ServiceName))
                    Console.WriteLine("Service      : " + sc.Status);
            }
            catch (InvalidOperationException) { Console.WriteLine("Service      : not installed"); }

            var status = AgentStatus.TryRead(DataPaths.Local.StatusFile);
            if (status == null) return Print("No status.json yet (the service has not run, or run this as administrator).");
            Console.WriteLine("Edition      : " + status.Edition + " " + status.Version);
            Console.WriteLine("Heartbeat    : " + status.HeartbeatUtc);
            Console.WriteLine("Password set : " + status.PasswordSet);
            Console.WriteLine("Config       : " + (status.ConfigLoaded ? status.ConfigName + " (" + status.JobCount + " job(s) for this computer)" : status.ConfigError));
            Console.WriteLine("Net info     : " + status.NetInfoLastUtc + " " + status.NetInfoLastResult);
            foreach (var j in status.Jobs)
                Console.WriteLine("Job          : " + j.JobName + " - " + (j.Success == null ? "running/never finished" : j.Success.Value ? "OK" : "FAILED") + " at " + j.LastEndUtc + " " + j.Summary);
            return 0;
        }

        // ---------------------------------------------------------------- helpers

        private static string GetPassword(Args args, bool confirm)
        {
            if (args.Get("password") != null) return args.Get("password");
            if (args.Get("password-env") != null)
            {
                string value = Environment.GetEnvironmentVariable(args.Get("password-env"));
                if (value == null) throw new ArgumentException("Environment variable " + args.Get("password-env") + " is not set.");
                return value;
            }
            if (args.Has("stored-password"))
            {
                string stored = new MachineSecrets(DataPaths.Local).TryLoadPassword();
                if (stored == null) throw new InvalidOperationException("No password is stored on this computer (use set-password).");
                return stored;
            }
            return Prompt("Configuration password: ", confirm);
        }

        private static string Prompt(string label, bool confirm)
        {
            if (Console.IsInputRedirected) throw new InvalidOperationException("A password is needed: use --password, --password-env or --stored-password.");
            string first = ReadHidden(label);
            if (confirm && ReadHidden("Type it again: ") != first) throw new ArgumentException("The passwords do not match.");
            return first;
        }

        private static string ReadHidden(string label)
        {
            Console.Write(label);
            var chars = new List<char>();
            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) { chars.RemoveAt(chars.Count - 1); Console.Write("\b \b"); } continue; }
                if (!char.IsControl(key.KeyChar)) { chars.Add(key.KeyChar); Console.Write('*'); }
            }
            Console.WriteLine();
            return new string(chars.ToArray());
        }

        private static int Print(string text) { Console.WriteLine(text); return 0; }

        private static int Fail(string text)
        {
            Console.Error.WriteLine("ERROR: " + text);
            return 2;
        }

        /// <summary>Very small argument parser: a command, positional words, --name value pairs and --flags.</summary>
        private sealed class Args
        {
            private readonly Dictionary<string, string> _options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<string> _positional = new List<string>();

            public Args(string[] args)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a.StartsWith("--", StringComparison.Ordinal))
                    {
                        string value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
                        _options[a.Substring(2)] = value;
                    }
                    else _positional.Add(a);
                }
            }

            public string Command { get { return _positional.Count > 0 ? _positional[0].ToLowerInvariant() : ""; } }
            public string Positional(int index) { return index < _positional.Count ? _positional[index].ToLowerInvariant() : null; }
            public bool Has(string name) { return _options.ContainsKey(name); }
            public string Get(string name) { string v; return _options.TryGetValue(name, out v) ? v : null; }

            public string Require(string name)
            {
                string v = Get(name);
                if (v == null) throw new ArgumentException("--" + name + " is required.");
                return v;
            }
        }
    }
}
