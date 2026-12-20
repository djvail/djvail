using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Processing;

/// <summary>
/// Builds the summaries ("rollups") by process, user, file and action:
///   Day     ← that day's detail file
///   Week    ← Day summaries        Month ← Day summaries
///   Quarter ← Month summaries      Year  ← Month summaries
/// A period is summarised once it has fully ended. If its source data changes later
/// (e.g. events caught up from the event log after a restart) it is summarised again.
/// </summary>
public sealed class RollupService
{
    private readonly AuditStore _store;
    private readonly ILogger _log;

    public RollupService(AuditStore store, ILogger<RollupService>? log = null)
    {
        _store = store;
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    /// <param name="completeBefore">Days before this date are finished and may be summarised.</param>
    /// <returns>The periods that were (re)built.</returns>
    public List<(PeriodType Type, DateOnly Start)> Run(DateOnly completeBefore, Periods periods)
    {
        var built = new List<(PeriodType, DateOnly)>();
        built.AddRange(RollDays(completeBefore));
        built.AddRange(RollUp(PeriodType.Week, PeriodType.Day, completeBefore, periods));
        built.AddRange(RollUp(PeriodType.Month, PeriodType.Day, completeBefore, periods));
        built.AddRange(RollUp(PeriodType.Quarter, PeriodType.Month, completeBefore, periods));
        built.AddRange(RollUp(PeriodType.Year, PeriodType.Month, completeBefore, periods));
        if (built.Count > 0) _log.LogInformation("Summarised {Count} period(s).", built.Count);
        return built;
    }

    /// <summary>
    /// Summarises a period that may not have ended yet (for an on-demand report), from the days finished so far.
    /// It is summarised again automatically once it has ended.
    /// </summary>
    public void RunPartial(PeriodType type, DateOnly start, DateOnly completeBefore, Periods periods)
    {
        Run(completeBefore, periods);
        if (type == PeriodType.Day) return;
        if (type is PeriodType.Quarter or PeriodType.Year)
        {
            for (var m = start; m < periods.End(type, start) && m < completeBefore; m = m.AddMonths(1))
                if (periods.End(PeriodType.Month, m) > completeBefore) RollOne(PeriodType.Month, PeriodType.Day, m, periods);
            RollOne(type, PeriodType.Month, start, periods);
        }
        else RollOne(type, PeriodType.Day, start, periods);
    }

    private IEnumerable<(PeriodType, DateOnly)> RollDays(DateOnly completeBefore)
    {
        var result = new List<(PeriodType, DateOnly)>();
        var done = DoneTimes(PeriodType.Day);
        foreach (var day in _store.DailyFiles())
        {
            if (day >= completeBefore) continue;
            var lastWrite = _store.DailyLastWriteUtc(day);
            if (done.TryGetValue(day, out var doneUtc) && doneUtc >= lastWrite) continue;

            using (_store.OpenDaily(day)) { }   // make sure the tables exist
            using var c = _store.OpenSummary();
            using (var attach = c.CreateCommand())
            {
                attach.CommandText = "ATTACH DATABASE $p AS d";
                attach.Parameters.AddWithValue("$p", _store.DailyPath(day));
                attach.ExecuteNonQuery();
            }
            try
            {
                using var tx = c.BeginTransaction();
                string d = AuditStore.FormatDate(day);
                Exec(c, tx, "DELETE FROM file_rollup WHERE period='Day' AND period_start=$s", d);
                Exec(c, tx, "DELETE FROM logon_rollup WHERE period='Day' AND period_start=$s", d);
                Exec(c, tx, """
                    INSERT INTO file_rollup
                    SELECT 'Day', $s, process, user, path, action, SUM(count), MIN(time_first), MAX(time_last)
                    FROM d.file_activity GROUP BY process, user, path, action
                    """, d);
                Exec(c, tx, """
                    INSERT INTO logon_rollup
                    SELECT 'Day', $s, user, action, logon_type_name, source, COUNT(*), MIN(time), MAX(time)
                    FROM d.logon_events GROUP BY user, action, logon_type_name, source
                    """, d);
                MarkDone(c, tx, PeriodType.Day, day);
                tx.Commit();
            }
            finally
            {
                AuditStore.Exec(c, "DETACH DATABASE d");
            }
            result.Add((PeriodType.Day, day));
        }
        return result;
    }

    private IEnumerable<(PeriodType, DateOnly)> RollUp(PeriodType target, PeriodType source, DateOnly completeBefore, Periods periods)
    {
        var result = new List<(PeriodType, DateOnly)>();
        var sourceDone = DoneTimes(source);
        var targetDone = DoneTimes(target);

        var groups = sourceDone.GroupBy(kv => periods.Start(target, kv.Key));
        foreach (var g in groups.OrderBy(g => g.Key))
        {
            var start = g.Key;
            var end = periods.End(target, start);
            if (end > completeBefore) continue;   // period not over yet
            var newestSource = g.Max(kv => kv.Value);
            if (targetDone.TryGetValue(start, out var done) && done >= newestSource) continue;
            RollOne(target, source, start, periods);
            result.Add((target, start));
        }
        return result;
    }

    private void RollOne(PeriodType target, PeriodType source, DateOnly start, Periods periods)
    {
        var end = periods.End(target, start);
        using var c = _store.OpenSummary();
        using var tx = c.BeginTransaction();
        string s = AuditStore.FormatDate(start), e = AuditStore.FormatDate(end);
        string t = target.ToString(), src = source.ToString();
        Exec(c, tx, "DELETE FROM file_rollup WHERE period=$t AND period_start=$s", s, t);
        Exec(c, tx, "DELETE FROM logon_rollup WHERE period=$t AND period_start=$s", s, t);
        Exec(c, tx, """
            INSERT INTO file_rollup
            SELECT $t, $s, process, user, path, action, SUM(count), MIN(first_seen), MAX(last_seen)
            FROM file_rollup WHERE period=$src AND period_start >= $s AND period_start < $e
            GROUP BY process, user, path, action
            """, s, t, src, e);
        Exec(c, tx, """
            INSERT INTO logon_rollup
            SELECT $t, $s, user, action, logon_type_name, source, SUM(count), MIN(first_seen), MAX(last_seen)
            FROM logon_rollup WHERE period=$src AND period_start >= $s AND period_start < $e
            GROUP BY user, action, logon_type_name, source
            """, s, t, src, e);
        MarkDone(c, tx, target, start);
        tx.Commit();
    }

    /// <summary>When each period of a type was last summarised (UTC).</summary>
    public Dictionary<DateOnly, DateTime> DoneTimes(PeriodType type)
    {
        var result = new Dictionary<DateOnly, DateTime>();
        using var c = _store.OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT period_start, done_utc FROM rollup_done WHERE period=$t";
        cmd.Parameters.AddWithValue("$t", type.ToString());
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result[AuditStore.ParseDate(r.GetString(0))] =
                DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        return result;
    }

    private static void MarkDone(SqliteConnection c, SqliteTransaction tx, PeriodType type, DateOnly start)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO rollup_done VALUES ($t,$s,$d)";
        cmd.Parameters.AddWithValue("$t", type.ToString());
        cmd.Parameters.AddWithValue("$s", AuditStore.FormatDate(start));
        cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void Exec(SqliteConnection c, SqliteTransaction tx, string sql, string s, string? t = null, string? src = null, string? e = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$s", s);
        if (t != null) cmd.Parameters.AddWithValue("$t", t);
        if (src != null) cmd.Parameters.AddWithValue("$src", src);
        if (e != null) cmd.Parameters.AddWithValue("$e", e);
        cmd.ExecuteNonQuery();
    }
}
