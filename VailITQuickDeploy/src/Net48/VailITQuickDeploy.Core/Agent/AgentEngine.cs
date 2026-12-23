using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Execution;
using VailITQuickDeploy.Core.Network;

namespace VailITQuickDeploy.Core.Agent
{
    /// <summary>
    /// The heart of the Windows service: sleeps almost all the time, wakes when a file it cares about
    /// changes or every 30 seconds. Same behaviour as the .NET 10 edition.
    /// </summary>
    public sealed class AgentEngine
    {
        private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan CommandMaxAge = TimeSpan.FromHours(24);
        private const string NetInfoKey = "#netinfo";

        private readonly DataPaths _paths;
        private readonly MachineSecrets _secrets;
        private readonly SemaphoreSlim _wake = new SemaphoreSlim(0);
        private readonly ConcurrentDictionary<string, Task> _running = new ConcurrentDictionary<string, Task>(StringComparer.OrdinalIgnoreCase);
        private readonly object _statusGate = new object();
        private readonly AgentStatus _status = new AgentStatus();
        private CancellationToken _stopping;

        private string _password;
        private DeployConfig _config;
        private DateTime _configStamp;
        private bool _startupRunsDone;
        private bool _forceReload;
        private DateTime _lastHeartbeat = DateTime.MinValue;

        public AgentEngine(DataPaths paths)
        {
            _paths = paths;
            _secrets = new MachineSecrets(paths);
        }

        public async Task RunAsync(CancellationToken stoppingToken)
        {
            _stopping = stoppingToken;
            Prepare();
            using (CreateWatcher())
            {
                Log.Info("Agent started (" + AppInfo.Edition + " edition " + AppInfo.Version + ") as " + WindowsIdentity.GetCurrent().Name + ". Data folder: " + _paths.Root);

                while (!stoppingToken.IsCancellationRequested)
                {
                    try { Tick(); }
                    catch (Exception ex) { Log.Error("Unexpected error in the agent loop", ex); }

                    try
                    {
                        if (await _wake.WaitAsync(TickInterval, stoppingToken).ConfigureAwait(false))
                        {
                            await Task.Delay(500, stoppingToken).ConfigureAwait(false);
                            while (_wake.CurrentCount > 0) _wake.Wait(0);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                }
            }

            Log.Info("Agent stopping; waiting for " + _running.Count + " running task(s).");
            await Task.WhenAny(Task.WhenAll(_running.Values), Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false);
            UpdateStatus(s => s.State = "Stopped", true);
            Log.Info("Agent stopped.");
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _paths.Root, _paths.InboxFolder, _paths.LogFolder, _paths.RunLogFolder, _paths.WorkFolder })
                Directory.CreateDirectory(dir);
            Log.Initialize(_paths.LogFolder);
            SecureDataFolder(_paths.Root);
            _secrets.EnsureKeyPair();

            var previous = AgentStatus.TryRead(_paths.StatusFile);
            if (previous != null)
            {
                _status.Jobs = previous.Jobs;
                _status.NetInfoLastUtc = previous.NetInfoLastUtc ?? "";
                _status.NetInfoLastResult = previous.NetInfoLastResult ?? "";
            }
            _status.ServiceStartedUtc = DateTime.UtcNow.ToString("o");
            _status.State = "Running";

            foreach (var f in Directory.EnumerateFiles(_paths.WorkFolder))
            {
                try { File.Delete(f); } catch (IOException) { }
            }
        }

        private FileSystemWatcher CreateWatcher()
        {
            var watcher = new FileSystemWatcher(_paths.Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler handler = (s, e) =>
            {
                string name = Path.GetFileName(e.FullPath) ?? "";
                bool relevant = name.Equals("config.vqd", StringComparison.OrdinalIgnoreCase)
                             || name.Equals("password.vqk", StringComparison.OrdinalIgnoreCase)
                             || name.EndsWith(".vqc", StringComparison.OrdinalIgnoreCase);
                if (relevant) _wake.Release();
            };
            watcher.Created += handler;
            watcher.Changed += handler;
            watcher.Renamed += (s, e) => handler(s, e);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }

        private void Tick()
        {
            if (_secrets.TryAcceptPendingPassword()) { _password = null; _forceReload = true; }
            if (_password == null) _password = _secrets.TryLoadPassword();
            ReloadConfigIfChanged();
            ProcessInbox();
            RunSchedules();

            if (DateTime.UtcNow - _lastHeartbeat >= HeartbeatInterval) UpdateStatus(s => { }, true);
        }

        private void ReloadConfigIfChanged()
        {
            if (!File.Exists(_paths.ConfigFile))
            {
                if (_config != null) Log.Warn("config.vqd was removed; no jobs will run.");
                _config = null;
                UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigName = ""; s.JobCount = 0; s.ConfigError = "No configuration has been delivered yet."; });
                return;
            }

            var stamp = File.GetLastWriteTimeUtc(_paths.ConfigFile);
            if (stamp == _configStamp && !_forceReload) return;
            _forceReload = false;

            if (_password == null)
            {
                UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigError = "No password has been set on this server (use the manager's 'Push password', or 'VailITQuickDeploy.exe set-password')."; });
                return;
            }

            _configStamp = stamp;
            try
            {
                var config = ConfigStore.Load(_paths.ConfigFile, _password);
                _config = config;
                int mine = config.Jobs.Count(j => j.AppliesTo(Environment.MachineName));
                Log.Info("Loaded configuration '" + config.ConfigName + "': " + config.Jobs.Count + " job(s), " + mine + " for this computer.");
                UpdateStatus(s => { s.ConfigLoaded = true; s.ConfigName = config.ConfigName; s.JobCount = mine; s.ConfigError = ""; }, true);
            }
            catch (Exception ex)
            {
                if (!(ex is WrongPasswordException || ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException || ex is IOException)) throw;
                _config = null;
                string error = ex is WrongPasswordException ? "The stored password does not open config.vqd (push the matching password)." : ex.Message;
                Log.Error("The configuration could not be loaded", ex);
                UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigError = error; }, true);
            }
        }

        private void ProcessInbox()
        {
            foreach (var file in Directory.EnumerateFiles(_paths.InboxFolder, "*.vqc").OrderBy(f => f, StringComparer.Ordinal).ToList())
            {
                byte[] data;
                try { data = File.ReadAllBytes(file); File.Delete(file); }
                catch (IOException) { continue; }

                if (_password == null) { Log.Warn("Ignored command " + Path.GetFileName(file) + ": no password is set on this server."); continue; }
                try
                {
                    var command = AgentCommand.Read(data, _password);
                    DateTime when;
                    if (DateTime.TryParse(command.RequestedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when)
                        && DateTime.UtcNow - when.ToUniversalTime() > CommandMaxAge)
                    {
                        Log.Warn("Ignored an expired command from " + command.RequestedBy + " (" + command.RequestedUtc + ").");
                        continue;
                    }
                    Execute(command);
                }
                catch (WrongPasswordException)
                {
                    Log.Warn("Rejected command " + Path.GetFileName(file) + ": it was not encrypted with this server's configuration password.");
                }
                catch (Exception ex)
                {
                    if (!(ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException)) throw;
                    Log.Warn("Rejected command " + Path.GetFileName(file) + ": " + ex.Message);
                }
            }
        }

        private void Execute(AgentCommand command)
        {
            string reason = "requested by " + command.RequestedBy;
            switch (command.Action)
            {
                case AgentCommand.Reload:
                    _forceReload = true;
                    ReloadConfigIfChanged();
                    break;
                case AgentCommand.NetInfo:
                    StartNetInfo(reason);
                    break;
                case AgentCommand.RunAll:
                    foreach (var job in MyJobs()) StartJob(job, reason);
                    break;
                case AgentCommand.RunJob:
                    DeployJob match = null;
                    if (_config != null)
                        match = _config.Jobs.FirstOrDefault(j => j.Id.Equals(command.Job, StringComparison.OrdinalIgnoreCase))
                             ?? _config.Jobs.FirstOrDefault(j => j.Name.Equals(command.Job, StringComparison.OrdinalIgnoreCase));
                    if (match == null) Log.Warn("Command from " + command.RequestedBy + ": job '" + command.Job + "' is not in the loaded configuration.");
                    else if (!match.AppliesTo(Environment.MachineName)) Log.Warn("Job '" + match.Name + "' is not targeted at this computer; ignored.");
                    else StartJob(match, reason);
                    break;
                default:
                    Log.Warn("Unknown command '" + command.Action + "' from " + command.RequestedBy + ".");
                    break;
            }
        }

        private IEnumerable<DeployJob> MyJobs()
        {
            if (_config == null) return Enumerable.Empty<DeployJob>();
            return _config.Jobs.Where(j => j.Enabled && j.AppliesTo(Environment.MachineName)).ToList();
        }

        private void RunSchedules()
        {
            if (_config == null) return;
            var now = DateTime.Now;
            foreach (var job in MyJobs())
            {
                var js = FindJobStatus(job.Id);
                DateTime? last = ParseUtc(js == null ? null : js.LastStartUtc);
                if (last.HasValue) last = last.Value.ToLocalTime();
                bool due;
                switch (job.Schedule.Mode)
                {
                    case ScheduleMode.OnServiceStart: due = !_startupRunsDone; break;
                    case ScheduleMode.Interval: due = !last.HasValue || now - last.Value >= TimeSpan.FromMinutes(Math.Max(1, job.Schedule.IntervalMinutes)); break;
                    case ScheduleMode.Daily: due = IsDailyDue(job.Schedule.DailyTime, last, now); break;
                    default: due = false; break;
                }
                if (due) StartJob(job, "schedule: " + job.Schedule);
            }

            var net = _config.NetworkInfo;
            if (net.Enabled)
            {
                DateTime? last = ParseUtc(_status.NetInfoLastUtc);
                if (last.HasValue) last = last.Value.ToLocalTime();
                bool atStart = !_startupRunsDone && net.RunOnServiceStart;
                bool due = atStart || (net.IntervalMinutes > 0 && (!last.HasValue || now - last.Value >= TimeSpan.FromMinutes(net.IntervalMinutes)));
                if (due) StartNetInfo(atStart ? "service start" : "every " + net.IntervalMinutes + " min");
            }
            _startupRunsDone = true;
        }

        /// <summary>Daily jobs run once a day after their time. A run missed while the server was off is caught up once.</summary>
        private static bool IsDailyDue(string dailyTime, DateTime? lastStart, DateTime now)
        {
            // No TimeOnly in .NET Framework: parse "HH:mm" as a TimeSpan.
            TimeSpan time;
            if (!TimeSpan.TryParseExact(dailyTime ?? "", new[] { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss" }, CultureInfo.InvariantCulture, out time)) return false;
            var todayAt = now.Date + time;
            if (now < todayAt) return false;
            if (!lastStart.HasValue) return now - todayAt < TimeSpan.FromHours(1);
            return lastStart.Value < todayAt;
        }

        private void StartJob(DeployJob job, string reason)
        {
            if (_running.ContainsKey(job.Id)) { Log.Info("Job '" + job.Name + "' is already running; not started again (" + reason + ")."); return; }

            Log.Info("Starting job '" + job.Name + "' (" + reason + ").");
            UpdateStatus(s =>
            {
                var js = GetOrAddJobStatus(s, job);
                js.LastStartUtc = DateTime.UtcNow.ToString("o");
                js.Reason = reason;
                js.Success = null;
                js.Summary = "running";
            }, true);

            var task = Task.Run(async () =>
            {
                try
                {
                    var result = await JobRunner.RunAsync(job, _paths, reason, _stopping).ConfigureAwait(false);
                    Log.Info("Job '" + job.Name + "' " + (result.Success ? "succeeded" : "FAILED") + ": " + result.Summary);
                    UpdateStatus(s =>
                    {
                        var js = GetOrAddJobStatus(s, job);
                        js.LastEndUtc = DateTime.UtcNow.ToString("o");
                        js.Success = result.Success;
                        js.Summary = result.Summary;
                        js.LogFile = result.LogFile ?? "";
                    }, true);
                }
                catch (Exception ex)
                {
                    Log.Error("Job '" + job.Name + "' crashed", ex);
                    UpdateStatus(s => { var js = GetOrAddJobStatus(s, job); js.Success = false; js.Summary = ex.Message; js.LastEndUtc = DateTime.UtcNow.ToString("o"); }, true);
                }
                finally
                {
                    Task ignored;
                    _running.TryRemove(job.Id, out ignored);
                    UpdateStatus(s => s.RunningJobs.Remove(job.Name));
                }
            });
            if (_running.TryAdd(job.Id, task)) UpdateStatus(s => s.RunningJobs.Add(job.Name));
        }

        private void StartNetInfo(string reason)
        {
            if (_running.ContainsKey(NetInfoKey)) return;
            var settings = _config != null ? _config.NetworkInfo : new NetworkInfoSettings();
            UpdateStatus(s => s.NetInfoLastUtc = DateTime.UtcNow.ToString("o"));
            var task = Task.Run(() =>
            {
                try
                {
                    var snapshot = NetworkInfoCollector.Collect(settings.IncludeAllAdapters, settings.IncludeIpconfigAll);
                    var result = NetworkInfoWriter.Save(snapshot, settings, _paths.NetInfoFolder);
                    string text = "Saved " + string.Join(", ", result.Files) +
                        (result.FirstCollection ? " (first collection)" : result.Changes.Count > 0 ? " - " + result.Changes.Count + " change(s), see " + result.ChangeLogFile : " - no changes");
                    Log.Info("Network settings collected (" + reason + "). " + text);
                    UpdateStatus(s => s.NetInfoLastResult = text, true);
                }
                catch (Exception ex)
                {
                    Log.Error("Collecting network settings failed", ex);
                    UpdateStatus(s => s.NetInfoLastResult = "FAILED: " + ex.Message, true);
                }
                finally
                {
                    Task ignored;
                    _running.TryRemove(NetInfoKey, out ignored);
                }
            });
            _running.TryAdd(NetInfoKey, task);
        }

        private JobStatus FindJobStatus(string jobId)
        {
            lock (_statusGate) return _status.Jobs.FirstOrDefault(j => j.JobId == jobId);
        }

        private static JobStatus GetOrAddJobStatus(AgentStatus s, DeployJob job)
        {
            var js = s.Jobs.FirstOrDefault(j => j.JobId == job.Id);
            if (js == null) { js = new JobStatus { JobId = job.Id }; s.Jobs.Add(js); }
            js.JobName = job.Name;
            return js;
        }

        private void UpdateStatus(Action<AgentStatus> change, bool writeNow = false)
        {
            lock (_statusGate)
            {
                change(_status);
                _status.PasswordSet = _secrets.HasStoredPassword;
                if (!writeNow) return;
                _status.HeartbeatUtc = DateTime.UtcNow.ToString("o");
                _lastHeartbeat = DateTime.UtcNow;
                try { ConfigStore.WriteAtomic(_paths.StatusFile, Encoding.UTF8.GetBytes(Json.Serialize(_status))); }
                catch (IOException ex) { Log.Warn("status.json could not be written: " + ex.Message); }
                catch (UnauthorizedAccessException ex) { Log.Warn("status.json could not be written: " + ex.Message); }
            }
        }

        private static DateTime? ParseUtc(string value)
        {
            DateTime d;
            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d) ? d.ToUniversalTime() : (DateTime?)null;
        }

        /// <summary>Only SYSTEM and Administrators may open the data folder (it holds the keys and the encrypted password).</summary>
        public static void SecureDataFolder(string folder)
        {
            try
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                    security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(folder, security);
            }
            catch (Exception ex)
            {
                if (!(ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException || ex is NotSupportedException)) throw;
                Log.Warn("Could not restrict access to " + folder + ": " + ex.Message);
            }
        }
    }
}
