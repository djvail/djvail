using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using VailITTopUsage.Model;

namespace VailITTopUsage.Storage;

/// <summary>
/// All database access. The database is one SQLite file (VailITTopUsage.db in the data folder);
/// open it with any SQLite tool, e.g. "DB Browser for SQLite", to explore the data yourself.
///
/// Tables (ts = Unix seconds, UTC, of the start of the minute or hour):
///   apps         id -> key (file name, lower case) and display name.
///   app_minute   one row per stored app per minute. CPU = average % of the machine; bytes = totals.
///   sys_minute   one row per minute for the whole machine (rates = per-second averages).
///   app_hour     the same as app_minute, summed up per hour. Kept much longer, used by long reports.
///   sys_hour     the same as sys_minute, per hour.
///   alerts       every alert that fired.
///   meta         small key/value facts (schema version, last hourly summary).
/// </summary>
public sealed class UsageStore
{
    private const int SchemaVersion = 1;
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, long> _appIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _appNames = new(StringComparer.Ordinal);
    private readonly Lock _writeGate = new();

    public UsageStore(string databasePath)
    {
        DatabasePath = databasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,          // the app writes once a minute: no point keeping a connection (and its cache) alive
            DefaultTimeout = 30,
        }.ToString();
        Initialize();
    }

    public string DatabasePath { get; }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Execute(c, "PRAGMA cache_size = -512;");   // 512 KB page cache per connection: plenty for this workload
        return c;
    }

    private void Initialize()
    {
        using var db = Open();
        Execute(db, "PRAGMA auto_vacuum = INCREMENTAL;");
        Execute(db, "PRAGMA journal_mode = WAL;");
        Execute(db, """
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS apps (
                id   INTEGER PRIMARY KEY,
                key  TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS app_minute (
                ts INTEGER NOT NULL, app_id INTEGER NOT NULL,
                cpu REAL NOT NULL, cpu_max REAL NOT NULL, mem_avg REAL NOT NULL, mem_max REAL NOT NULL,
                io_read REAL NOT NULL, io_write REAL NOT NULL, net_recv REAL NOT NULL, net_send REAL NOT NULL,
                instances INTEGER NOT NULL, minutes REAL NOT NULL,
                PRIMARY KEY (ts, app_id)) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS app_hour (
                ts INTEGER NOT NULL, app_id INTEGER NOT NULL,
                cpu REAL NOT NULL, cpu_max REAL NOT NULL, mem_avg REAL NOT NULL, mem_max REAL NOT NULL,
                io_read REAL NOT NULL, io_write REAL NOT NULL, net_recv REAL NOT NULL, net_send REAL NOT NULL,
                instances INTEGER NOT NULL, minutes REAL NOT NULL,
                PRIMARY KEY (ts, app_id)) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS sys_minute (
                ts INTEGER PRIMARY KEY,
                cpu REAL NOT NULL, cpu_max REAL NOT NULL, mem_used REAL NOT NULL, mem_total REAL NOT NULL,
                disk_read REAL NOT NULL, disk_write REAL NOT NULL, disk_busy REAL NOT NULL,
                net_recv REAL NOT NULL, net_send REAL NOT NULL, processes INTEGER NOT NULL,
                self_cpu REAL NOT NULL, self_mem REAL NOT NULL, minutes REAL NOT NULL);

            CREATE TABLE IF NOT EXISTS sys_hour (
                ts INTEGER PRIMARY KEY,
                cpu REAL NOT NULL, cpu_max REAL NOT NULL, mem_used REAL NOT NULL, mem_total REAL NOT NULL,
                disk_read REAL NOT NULL, disk_write REAL NOT NULL, disk_busy REAL NOT NULL,
                net_recv REAL NOT NULL, net_send REAL NOT NULL, processes INTEGER NOT NULL,
                self_cpu REAL NOT NULL, self_mem REAL NOT NULL, minutes REAL NOT NULL);

            CREATE TABLE IF NOT EXISTS alerts (
                ts INTEGER NOT NULL, rule TEXT NOT NULL, app TEXT NOT NULL, metric TEXT NOT NULL,
                value REAL NOT NULL, threshold REAL NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_alerts_ts ON alerts (ts);
            """);
        Execute(db, $"INSERT OR IGNORE INTO meta (key, value) VALUES ('schema_version', '{SchemaVersion}');");

        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id, key, name FROM apps;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            _appIds[r.GetString(1)] = r.GetInt64(0);
            _appNames[r.GetString(1)] = r.GetString(2);
        }
    }

    // ------------------------------------------------------------------ writing

    public void WriteMinute(MinuteRecord record)
    {
        lock (_writeGate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            long ts = ToUnix(record.Start);

            WriteSystemRow(db, tx, "sys_minute", ts, record.System);

            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO app_minute
                    (ts, app_id, cpu, cpu_max, mem_avg, mem_max, io_read, io_write, net_recv, net_send, instances, minutes)
                VALUES ($ts, $id, $cpu, $cpumax, $mem, $memmax, $ior, $iow, $nr, $ns, $inst, $min);
                """;
            var p = AddParameters(cmd, "$ts", "$id", "$cpu", "$cpumax", "$mem", "$memmax", "$ior", "$iow", "$nr", "$ns", "$inst", "$min");
            cmd.Prepare();
            foreach (var a in record.Apps)
            {
                p[0].Value = ts;
                p[1].Value = AppId(db, tx, a.Key, a.Name);
                p[2].Value = a.CpuPercent;
                p[3].Value = a.CpuMaxPercent;
                p[4].Value = a.MemoryAvgBytes;
                p[5].Value = a.MemoryMaxBytes;
                p[6].Value = a.IoReadBytes;
                p[7].Value = a.IoWriteBytes;
                p[8].Value = a.NetRecvBytes;
                p[9].Value = a.NetSendBytes;
                p[10].Value = a.Instances;
                p[11].Value = a.Minutes;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private static void WriteSystemRow(SqliteConnection db, SqliteTransaction tx, string table, long ts, SystemPeriodRow s)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            INSERT OR REPLACE INTO {table}
                (ts, cpu, cpu_max, mem_used, mem_total, disk_read, disk_write, disk_busy, net_recv, net_send, processes, self_cpu, self_mem, minutes)
            VALUES ($ts, $cpu, $cpumax, $mu, $mt, $dr, $dw, $db, $nr, $ns, $pc, $sc, $sm, $min);
            """;
        cmd.Parameters.AddWithValue("$ts", ts);
        cmd.Parameters.AddWithValue("$cpu", s.CpuPercent);
        cmd.Parameters.AddWithValue("$cpumax", s.CpuMaxPercent);
        cmd.Parameters.AddWithValue("$mu", s.MemoryUsedBytes);
        cmd.Parameters.AddWithValue("$mt", s.MemoryTotalBytes);
        cmd.Parameters.AddWithValue("$dr", s.DiskReadBytesPerSec);
        cmd.Parameters.AddWithValue("$dw", s.DiskWriteBytesPerSec);
        cmd.Parameters.AddWithValue("$db", s.DiskBusyPercent);
        cmd.Parameters.AddWithValue("$nr", s.NetRecvBytesPerSec);
        cmd.Parameters.AddWithValue("$ns", s.NetSendBytesPerSec);
        cmd.Parameters.AddWithValue("$pc", s.ProcessCount);
        cmd.Parameters.AddWithValue("$sc", s.SelfCpuPercent);
        cmd.Parameters.AddWithValue("$sm", s.SelfMemoryBytes);
        cmd.Parameters.AddWithValue("$min", s.Minutes);
        cmd.ExecuteNonQuery();
    }

    private long AppId(SqliteConnection db, SqliteTransaction tx, string key, string name)
    {
        if (_appIds.TryGetValue(key, out long id))
        {
            if (_appNames.TryGetValue(key, out var old) && old != name && name.Length > 0)
            {
                // A friendlier name became available (e.g. the app was first seen before it could be read).
                using var up = db.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE apps SET name = $n WHERE id = $id;";
                up.Parameters.AddWithValue("$n", name);
                up.Parameters.AddWithValue("$id", id);
                up.ExecuteNonQuery();
                _appNames[key] = name;
            }
            return id;
        }

        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO apps (key, name) VALUES ($k, $n) ON CONFLICT(key) DO UPDATE SET name = excluded.name RETURNING id;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$n", name.Length > 0 ? name : key);
        id = (long)cmd.ExecuteScalar()!;
        _appIds[key] = id;
        _appNames[key] = name;
        return id;
    }

    public void WriteAlert(AlertEvent e)
    {
        lock (_writeGate)
        {
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO alerts (ts, rule, app, metric, value, threshold) VALUES ($ts, $r, $a, $m, $v, $t);";
            cmd.Parameters.AddWithValue("$ts", ToUnix(e.Time));
            cmd.Parameters.AddWithValue("$r", e.Rule);
            cmd.Parameters.AddWithValue("$a", e.App);
            cmd.Parameters.AddWithValue("$m", e.Metric);
            cmd.Parameters.AddWithValue("$v", e.Value);
            cmd.Parameters.AddWithValue("$t", e.Threshold);
            cmd.ExecuteNonQuery();
        }
    }

    // ------------------------------------------------------------------ hourly summary and cleanup

    /// <summary>Builds the hourly summary for every completed hour not yet summarised. Cheap: runs once an hour.</summary>
    public int RollupHours(DateTime nowLocal)
    {
        lock (_writeGate)
        {
            using var db = Open();
            long end = ToUnix(nowLocal) / 3600 * 3600;                        // start of the current (unfinished) hour
            long start = ScalarLong(db, "SELECT CAST(value AS INTEGER) FROM meta WHERE key = 'hour_rollup_done';")
                         ?? (ScalarLong(db, "SELECT MIN(ts) FROM sys_minute;") is long first ? first / 3600 * 3600 : end);
            if (start >= end) return 0;

            using var tx = db.BeginTransaction();
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$a", start);
                cmd.Parameters.AddWithValue("$b", end);
                // CPU over the hour = sum(cpu x minutes) / minutes the machine was recorded, so an app that ran
                // for 10 minutes at 60 % shows as 10 % for the hour. Memory is the average WHILE it was running.
                cmd.CommandText = """
                    INSERT OR REPLACE INTO sys_hour
                        (ts, cpu, cpu_max, mem_used, mem_total, disk_read, disk_write, disk_busy, net_recv, net_send, processes, self_cpu, self_mem, minutes)
                    SELECT ts / 3600 * 3600,
                           SUM(cpu * minutes) / SUM(minutes), MAX(cpu_max),
                           SUM(mem_used * minutes) / SUM(minutes), MAX(mem_total),
                           SUM(disk_read * minutes) / SUM(minutes), SUM(disk_write * minutes) / SUM(minutes),
                           SUM(disk_busy * minutes) / SUM(minutes),
                           SUM(net_recv * minutes) / SUM(minutes), SUM(net_send * minutes) / SUM(minutes),
                           MAX(processes), SUM(self_cpu * minutes) / SUM(minutes), SUM(self_mem * minutes) / SUM(minutes),
                           SUM(minutes)
                    FROM sys_minute WHERE ts >= $a AND ts < $b
                    GROUP BY ts / 3600;

                    INSERT OR REPLACE INTO app_hour
                        (ts, app_id, cpu, cpu_max, mem_avg, mem_max, io_read, io_write, net_recv, net_send, instances, minutes)
                    SELECT m.ts / 3600 * 3600, m.app_id,
                           SUM(m.cpu * m.minutes) / s.minutes, MAX(m.cpu_max),
                           SUM(m.mem_avg * m.minutes) / SUM(m.minutes), MAX(m.mem_max),
                           SUM(m.io_read), SUM(m.io_write), SUM(m.net_recv), SUM(m.net_send),
                           MAX(m.instances), s.minutes
                    FROM app_minute m
                    JOIN sys_hour s ON s.ts = m.ts / 3600 * 3600
                    WHERE m.ts >= $a AND m.ts < $b
                    GROUP BY m.ts / 3600, m.app_id;
                    """;
                cmd.ExecuteNonQuery();
            }
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR REPLACE INTO meta (key, value) VALUES ('hour_rollup_done', $v);";
                cmd.Parameters.AddWithValue("$v", end.ToString());
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return (int)((end - start) / 3600);
        }
    }

    /// <summary>Deletes history older than the keep periods (0 = keep forever) and gives the space back to the disk.</summary>
    public void Cleanup(DateTime nowLocal, int minuteKeepDays, int hourKeepDays)
    {
        lock (_writeGate)
        {
            using var db = Open();
            long now = ToUnix(nowLocal);
            if (minuteKeepDays > 0)
            {
                long cut = now - minuteKeepDays * 86400L;
                Execute(db, $"DELETE FROM app_minute WHERE ts < {cut}; DELETE FROM sys_minute WHERE ts < {cut};");
            }
            if (hourKeepDays > 0)
            {
                long cut = now - hourKeepDays * 86400L;
                Execute(db, $"DELETE FROM app_hour WHERE ts < {cut}; DELETE FROM sys_hour WHERE ts < {cut}; DELETE FROM alerts WHERE ts < {cut};");
            }
            Execute(db, "PRAGMA incremental_vacuum;");
        }
    }

    // ------------------------------------------------------------------ reading

    /// <summary>App rows from the minute or hour table whose start is in [from, to).</summary>
    public List<AppPeriodRow> ReadAppRows(DateTime from, DateTime to, bool hourly)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            SELECT m.ts, a.key, a.name, m.cpu, m.cpu_max, m.mem_avg, m.mem_max, m.io_read, m.io_write,
                   m.net_recv, m.net_send, m.instances, m.minutes
            FROM {(hourly ? "app_hour" : "app_minute")} m JOIN apps a ON a.id = m.app_id
            WHERE m.ts >= $a AND m.ts < $b ORDER BY m.ts;
            """;
        cmd.Parameters.AddWithValue("$a", ToUnix(from));
        cmd.Parameters.AddWithValue("$b", ToUnix(to));
        var list = new List<AppPeriodRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AppPeriodRow(FromUnix(r.GetInt64(0)), r.GetString(1), r.GetString(2),
                r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetDouble(8),
                r.GetDouble(9), r.GetDouble(10), r.GetInt32(11), r.GetDouble(12)));
        }
        return list;
    }

    /// <summary>System rows from the minute or hour table whose start is in [from, to).</summary>
    public List<SystemPeriodRow> ReadSystemRows(DateTime from, DateTime to, bool hourly)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            SELECT ts, cpu, cpu_max, mem_used, mem_total, disk_read, disk_write, disk_busy, net_recv, net_send,
                   processes, self_cpu, self_mem, minutes
            FROM {(hourly ? "sys_hour" : "sys_minute")} WHERE ts >= $a AND ts < $b ORDER BY ts;
            """;
        cmd.Parameters.AddWithValue("$a", ToUnix(from));
        cmd.Parameters.AddWithValue("$b", ToUnix(to));
        var list = new List<SystemPeriodRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SystemPeriodRow(FromUnix(r.GetInt64(0)), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3),
                r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetDouble(8), r.GetDouble(9),
                r.GetInt32(10), r.GetDouble(11), r.GetDouble(12), r.GetDouble(13)));
        }
        return list;
    }

    public List<AlertEvent> ReadAlerts(DateTime from, DateTime to)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT ts, rule, app, metric, value, threshold FROM alerts WHERE ts >= $a AND ts < $b ORDER BY ts;";
        cmd.Parameters.AddWithValue("$a", ToUnix(from));
        cmd.Parameters.AddWithValue("$b", ToUnix(to));
        var list = new List<AlertEvent>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new AlertEvent(FromUnix(r.GetInt64(0)), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDouble(4), r.GetDouble(5), false));
        return list;
    }

    /// <summary>The oldest minute still kept in the per-minute table, if any.</summary>
    public DateTime? OldestMinute()
    {
        using var db = Open();
        return ScalarLong(db, "SELECT MIN(ts) FROM sys_minute;") is long ts ? FromUnix(ts) : null;
    }

    // ------------------------------------------------------------------ helpers

    public static long ToUnix(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToUnixTimeSeconds();
    public static DateTime FromUnix(long ts) => DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;

    private static void Execute(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long? ScalarLong(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt64(v);
    }

    private static SqliteParameter[] AddParameters(SqliteCommand cmd, params string[] names)
    {
        var list = new SqliteParameter[names.Length];
        for (int i = 0; i < names.Length; i++)
            list[i] = cmd.Parameters.Add(names[i], SqliteType.Real);
        list[0].SqliteType = SqliteType.Integer;
        list[1].SqliteType = SqliteType.Integer;
        return list;
    }
}
