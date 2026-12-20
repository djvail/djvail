using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VailITSystemAudit.Model;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Reporting;

/// <summary>
/// Writes the monthly / quarterly / yearly reports: one HTML page plus CSV files (every row) into
///   &lt;ReportFolder&gt;\Monthly\2026-11\, \Quarterly\2026-Q4\, \Yearly\2026\
/// Reports are built from the summaries, so they are fast even for a year of data.
/// </summary>
public sealed class ReportGenerator
{
    private readonly AuditStore _store;
    private readonly ILogger _log;

    public ReportGenerator(AuditStore store, ILogger<ReportGenerator>? log = null)
    {
        _store = store;
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    public sealed record Section(string Title, string Note, string[] Headers, List<object?[]> Rows, string CsvName, int HtmlLimit);

    public static string FolderFor(string reportRoot, PeriodType type, DateOnly start, Periods periods) =>
        Path.Combine(reportRoot, Periods.Name(type), periods.Label(type, start));

    /// <returns>The folder the report was written to.</returns>
    public string Generate(PeriodType type, DateOnly start, Periods periods, string reportRoot, string serverName, int topN, bool writeCsv)
    {
        var end = periods.End(type, start);
        string label = periods.Label(type, start);
        string folder = FolderFor(reportRoot, type, start, periods);
        Directory.CreateDirectory(folder);

        using var c = _store.OpenSummary();
        string t = type.ToString(), s = AuditStore.FormatDate(start), e = AuditStore.FormatDate(end);

        var overview = BuildOverview(c, t, s, e);
        var sections = BuildSections(c, type, t, s, e, topN);

        string baseName = Safe($"{serverName}_{Periods.Name(type)}_{label}");
        File.WriteAllText(Path.Combine(folder, baseName + ".html"),
            RenderHtml(type, start, periods, serverName, overview, sections), Encoding.UTF8);

        if (writeCsv)
            foreach (var sec in sections)
                WriteCsv(Path.Combine(folder, $"{baseName}_{sec.CsvName}.csv"), sec.Headers, sec.Rows);

        MarkReportDone(c, type, start, folder);
        _log.LogInformation("Wrote {Period} report {Label} to {Folder}", Periods.Name(type), label, folder);
        return folder;
    }

    // ------------------------------------------------------------------------------------------

    private const string Pivot = """
        SUM(CASE WHEN action='Created'  THEN count ELSE 0 END),
        SUM(CASE WHEN action='Modified' THEN count ELSE 0 END),
        SUM(CASE WHEN action='Deleted'  THEN count ELSE 0 END),
        SUM(CASE WHEN action='Renamed'  THEN count ELSE 0 END),
        SUM(CASE WHEN action='Denied'   THEN count ELSE 0 END),
        SUM(count)
        """;
    private static readonly string[] ActionHeaders = ["Created", "Modified", "Deleted", "Renamed", "Denied", "Total"];

    private static List<(string Label, string Value)> BuildOverview(SqliteConnection c, string t, string s, string e)
    {
        var f = Query(c, $"""
            SELECT {Pivot}, COUNT(DISTINCT path), COUNT(DISTINCT process), COUNT(DISTINCT user)
            FROM file_rollup WHERE period=$t AND period_start=$s
            """, t, s, e).FirstOrDefault() ?? [];
        var l = Query(c, """
            SELECT SUM(CASE WHEN action='Logon' THEN count ELSE 0 END),
                   SUM(CASE WHEN action='FailedLogon' THEN count ELSE 0 END),
                   COUNT(DISTINCT CASE WHEN action='Logon' THEN user END)
            FROM logon_rollup WHERE period=$t AND period_start=$s
            """, t, s, e).FirstOrDefault() ?? [];
        var u = Query(c, """
            SELECT SUM(CASE WHEN status='Installed' THEN 1 ELSE 0 END),
                   SUM(CASE WHEN status='Failed' THEN 1 ELSE 0 END),
                   SUM(CASE WHEN status='Removed' THEN 1 ELSE 0 END)
            FROM update_history WHERE time >= $s AND time < $e
            """, t, s, e).FirstOrDefault() ?? [];

        static string N(object?[] row, int i) => i < row.Length ? Num(row[i]) : "0";
        return
        [
            ("File actions", N(f, 5)), ("Created", N(f, 0)), ("Modified", N(f, 1)), ("Deleted", N(f, 2)), ("Renamed", N(f, 3)),
            ("Share access denied", N(f, 4)), ("Files touched", N(f, 6)), ("Processes", N(f, 7)), ("User accounts", N(f, 8)),
            ("Logons", N(l, 0)), ("Failed logons", N(l, 1)), ("Users logged on", N(l, 2)),
            ("Updates installed", N(u, 0)), ("Updates failed", N(u, 1)), ("Software removed", N(u, 2)),
        ];
    }

    private static List<Section> BuildSections(SqliteConnection c, PeriodType type, string t, string s, string e, int topN)
    {
        var list = new List<Section>();

        if (type is PeriodType.Quarter or PeriodType.Year)
        {
            list.Add(new("File activity by month", "Totals for each month of the period.",
                ["Month", .. ActionHeaders, "Files"],
                Query(c, $"""
                    SELECT substr(period_start,1,7), {Pivot}, COUNT(DISTINCT path) FROM file_rollup
                    WHERE period='Month' AND period_start >= $s AND period_start < $e
                    GROUP BY period_start ORDER BY period_start
                    """, t, s, e), "by_month", int.MaxValue));
        }

        list.Add(new("File activity by user", "Which accounts changed files.",
            ["User", .. ActionHeaders, "Files", "Processes"],
            Query(c, $"""
                SELECT user, {Pivot}, COUNT(DISTINCT path), COUNT(DISTINCT process) FROM file_rollup
                WHERE period=$t AND period_start=$s GROUP BY user ORDER BY SUM(count) DESC
                """, t, s, e), "files_by_user", topN));

        list.Add(new("File activity by process", "Which programs changed files.",
            ["Process", .. ActionHeaders, "Files", "Users"],
            Query(c, $"""
                SELECT process, {Pivot}, COUNT(DISTINCT path), COUNT(DISTINCT user) FROM file_rollup
                WHERE period=$t AND period_start=$s GROUP BY process ORDER BY SUM(count) DESC
                """, t, s, e), "files_by_process", topN));

        list.Add(new("File activity by process and user", "Each program, split by the account it ran as.",
            ["Process", "User", .. ActionHeaders, "Files"],
            Query(c, $"""
                SELECT process, user, {Pivot}, COUNT(DISTINCT path) FROM file_rollup
                WHERE period=$t AND period_start=$s GROUP BY process, user ORDER BY SUM(count) DESC
                """, t, s, e), "files_by_process_user", topN));

        list.Add(new("Network share activity by user", "Changes made through SMB shares by remote users (Detailed File Share auditing, event 5145). " +
                     "Deleted also covers files renamed or moved. The client address is in the daily CSV logs.",
            ["User", .. ActionHeaders, "Files", "First", "Last"],
            Query(c, $"""
                SELECT user, {Pivot}, COUNT(DISTINCT path), MIN(first_seen), MAX(last_seen) FROM file_rollup
                WHERE period=$t AND period_start=$s AND process='SMB share' GROUP BY user ORDER BY SUM(count) DESC
                """, t, s, e), "share_activity_by_user", topN));

        list.Add(new("Share access denied", "Requests to open files through a network share that Windows refused.",
            ["File", "User", "Count", "First", "Last"],
            Query(c, """
                SELECT path, user, count, first_seen, last_seen FROM file_rollup
                WHERE period=$t AND period_start=$s AND action='Denied' ORDER BY count DESC
                """, t, s, e), "share_access_denied", topN));

        list.Add(new("Most active files", "Files with the most actions, and who changed them.",
            ["File", .. ActionHeaders, "Processes", "Users", "First", "Last"],
            Query(c, $"""
                SELECT path, {Pivot}, replace(group_concat(DISTINCT process), ',', ', '), replace(group_concat(DISTINCT user), ',', ', '), MIN(first_seen), MAX(last_seen)
                FROM file_rollup WHERE period=$t AND period_start=$s GROUP BY path ORDER BY SUM(count) DESC
                """, t, s, e), "files", topN));

        list.Add(new("Deleted files", "Every file deleted in the period.",
            ["File", "Process", "User", "Count", "First", "Last"],
            Query(c, """
                SELECT path, process, user, count, first_seen, last_seen FROM file_rollup
                WHERE period=$t AND period_start=$s AND action='Deleted' ORDER BY first_seen
                """, t, s, e), "deleted_files", topN));

        list.Add(new("Logons by user", "Logon types recorded are set in the settings (Logons:LogonTypes).",
            ["User", "Logons", "Logoffs", "Failed", "Locks", "Unlocks", "RDP reconnects", "RDP disconnects", "First", "Last"],
            Query(c, """
                SELECT user,
                    SUM(CASE WHEN action='Logon' THEN count ELSE 0 END), SUM(CASE WHEN action='Logoff' THEN count ELSE 0 END),
                    SUM(CASE WHEN action='FailedLogon' THEN count ELSE 0 END), SUM(CASE WHEN action='Lock' THEN count ELSE 0 END),
                    SUM(CASE WHEN action='Unlock' THEN count ELSE 0 END), SUM(CASE WHEN action='RdpReconnect' THEN count ELSE 0 END),
                    SUM(CASE WHEN action='RdpDisconnect' THEN count ELSE 0 END), MIN(first_seen), MAX(last_seen)
                FROM logon_rollup WHERE period=$t AND period_start=$s AND action <> 'SecurityLogCleared'
                GROUP BY user ORDER BY SUM(count) DESC
                """, t, s, e), "logons_by_user", topN));

        list.Add(new("Logons by type and source", "How and from where each account logged on.",
            ["User", "Event", "Logon type", "Source", "Count", "First", "Last"],
            Query(c, """
                SELECT user, action, logon_type_name, source, count, first_seen, last_seen FROM logon_rollup
                WHERE period=$t AND period_start=$s ORDER BY action='FailedLogon' DESC, count DESC
                """, t, s, e), "logons_detail", topN));

        list.Add(new("Security log cleared", "Clearing the Security log can hide activity - every occurrence is listed.",
            ["User", "Count", "First", "Last"],
            Query(c, """
                SELECT user, count, first_seen, last_seen FROM logon_rollup
                WHERE period=$t AND period_start=$s AND action='SecurityLogCleared'
                """, t, s, e), "security_log_cleared", int.MaxValue));

        list.Add(new("System updates", "Windows Update, Windows packages, drivers and software installs/removals.",
            ["Time", "Category", "Status", "Title", "Details"],
            Query(c, """
                SELECT time, category, status, title, details FROM update_history
                WHERE time >= $s AND time < $e ORDER BY time
                """, t, s, e), "updates", int.MaxValue));

        return list;
    }

    // ------------------------------------------------------------------------------------------

    private static string RenderHtml(PeriodType type, DateOnly start, Periods periods, string server,
                                     List<(string Label, string Value)> overview, List<Section> sections)
    {
        static string H(object? v) => WebUtility.HtmlEncode(Cell(v));
        string range = $"{start:yyyy-MM-dd} to {periods.LastDay(type, start):yyyy-MM-dd}";
        var sb = new StringBuilder(64 * 1024);
        sb.Append($$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8">
            <title>{{H(server)}} - {{Periods.Name(type)}} System Audit {{H(periods.Label(type, start))}}</title>
            <style>
            body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1f2933;background:#fff}
            h1{margin:0 0 4px;font-size:24px} h2{margin:32px 0 4px;font-size:18px;border-bottom:2px solid #2f6db5;padding-bottom:4px}
            .meta{color:#52606d;margin-bottom:16px} .note{color:#52606d;font-size:13px;margin:0 0 8px}
            .cards{display:flex;flex-wrap:wrap;gap:8px} .card{border:1px solid #d9e2ec;border-radius:6px;padding:8px 12px;min-width:120px}
            .card b{display:block;font-size:20px} .card span{font-size:12px;color:#52606d}
            table{border-collapse:collapse;width:100%;font-size:13px} th,td{border:1px solid #d9e2ec;padding:4px 6px;text-align:left;vertical-align:top}
            th{background:#f0f4f8} td.n{text-align:right;font-variant-numeric:tabular-nums} tr:nth-child(even) td{background:#fafcfe}
            td{word-break:break-word} .more{font-size:12px;color:#52606d}
            </style></head><body>
            <h1>VailIT System Audit - {{Periods.Name(type)}} Report</h1>
            <div class="meta">Server: <b>{{H(server)}}</b> &nbsp;|&nbsp; Period: <b>{{H(periods.Label(type, start))}}</b> ({{range}})
            &nbsp;|&nbsp; Generated: {{DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}}</div>
            <div class="cards">
            """);
        foreach (var (label, value) in overview)
            sb.Append($"<div class=\"card\"><b>{H(value)}</b><span>{H(label)}</span></div>");
        sb.Append("</div>\n");

        foreach (var sec in sections)
        {
            sb.Append($"<h2>{H(sec.Title)}</h2><p class=\"note\">{H(sec.Note)}</p>");
            if (sec.Rows.Count == 0) { sb.Append("<p class=\"note\">None recorded.</p>\n"); continue; }
            sb.Append("<table><tr>");
            foreach (var h in sec.Headers) sb.Append($"<th>{H(h)}</th>");
            sb.Append("</tr>\n");
            foreach (var row in sec.Rows.Take(sec.HtmlLimit))
            {
                sb.Append("<tr>");
                foreach (var v in row)
                    sb.Append(v is long or int or double ? $"<td class=\"n\">{H(v)}</td>" : $"<td>{H(v)}</td>");
                sb.Append("</tr>\n");
            }
            sb.Append("</table>");
            if (sec.Rows.Count > sec.HtmlLimit)
                sb.Append($"<p class=\"more\">Showing {sec.HtmlLimit:N0} of {sec.Rows.Count:N0} rows - see the {H(sec.CsvName)} CSV file for all of them.</p>");
            sb.Append('\n');
        }
        sb.Append("</body></html>\n");
        return sb.ToString();
    }

    public static void WriteCsv(string path, string[] headers, IEnumerable<object?[]> rows)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        w.WriteLine(string.Join(",", headers.Select(CsvField)));
        foreach (var r in rows) w.WriteLine(string.Join(",", r.Select(v => CsvField(v is null or DBNull ? "" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""))));
    }

    private static string CsvField(string s)
    {
        // Leading = + - @ would be run as formulas by Excel; prefix them so a file name can't become a formula.
        if (s.Length > 0 && "=+-@".Contains(s[0]) && !double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _)) s = "'" + s;
        return s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static string Cell(object? v) => v switch
    {
        null or DBNull => "",
        long l => l.ToString("N0", CultureInfo.InvariantCulture),
        double d => d.ToString("N0", CultureInfo.InvariantCulture),
        string str => str,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private static string Num(object? v) => v is null or DBNull ? "0" : Cell(v);

    private static List<object?[]> Query(SqliteConnection c, string sql, string t, string s, string e)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        if (sql.Contains("$t")) cmd.Parameters.AddWithValue("$t", t);
        if (sql.Contains("$s")) cmd.Parameters.AddWithValue("$s", s);
        if (sql.Contains("$e")) cmd.Parameters.AddWithValue("$e", e);
        using var r = cmd.ExecuteReader();
        var rows = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static void MarkReportDone(SqliteConnection c, PeriodType type, DateOnly start, string folder)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO report_done VALUES ($t,$s,$d,$f)";
        cmd.Parameters.AddWithValue("$t", type.ToString());
        cmd.Parameters.AddWithValue("$s", AuditStore.FormatDate(start));
        cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$f", folder);
        cmd.ExecuteNonQuery();
    }

    /// <summary>When each report of a type was last written (UTC).</summary>
    public Dictionary<DateOnly, DateTime> DoneTimes(PeriodType type)
    {
        var result = new Dictionary<DateOnly, DateTime>();
        using var c = _store.OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT period_start, done_utc FROM report_done WHERE period=$t";
        cmd.Parameters.AddWithValue("$t", type.ToString());
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result[AuditStore.ParseDate(r.GetString(0))] =
                DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        return result;
    }

    internal static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        return new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
    }
}
