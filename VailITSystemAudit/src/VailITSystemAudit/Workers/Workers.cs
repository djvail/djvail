using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VailITSystemAudit.Collection;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Workers;

/// <summary>Writes captured events to disk every few seconds.</summary>
public sealed class PipelineWorker(AuditPipeline pipeline) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => pipeline.RunAsync(stoppingToken);
}

/// <summary>
/// Runs the ETW file collector on its own thread. If the session fails (e.g. another tool took the
/// kernel logger), it is restarted with a growing delay.
/// </summary>
public sealed class FileMonitorWorker(
    IOptionsMonitor<AuditOptions> options, ExclusionProvider exclusions, ProcessInfoCache processes,
    AuditPipeline pipeline, ILogger<FileMonitorWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.FileMonitoring.Enabled)
        {
            log.LogInformation("File monitoring is disabled in the settings.");
            return;
        }

        using var reg = options.OnChange(o => exclusions.Update(o.FileMonitoring));

        // When Windows audits share access (5145), SMB clients' changes are recorded from there with the remote
        // user, so the same changes seen by ETW as the "System" process are skipped. Only if the policy is really on.
        bool shareAuditing = false;
        if (options.CurrentValue.FileShares.Enabled)
        {
            var on = NativeMethods.IsSuccessAuditingEnabled(NativeMethods.DetailedFileShare);
            shareAuditing = on == true;
            if (on == false)
                log.LogWarning("Network share auditing is enabled in the settings, but Windows' 'Detailed File Share' audit policy is off, " +
                               "so share changes are recorded as the System process. Turn it on with Install-VailITSystemAudit.ps1 -ConfigureShareAuditPolicy.");
            else if (on is null)
                log.LogWarning("Could not read the 'Detailed File Share' audit policy; System-process file events will be kept.");
        }
        var delay = TimeSpan.FromSeconds(10);
        while (!stoppingToken.IsCancellationRequested)
        {
            using var collector = new FileActivityCollector(options.CurrentValue.FileMonitoring, exclusions, processes, pipeline, log,
                ignoreSystemProcess: shareAuditing);
            using var change = options.OnChange(o => collector.UpdateOptions(o.FileMonitoring));
            using var stop = stoppingToken.Register(collector.Stop);
            try
            {
                var thread = new TaskCompletionSource();
                var t = new Thread(() =>
                {
                    try { collector.Run(); thread.TrySetResult(); }
                    catch (Exception ex) { thread.TrySetException(ex); }
                }) { IsBackground = true, Name = "ETW file events", Priority = ThreadPriority.AboveNormal };
                t.Start();
                await thread.Task.ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested) return;
                log.LogWarning("File monitoring session ended unexpectedly; restarting in {Delay}.", delay);
            }
            catch (UnauthorizedAccessException ex)
            {
                log.LogError(ex, "File monitoring cannot start.");
                return;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "File monitoring failed; restarting in {Delay}.", delay);
            }
            try { await Task.Delay(delay, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 600));
        }
    }
}

/// <summary>Logon and update events from the Windows event logs.</summary>
public sealed class EventLogWorker(IOptionsMonitor<AuditOptions> options, AuditPipeline pipeline, AuditStore store,
                                   ExclusionProvider exclusions, ILogger<EventLogWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var collector = new EventLogCollector(options.CurrentValue, pipeline, store, exclusions, log);
        collector.Start();
        try { await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }
}

/// <summary>Summaries, reports, archive copy and cleanup: shortly after start, then every MaintenanceIntervalMinutes.</summary>
public sealed class MaintenanceWorker(IOptionsMonitor<AuditOptions> options, MaintenanceService maintenance,
                                      ILogger<MaintenanceWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Give the event-log catch-up a moment to finish first.
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await Task.Run(() => maintenance.RunOnce(DateTime.Now), stoppingToken).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Maintenance failed."); }

                var interval = TimeSpan.FromMinutes(Math.Clamp(options.CurrentValue.MaintenanceIntervalMinutes, 5, 24 * 60));
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
}
