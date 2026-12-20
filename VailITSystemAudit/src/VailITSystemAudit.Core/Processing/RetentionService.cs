using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Processing;

/// <summary>
/// Deletes data older than the configured retention. Never deletes detail that has not yet been
/// summarised into the longer periods that are built from it.
/// </summary>
public sealed class RetentionService
{
    private readonly AuditStore _store;
    private readonly RollupService _rollups;
    private readonly ILogger _log;

    public RetentionService(AuditStore store, RollupService rollups, ILogger<RetentionService>? log = null)
    {
        _store = store;
        _rollups = rollups;
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    public void Run(DateOnly today, RetentionOptions r, Periods periods, string dailyLogFolder, string reportFolder)
    {
        var weekDone = _rollups.DoneTimes(PeriodType.Week);
        var monthDone = _rollups.DoneTimes(PeriodType.Month);
        var quarterDone = _rollups.DoneTimes(PeriodType.Quarter);
        var yearDone = _rollups.DoneTimes(PeriodType.Year);
        var dayDone = _rollups.DoneTimes(PeriodType.Day);

        int deletedDays = 0;
        if (r.DailyDays > 0)
        {
            var cutoff = today.AddDays(-r.DailyDays);
            foreach (var day in _store.DailyFiles().Where(d => d < cutoff))
            {
                bool summarised = dayDone.ContainsKey(day) &&
                                  weekDone.ContainsKey(periods.Start(PeriodType.Week, day)) &&
                                  monthDone.ContainsKey(periods.Start(PeriodType.Month, day));
                if (summarised && _store.DeleteDaily(day)) deletedDays++;
            }
            DeleteRows(PeriodType.Day, cutoff, s => weekDone.ContainsKey(periods.Start(PeriodType.Week, s)) &&
                                                    monthDone.ContainsKey(periods.Start(PeriodType.Month, s)));
            DeleteDatedFolders(dailyLogFolder, cutoff);
        }
        if (r.WeeklyDays > 0) DeleteRows(PeriodType.Week, today.AddDays(-r.WeeklyDays), _ => true);
        if (r.MonthlyDays > 0)
            DeleteRows(PeriodType.Month, today.AddDays(-r.MonthlyDays), s => quarterDone.ContainsKey(periods.Start(PeriodType.Quarter, s)) &&
                                                                              yearDone.ContainsKey(periods.Start(PeriodType.Year, s)));
        if (r.QuarterlyDays > 0) DeleteRows(PeriodType.Quarter, today.AddDays(-r.QuarterlyDays), _ => true);
        if (r.AnnualDays > 0)
        {
            DeleteRows(PeriodType.Year, today.AddDays(-r.AnnualDays), _ => true);
            using var c = _store.OpenSummary();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM update_history WHERE time < $c";
            cmd.Parameters.AddWithValue("$c", AuditStore.FormatDate(today.AddDays(-r.AnnualDays)));
            cmd.ExecuteNonQuery();
        }
        if (r.ReportDays > 0) DeleteOldReports(reportFolder, DateTime.Now.AddDays(-r.ReportDays));

        if (deletedDays > 0) _log.LogInformation("Retention: removed {Count} daily file(s).", deletedDays);
    }

    /// <summary>Removes summaries of one type whose period ends before the cutoff (and that are safe to remove).</summary>
    private void DeleteRows(PeriodType type, DateOnly cutoff, Func<DateOnly, bool> safe)
    {
        var done = _rollups.DoneTimes(type);
        var victims = done.Keys.Where(s => s < cutoff && safe(s)).ToList();
        if (victims.Count == 0) return;

        using var c = _store.OpenSummary();
        using var tx = c.BeginTransaction();
        foreach (var start in victims)
            foreach (var table in new[] { "file_rollup", "logon_rollup", "rollup_done" })
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"DELETE FROM {table} WHERE period=$t AND period_start=$s";
                cmd.Parameters.AddWithValue("$t", type.ToString());
                cmd.Parameters.AddWithValue("$s", AuditStore.FormatDate(start));
                cmd.ExecuteNonQuery();
            }
        tx.Commit();
    }

    /// <summary>Daily CSV logs live in folders named yyyy-MM-dd.</summary>
    private void DeleteDatedFolders(string folder, DateOnly cutoff)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var dir in Directory.EnumerateDirectories(folder))
        {
            if (DateOnly.TryParseExact(Path.GetFileName(dir), AuditStore.DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d) && d < cutoff)
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (IOException ex) { _log.LogWarning(ex, "Could not delete {Dir}", dir); }
            }
        }
    }

    private void DeleteOldReports(string reportFolder, DateTime cutoff)
    {
        if (!Directory.Exists(reportFolder)) return;
        foreach (var file in Directory.EnumerateFiles(reportFolder, "*", SearchOption.AllDirectories))
        {
            try { if (File.GetLastWriteTime(file) < cutoff) File.Delete(file); }
            catch (IOException ex) { _log.LogWarning(ex, "Could not delete {File}", file); }
        }
        foreach (var dir in Directory.EnumerateDirectories(reportFolder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (IOException) { }
        }
    }
}
