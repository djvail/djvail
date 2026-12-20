using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.Storage;

/// <summary>
/// SQLite storage.
///   Data\Daily\audit-yyyy-MM-dd.db  one file per day with every recorded event (the "daily log").
///   Data\summary.db                 rollups (day/week/month/quarter/year), update history and service state.
/// One file per day keeps writes small and makes retention a simple file delete.
/// Times are stored as local time text "yyyy-MM-dd HH:mm:ss", which sorts correctly.
/// </summary>
public sealed class AuditStore
{
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss";
    public const string DateFormat = "yyyy-MM-dd";
    private const string DailyPrefix = "audit-";

    private readonly string _dailyFolder;
    private readonly string _summaryPath;
    private readonly ILogger _log;
    private readonly HashSet<DateOnly> _initializedDays = [];
    private readonly Lock _initLock = new();
    private bool _summaryInitialized;

    public AuditStore(AuditOptions options, ILogger<AuditStore>? log = null)
        : this(options.DailyDataFolder, options.SummaryDatabasePath, log) { }

    public AuditStore(string dailyFolder, string summaryPath, ILogger? log = null)
    {
        _dailyFolder = dailyFolder;
        _summaryPath = summaryPath;
        _log = log ?? NullLogger.Instance;
    }

    public string DailyFolder => _dailyFolder;
    public string SummaryPath => _summaryPath;

    public static string FormatTime(DateTime t) => t.ToString(TimeFormat, CultureInfo.InvariantCulture);
    public static string FormatDate(DateOnly d) => d.ToString(DateFormat, CultureInfo.InvariantCulture);
    public static DateTime ParseTime(string s) => DateTime.ParseExact(s, TimeFormat, CultureInfo.InvariantCulture);
    public static DateOnly ParseDate(string s) => DateOnly.ParseExact(s[..10], DateFormat, CultureInfo.InvariantCulture);

    public string DailyPath(DateOnly day) => Path.Combine(_dailyFolder, $"{DailyPrefix}{FormatDate(day)}.db");

    /// <summary>Days that have a daily file, oldest first.</summary>
    public IReadOnlyList<DateOnly> DailyFiles()
    {
        if (!Directory.Exists(_dailyFolder)) return [];
        var list = new List<DateOnly>();
        foreach (var f in Directory.EnumerateFiles(_dailyFolder, DailyPrefix + "*.db"))
        {
            var name = Path.GetFileNameWithoutExtension(f)[DailyPrefix.Length..];
            if (DateOnly.TryParseExact(name, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) list.Add(d);
        }
        list.Sort();
        return list;
    }

    /// <summary>Last time anything was written to a day's file (including its write-ahead log).</summary>
    public DateTime DailyLastWriteUtc(DateOnly day)
    {
        var path = DailyPath(day);
        var t = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        var wal = path + "-wal";
        if (File.Exists(wal)) { var w = File.GetLastWriteTimeUtc(wal); if (w > t) t = w; }
        return t;
    }

    // ------------------------------------------------------------------------------------------
    // Connections and schema
    // ------------------------------------------------------------------------------------------

    public SqliteConnection OpenSummary()
    {
        var c = Open(_summaryPath);
        lock (_initLock)
        {
            if (!_summaryInitialized) { Exec(c, SummarySchema); _summaryInitialized = true; }
        }
        return c;
    }

    public SqliteConnection OpenDaily(DateOnly day)
    {
        var c = Open(DailyPath(day));
        lock (_initLock)
        {
            if (_initializedDays.Add(day)) Exec(c, DailySchema);
        }
        return c;
    }

    private static SqliteConnection Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        Exec(c, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=10000; PRAGMA cache_size=-512;");
        return c;
    }

    internal static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private const string DailySchema = """
        CREATE TABLE IF NOT EXISTS file_activity (
            time_first TEXT NOT NULL, time_last TEXT NOT NULL, action TEXT NOT NULL, path TEXT NOT NULL,
            process TEXT NOT NULL, process_path TEXT NOT NULL, pid INTEGER NOT NULL, user TEXT NOT NULL,
            count INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS logon_events (
            time TEXT NOT NULL, event_id INTEGER NOT NULL, action TEXT NOT NULL, user TEXT NOT NULL,
            logon_type INTEGER NOT NULL, logon_type_name TEXT NOT NULL, source TEXT NOT NULL,
            workstation TEXT NOT NULL, process TEXT NOT NULL, status TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS update_events (
            time TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, title TEXT NOT NULL,
            source TEXT NOT NULL, event_id INTEGER NOT NULL, details TEXT NOT NULL);
        """;

    private const string SummarySchema = """
        CREATE TABLE IF NOT EXISTS file_rollup (
            period TEXT NOT NULL, period_start TEXT NOT NULL, process TEXT NOT NULL, user TEXT NOT NULL,
            path TEXT NOT NULL, action TEXT NOT NULL, count INTEGER NOT NULL,
            first_seen TEXT NOT NULL, last_seen TEXT NOT NULL,
            PRIMARY KEY (period, period_start, process, user, path, action)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS logon_rollup (
            period TEXT NOT NULL, period_start TEXT NOT NULL, user TEXT NOT NULL, action TEXT NOT NULL,
            logon_type_name TEXT NOT NULL, source TEXT NOT NULL, count INTEGER NOT NULL,
            first_seen TEXT NOT NULL, last_seen TEXT NOT NULL,
            PRIMARY KEY (period, period_start, user, action, logon_type_name, source)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS update_history (
            time TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, title TEXT NOT NULL,
            source TEXT NOT NULL, event_id INTEGER NOT NULL, details TEXT NOT NULL,
            UNIQUE (time, source, event_id, title));
        CREATE TABLE IF NOT EXISTS rollup_done (
            period TEXT NOT NULL, period_start TEXT NOT NULL, done_utc TEXT NOT NULL,
            PRIMARY KEY (period, period_start)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS report_done (
            period TEXT NOT NULL, period_start TEXT NOT NULL, done_utc TEXT NOT NULL, folder TEXT NOT NULL,
            PRIMARY KEY (period, period_start)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS archive_done (
            period_start TEXT NOT NULL PRIMARY KEY, zip_path TEXT NOT NULL, copied_to TEXT NOT NULL,
            done_utc TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS state (key TEXT NOT NULL PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
        """;

    // ------------------------------------------------------------------------------------------
    // Writing events
    // ------------------------------------------------------------------------------------------

    /// <summary>Writes a batch, each record into the file for its own day. Updates are also kept in update_history.</summary>
    public void Write(IReadOnlyCollection<FileActivity> files, IReadOnlyCollection<LogonRecord> logons,
                      IReadOnlyCollection<UpdateRecord> updates, IReadOnlyDictionary<string, string>? state = null)
    {
        var days = files.Select(f => DateOnly.FromDateTime(f.Time))
            .Concat(logons.Select(l => DateOnly.FromDateTime(l.Time)))
            .Concat(updates.Select(u => DateOnly.FromDateTime(u.Time)))
            .Distinct();

        foreach (var day in days)
        {
            using var c = OpenDaily(day);
            using var tx = c.BeginTransaction();
            WriteFiles(c, tx, files.Where(f => DateOnly.FromDateTime(f.Time) == day));
            WriteLogons(c, tx, logons.Where(l => DateOnly.FromDateTime(l.Time) == day));
            WriteUpdates(c, tx, "update_events", false, updates.Where(u => DateOnly.FromDateTime(u.Time) == day));
            tx.Commit();
        }

        if (updates.Count > 0 || state is { Count: > 0 })
        {
            using var c = OpenSummary();
            using var tx = c.BeginTransaction();
            WriteUpdates(c, tx, "update_history", true, updates);
            if (state != null)
                foreach (var (k, v) in state) SetState(c, tx, k, v);
            tx.Commit();
        }
    }

    private static void WriteFiles(SqliteConnection c, SqliteTransaction tx, IEnumerable<FileActivity> rows)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO file_activity VALUES ($tf,$tl,$a,$p,$pr,$pp,$pid,$u,$n)";
        var p = AddParams(cmd, "$tf", "$tl", "$a", "$p", "$pr", "$pp", "$pid", "$u", "$n");
        foreach (var f in rows)
        {
            p[0].Value = FormatTime(f.Time); p[1].Value = FormatTime(f.LastTime); p[2].Value = f.Action.ToString();
            p[3].Value = f.Path; p[4].Value = f.Process; p[5].Value = f.ProcessPath; p[6].Value = f.ProcessId;
            p[7].Value = f.User; p[8].Value = f.Count;
            cmd.ExecuteNonQuery();
        }
    }

    private static void WriteLogons(SqliteConnection c, SqliteTransaction tx, IEnumerable<LogonRecord> rows)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO logon_events VALUES ($t,$e,$a,$u,$lt,$ltn,$s,$w,$p,$st)";
        var p = AddParams(cmd, "$t", "$e", "$a", "$u", "$lt", "$ltn", "$s", "$w", "$p", "$st");
        foreach (var l in rows)
        {
            p[0].Value = FormatTime(l.Time); p[1].Value = l.EventId; p[2].Value = l.Action; p[3].Value = l.User;
            p[4].Value = l.LogonType; p[5].Value = l.LogonTypeName; p[6].Value = l.SourceAddress;
            p[7].Value = l.Workstation; p[8].Value = l.Process; p[9].Value = l.Status;
            cmd.ExecuteNonQuery();
        }
    }

    private static void WriteUpdates(SqliteConnection c, SqliteTransaction tx, string table, bool ignoreDuplicates, IEnumerable<UpdateRecord> rows)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"INSERT {(ignoreDuplicates ? "OR IGNORE " : "")}INTO {table} VALUES ($t,$c,$s,$ti,$so,$e,$d)";
        var p = AddParams(cmd, "$t", "$c", "$s", "$ti", "$so", "$e", "$d");
        foreach (var u in rows)
        {
            p[0].Value = FormatTime(u.Time); p[1].Value = u.Category; p[2].Value = u.Status; p[3].Value = u.Title;
            p[4].Value = u.Source; p[5].Value = u.EventId; p[6].Value = u.Details;
            cmd.ExecuteNonQuery();
        }
    }

    private static SqliteParameter[] AddParams(SqliteCommand cmd, params string[] names) =>
        names.Select(n => cmd.Parameters.Add(new SqliteParameter { ParameterName = n })).ToArray();   // type taken from each value

    // ------------------------------------------------------------------------------------------
    // State (event log positions etc.)
    // ------------------------------------------------------------------------------------------

    public string? GetState(string key)
    {
        using var c = OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM state WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetState(string key, string value)
    {
        using var c = OpenSummary();
        SetState(c, null, key, value);
    }

    private static void SetState(SqliteConnection c, SqliteTransaction? tx, string key, string value)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO state(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Deletes a day's file (retention). SQLite pooling is off, so nothing holds it open.</summary>
    public bool DeleteDaily(DateOnly day)
    {
        var path = DailyPath(day);
        try
        {
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(f)) File.Delete(f);
            lock (_initLock) _initializedDays.Remove(day);
            return true;
        }
        catch (IOException ex)
        {
            _log.LogWarning(ex, "Could not delete {Path}", path);
            return false;
        }
    }
}
