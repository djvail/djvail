using System.Collections.Concurrent;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Execution;
using VailITQuickDeploy.Core.Network;

namespace VailITQuickDeploy.Core.Agent;

/// <summary>
/// The heart of the Windows service. It sleeps almost all the time and wakes when
///  * a file it cares about changes (new config, delivered password, a command in the inbox), or
///  * every 30 seconds, to check schedules and write a heartbeat.
/// Each wake-up takes a few milliseconds, so the service uses next to no CPU and little memory.
/// </summary>
public sealed class AgentEngine(DataPaths paths)
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CommandMaxAge = TimeSpan.FromHours(24);

    private readonly MachineSecrets _secrets = new(paths);
    private readonly SemaphoreSlim _wake = new(0);
    private readonly ConcurrentDictionary<string, Task> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _statusGate = new();
    private readonly AgentStatus _status = new();
    private CancellationToken _stopping;

    private string? _password;
    private DeployConfig? _config;
    private DateTime _configStamp;
    private bool _startupRunsDone;
    private bool _forceReload;
    private DateTime _lastHeartbeat = DateTime.MinValue;

    private const string NetInfoKey = "#netinfo";

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        Prepare();
        using var watcher = CreateWatcher();
        Log.Info($"Agent started ({AppInfo.Edition} edition {AppInfo.Version}) as {WindowsIdentity.GetCurrent().Name}. Data folder: {paths.Root}");

        while (!stoppingToken.IsCancellationRequested)
        {
            try { Tick(); }
            catch (Exception ex) { Log.Error("Unexpected error in the agent loop", ex); }

            try
            {
                if (await _wake.WaitAsync(TickInterval, stoppingToken))
                {
                    await Task.Delay(500, stoppingToken);       // let the writer finish, and batch bursts of events
                    while (_wake.CurrentCount > 0) _wake.Wait(0);
                }
            }
            catch (OperationCanceledException) { break; }
        }

        Log.Info($"Agent stopping; waiting for {_running.Count} running task(s).");
        await Task.WhenAny(Task.WhenAll(_running.Values), Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None));
        UpdateStatus(s => s.State = "Stopped", writeNow: true);
        Log.Info("Agent stopped.");
    }

    private void Prepare()
    {
        foreach (var dir in new[] { paths.Root, paths.InboxFolder, paths.LogFolder, paths.RunLogFolder, paths.WorkFolder })
            Directory.CreateDirectory(dir);
        Log.Initialize(paths.LogFolder);
        SecureDataFolder(paths.Root);
        _secrets.EnsureKeyPair();

        // Keep the previous results, so schedules carry on where they left off after a restart.
        var previous = AgentStatus.TryRead(paths.StatusFile);
        if (previous is not null) { _status.Jobs = previous.Jobs; _status.NetInfoLastUtc = previous.NetInfoLastUtc; _status.NetInfoLastResult = previous.NetInfoLastResult; }
        _status.ServiceStartedUtc = DateTime.UtcNow.ToString("o");
        _status.State = "Running";

        // Old inline-script temp files from a crash.
        foreach (var f in Directory.EnumerateFiles(paths.WorkFolder)) try { File.Delete(f); } catch (IOException) { }
    }

    private FileSystemWatcher CreateWatcher()
    {
        var watcher = new FileSystemWatcher(paths.Root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        FileSystemEventHandler handler = (_, e) =>
        {
            string name = Path.GetFileName(e.FullPath);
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
        _password ??= _secrets.TryLoadPassword();
        ReloadConfigIfChanged();
        ProcessInbox();
        RunSchedules();

        if (DateTime.UtcNow - _lastHeartbeat >= HeartbeatInterval) UpdateStatus(_ => { }, writeNow: true);
    }

    private void ReloadConfigIfChanged()
    {
        if (!File.Exists(paths.ConfigFile))
        {
            if (_config is not null) Log.Warn("config.vqd was removed; no jobs will run.");
            _config = null;
            UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigName = ""; s.JobCount = 0; s.ConfigError = "No configuration has been delivered yet."; });
            return;
        }

        var stamp = File.GetLastWriteTimeUtc(paths.ConfigFile);
        if (stamp == _configStamp && !_forceReload) return;
        _forceReload = false;

        if (_password is null)
        {
            UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigError = "No password has been set on this server (use the manager's 'Push password', or 'VailITQuickDeploy.exe set-password')."; });
            return;   // stamp not stored: try again once a password arrives
        }

        _configStamp = stamp;
        try
        {
            _config = ConfigStore.Load(paths.ConfigFile, _password);
            int mine = _config.Jobs.Count(j => j.AppliesTo(Environment.MachineName));
            Log.Info($"Loaded configuration '{_config.ConfigName}': {_config.Jobs.Count} job(s), {mine} for this computer.");
            UpdateStatus(s => { s.ConfigLoaded = true; s.ConfigName = _config.ConfigName; s.JobCount = mine; s.ConfigError = ""; }, writeNow: true);
        }
        catch (Exception ex) when (ex is WrongPasswordException or InvalidDataException or JsonException or IOException)
        {
            _config = null;
            string error = ex is WrongPasswordException ? "The stored password does not open config.vqd (push the matching password)." : ex.Message;
            Log.Error("The configuration could not be loaded", ex);
            UpdateStatus(s => { s.ConfigLoaded = false; s.ConfigError = error; }, writeNow: true);
        }
    }

    private void ProcessInbox()
    {
        foreach (var file in Directory.EnumerateFiles(paths.InboxFolder, "*.vqc").Order(StringComparer.Ordinal).ToList())
        {
            byte[] data;
            try { data = File.ReadAllBytes(file); File.Delete(file); }
            catch (IOException) { continue; }   // still being written; next time

            if (_password is null) { Log.Warn($"Ignored command {Path.GetFileName(file)}: no password is set on this server."); continue; }
            try
            {
                var command = AgentCommand.Read(data, _password);
                if (DateTime.TryParse(command.RequestedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
                    && DateTime.UtcNow - when.ToUniversalTime() > CommandMaxAge)
                {
                    Log.Warn($"Ignored an expired command from {command.RequestedBy} ({command.RequestedUtc}).");
                    continue;
                }
                Execute(command);
            }
            catch (WrongPasswordException)
            {
                Log.Warn($"Rejected command {Path.GetFileName(file)}: it was not encrypted with this server's configuration password.");
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                Log.Warn($"Rejected command {Path.GetFileName(file)}: {ex.Message}");
            }
        }
    }

    private void Execute(AgentCommand command)
    {
        string reason = $"requested by {command.RequestedBy}";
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
                var match = _config?.Jobs.FirstOrDefault(j => j.Id.Equals(command.Job, StringComparison.OrdinalIgnoreCase))
                         ?? _config?.Jobs.FirstOrDefault(j => j.Name.Equals(command.Job, StringComparison.OrdinalIgnoreCase));
                if (match is null) Log.Warn($"Command from {command.RequestedBy}: job '{command.Job}' is not in the loaded configuration.");
                else if (!match.AppliesTo(Environment.MachineName)) Log.Warn($"Job '{match.Name}' is not targeted at this computer; ignored.");
                else StartJob(match, reason);
                break;
            default:
                Log.Warn($"Unknown command '{command.Action}' from {command.RequestedBy}.");
                break;
        }
    }

    private IEnumerable<DeployJob> MyJobs() =>
        _config?.Jobs.Where(j => j.Enabled && j.AppliesTo(Environment.MachineName)) ?? [];

    private void RunSchedules()
    {
        if (_config is null) return;
        var now = DateTime.Now;
        foreach (var job in MyJobs())
        {
            DateTime? last = ParseUtc(FindJobStatus(job.Id)?.LastStartUtc)?.ToLocalTime();
            bool due = job.Schedule.Mode switch
            {
                ScheduleMode.OnServiceStart => !_startupRunsDone,
                ScheduleMode.Interval => last is null || now - last.Value >= TimeSpan.FromMinutes(Math.Max(1, job.Schedule.IntervalMinutes)),
                ScheduleMode.Daily => IsDailyDue(job.Schedule.DailyTime, last, now),
                _ => false,
            };
            if (due) StartJob(job, $"schedule: {job.Schedule}");
        }

        var net = _config.NetworkInfo;
        if (net.Enabled)
        {
            DateTime? last = ParseUtc(_status.NetInfoLastUtc)?.ToLocalTime();
            bool due = (!_startupRunsDone && net.RunOnServiceStart)
                    || (net.IntervalMinutes > 0 && (last is null || now - last.Value >= TimeSpan.FromMinutes(net.IntervalMinutes)));
            if (due) StartNetInfo(!_startupRunsDone && net.RunOnServiceStart ? "service start" : $"every {net.IntervalMinutes} min");
        }
        _startupRunsDone = true;
    }

    /// <summary>Daily jobs run once a day after their time. A run missed while the server was off is caught up once.</summary>
    private static bool IsDailyDue(string dailyTime, DateTime? lastStart, DateTime now)
    {
        if (!TimeOnly.TryParse(dailyTime, CultureInfo.InvariantCulture, out var time)) return false;
        var todayAt = now.Date + time.ToTimeSpan();
        if (now < todayAt) return false;
        // Never run before: only start if we are within an hour of the time (not straight after installation).
        if (lastStart is null) return now - todayAt < TimeSpan.FromHours(1);
        return lastStart.Value < todayAt;
    }

    private void StartJob(DeployJob job, string reason)
    {
        if (_running.ContainsKey(job.Id)) { Log.Info($"Job '{job.Name}' is already running; not started again ({reason})."); return; }

        Log.Info($"Starting job '{job.Name}' ({reason}).");
        UpdateStatus(s =>
        {
            var js = GetOrAddJobStatus(s, job);
            js.LastStartUtc = DateTime.UtcNow.ToString("o");
            js.Reason = reason;
            js.Success = null;
            js.Summary = "running";
        }, writeNow: true);

        var task = Task.Run(async () =>
        {
            try
            {
                var result = await JobRunner.RunAsync(job, paths, reason, _stopping);
                Log.Info($"Job '{job.Name}' {(result.Success ? "succeeded" : "FAILED")}: {result.Summary}");
                UpdateStatus(s =>
                {
                    var js = GetOrAddJobStatus(s, job);
                    js.LastEndUtc = DateTime.UtcNow.ToString("o");
                    js.Success = result.Success;
                    js.Summary = result.Summary;
                    js.LogFile = result.LogFile ?? "";
                }, writeNow: true);
            }
            catch (Exception ex)
            {
                Log.Error($"Job '{job.Name}' crashed", ex);
                UpdateStatus(s => { var js = GetOrAddJobStatus(s, job); js.Success = false; js.Summary = ex.Message; js.LastEndUtc = DateTime.UtcNow.ToString("o"); }, writeNow: true);
            }
            finally
            {
                _running.TryRemove(job.Id, out _);
                UpdateStatus(s => s.RunningJobs.Remove(job.Name));
            }
        });
        if (_running.TryAdd(job.Id, task)) UpdateStatus(s => s.RunningJobs.Add(job.Name));
    }

    private void StartNetInfo(string reason)
    {
        if (_running.ContainsKey(NetInfoKey)) return;
        var settings = _config?.NetworkInfo ?? new NetworkInfoSettings();
        UpdateStatus(s => s.NetInfoLastUtc = DateTime.UtcNow.ToString("o"));
        var task = Task.Run(() =>
        {
            try
            {
                var snapshot = NetworkInfoCollector.Collect(settings.IncludeAllAdapters, settings.IncludeIpconfigAll);
                var result = NetworkInfoWriter.Save(snapshot, settings, paths.NetInfoFolder);
                string text = $"Saved {string.Join(", ", result.Files)}" +
                              (result.FirstCollection ? " (first collection)" : result.Changes.Count > 0 ? $" - {result.Changes.Count} change(s), see {result.ChangeLogFile}" : " - no changes");
                Log.Info($"Network settings collected ({reason}). {text}");
                UpdateStatus(s => s.NetInfoLastResult = text, writeNow: true);
            }
            catch (Exception ex)
            {
                Log.Error("Collecting network settings failed", ex);
                UpdateStatus(s => s.NetInfoLastResult = "FAILED: " + ex.Message, writeNow: true);
            }
            finally { _running.TryRemove(NetInfoKey, out _); }
        });
        _running.TryAdd(NetInfoKey, task);
    }

    private JobStatus? FindJobStatus(string jobId)
    {
        lock (_statusGate) return _status.Jobs.FirstOrDefault(j => j.JobId == jobId);
    }

    private static JobStatus GetOrAddJobStatus(AgentStatus s, DeployJob job)
    {
        var js = s.Jobs.FirstOrDefault(j => j.JobId == job.Id);
        if (js is null) { js = new JobStatus { JobId = job.Id }; s.Jobs.Add(js); }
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
            try { ConfigStore.WriteAtomic(paths.StatusFile, JsonSerializer.SerializeToUtf8Bytes(_status, ConfigStore.JsonOptions)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"status.json could not be written: {ex.Message}"); }
        }
    }

    private static DateTime? ParseUtc(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : null;

    /// <summary>Only SYSTEM and Administrators may open the data folder (it holds the keys and the encrypted password).</summary>
    public static void SecureDataFolder(string folder)
    {
        try
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(security);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Log.Warn($"Could not restrict access to {folder}: {ex.Message}");
        }
    }
}
