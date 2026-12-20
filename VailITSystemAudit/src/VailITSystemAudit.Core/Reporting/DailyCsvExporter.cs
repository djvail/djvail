using Microsoft.Data.Sqlite;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Reporting;

/// <summary>Writes a finished day's detail as readable CSV files: Logs\Daily\yyyy-MM-dd\*.csv.</summary>
public sealed class DailyCsvExporter(AuditStore store)
{
    public string Export(DateOnly day, string dailyLogFolder, string serverName)
    {
        string folder = Path.Combine(dailyLogFolder, AuditStore.FormatDate(day));
        Directory.CreateDirectory(folder);
        string prefix = ReportGenerator.Safe($"{serverName}_{AuditStore.FormatDate(day)}");

        using var c = store.OpenDaily(day);
        Write(c, Path.Combine(folder, prefix + "_file_activity.csv"),
            ["First", "Last", "Action", "Count", "File", "Process", "Process path", "PID", "User"],
            "SELECT time_first, time_last, action, count, path, process, process_path, pid, user FROM file_activity ORDER BY time_first");
        Write(c, Path.Combine(folder, prefix + "_logons.csv"),
            ["Time", "Event ID", "Event", "User", "Logon type", "Type name", "Source", "Workstation", "Process", "Status"],
            "SELECT time, event_id, action, user, logon_type, logon_type_name, source, workstation, process, status FROM logon_events ORDER BY time");
        Write(c, Path.Combine(folder, prefix + "_updates.csv"),
            ["Time", "Category", "Status", "Title", "Source", "Event ID", "Details"],
            "SELECT time, category, status, title, source, event_id, details FROM update_events ORDER BY time");
        return folder;
    }

    private static void Write(SqliteConnection c, string path, string[] headers, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        ReportGenerator.WriteCsv(path, headers, Rows(r));
    }

    private static IEnumerable<object?[]> Rows(SqliteDataReader r)
    {
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            yield return row;
        }
    }
}
