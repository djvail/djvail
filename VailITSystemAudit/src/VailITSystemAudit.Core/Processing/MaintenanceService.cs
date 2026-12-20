using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Reporting;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Processing;

/// <summary>
/// The periodic housekeeping, in a safe order:
///   1. summarise finished days → weeks, months, quarters, years
///   2. write each finished day's CSV log
///   3. write monthly / quarterly / yearly reports for finished periods
///   4. zip finished quarters and copy them to the network audit folder
///   5. delete data past its retention period
/// Each step is independent: a failure in one is logged and the rest still run.
/// </summary>
public sealed class MaintenanceService
{
    private readonly IOptionsMonitor<AuditOptions> _options;
    private readonly AuditStore _store;
    private readonly RollupService _rollups;
    private readonly ReportGenerator _reports;
    private readonly QuarterlyArchiver _archiver;
    private readonly RetentionService _retention;
    private readonly DailyCsvExporter _csv;
    private readonly ILogger _log;
    private readonly Lock _gate = new();

    public MaintenanceService(IOptionsMonitor<AuditOptions> options, AuditStore store, RollupService rollups,
        ReportGenerator reports, QuarterlyArchiver archiver, RetentionService retention, ILogger<MaintenanceService>? log = null)
    {
        _options = options;
        _store = store;
        _rollups = rollups;
        _reports = reports;
        _archiver = archiver;
        _retention = retention;
        _csv = new DailyCsvExporter(store);
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    public Periods CurrentPeriods()
    {
        var o = _options.CurrentValue.Reports;
        return new Periods(o.WeekStartsOn, o.FiscalYearStartMonth);
    }

    /// <summary>Days before the returned date are complete: the repeat-summary window has had time to close.</summary>
    public DateOnly CompleteBefore(DateTime now)
    {
        var grace = TimeSpan.FromMinutes(Math.Max(0, _options.CurrentValue.RepeatSummary.WindowMinutes) + 10);
        return DateOnly.FromDateTime(now - grace);
    }

    public void RunOnce(DateTime now)
    {
        lock (_gate)
        {
            var o = _options.CurrentValue;
            var periods = CurrentPeriods();
            var completeBefore = CompleteBefore(now);
            string server = o.ResolvedServerName;

            List<(PeriodType Type, DateOnly Start)> built = [];
            Step("summaries", () => built = _rollups.Run(completeBefore, periods));

            if (o.Reports.WriteDailyCsv)
                Step("daily CSV logs", () =>
                {
                    foreach (var (_, day) in built.Where(b => b.Type == PeriodType.Day))
                        _csv.Export(day, o.DailyLogFolder, server);
                });

            if (o.Reports.Enabled)
                Step("reports", () =>
                {
                    foreach (var type in new[] { PeriodType.Month, PeriodType.Quarter, PeriodType.Year })
                    {
                        var rolled = _rollups.DoneTimes(type);
                        var reported = _reports.DoneTimes(type);
                        foreach (var (start, rolledAt) in rolled.OrderBy(kv => kv.Key))
                        {
                            if (periods.End(type, start) > completeBefore) continue;   // not over (an on-demand partial summary)
                            if (reported.TryGetValue(start, out var reportedAt) && reportedAt >= rolledAt) continue;
                            _reports.Generate(type, start, periods, o.ResolvedReportFolder, server, o.Reports.TopN, o.Reports.WriteCsv);
                        }
                    }
                });

            if (o.Archive.Enabled && o.Reports.Enabled)
                Step("quarterly archive", () =>
                {
                    bool needCopy = !string.IsNullOrWhiteSpace(o.Archive.NetworkFolder);
                    var archived = _archiver.Completed(needCopy);
                    foreach (var start in _reports.DoneTimes(PeriodType.Quarter).Keys
                                 .Where(k => !archived.Contains(k) && periods.End(PeriodType.Quarter, k) <= completeBefore).Order())
                        _archiver.CreateAndCopy(start, periods, o.ResolvedReportFolder, o.ArchiveFolder, server, o.Archive);
                });

            Step("retention", () => _retention.Run(DateOnly.FromDateTime(now), o.Retention, periods, o.DailyLogFolder, o.ResolvedReportFolder));
        }
    }

    private void Step(string name, Action action)
    {
        try { action(); }
        catch (Exception ex) { _log.LogError(ex, "Maintenance step '{Step}' failed; it will be retried next run.", name); }
    }
}
