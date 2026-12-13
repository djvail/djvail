using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using VailITNotes.Core.Sync;

namespace VailITNotes.SyncService;

/// <summary>A PC that has joined the sync space.</summary>
public sealed record DeviceRecord(string Id, string Name);

/// <summary>Result of an upload or delete: the new revision, or the service's current copy on conflict.</summary>
public sealed record WriteResult(long? Revision, RemoteNote? Conflict, bool NotFound = false);

/// <summary>
/// The service's database (one SQLite file). It holds only what the service needs and nothing it
/// could read notes with: encrypted note data, the wrapped sync key, the passphrase check value
/// (a hash), and the PCs' access tokens (hashed).
///
/// All methods are thread-safe (one connection, one lock; a single person's notes are a light load).
/// </summary>
public sealed class SyncStore : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly object _lock = new();

    public SyncStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());
        _conn.Open();
        Exec("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA secure_delete = ON; PRAGMA busy_timeout = 10000;");
        Exec("""
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS devices (
                id         TEXT PRIMARY KEY,
                name       TEXT NOT NULL,
                token_hash BLOB NOT NULL UNIQUE,
                created    INTEGER NOT NULL,
                last_seen  INTEGER,
                revoked    INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS notes (
                id        TEXT PRIMARY KEY,
                revision  INTEGER NOT NULL,
                data      TEXT,
                deleted   INTEGER NOT NULL DEFAULT 0,
                updated   INTEGER NOT NULL,
                device_id TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_notes_revision ON notes(revision);
            CREATE TABLE IF NOT EXISTS revisions (
                note_id   TEXT NOT NULL,
                revision  INTEGER NOT NULL,
                data      TEXT,
                deleted   INTEGER NOT NULL DEFAULT 0,
                created   INTEGER NOT NULL,
                device_id TEXT NOT NULL,
                PRIMARY KEY (note_id, revision));
            """);
        if (GetMeta("server_id") is null)
            SetMeta("server_id", Guid.NewGuid().ToString("N"));
    }

    public string ServerId => GetMeta("server_id")!;

    public bool IsInitialized => GetMeta("auth_hash") is not null;

    // ---------------------------------------------------------------- set-up and joining

    /// <summary>The one-time code needed to set the service up (made on first start).</summary>
    public string? GetOrCreateSetupCode()
    {
        lock (_lock)
        {
            if (IsInitialized)
                return null;
            string? code = GetMeta("setup_code");
            if (code is null)
            {
                code = SyncCrypto.NewSetupCode();
                SetMeta("setup_code", code);
            }
            return code;
        }
    }

    /// <summary>Creates the sync space. Returns null if the setup code is wrong or it is already set up.</summary>
    public (DeviceRecord Device, string Token)? Initialize(SetupRequest req)
    {
        lock (_lock)
        {
            string? code = GetMeta("setup_code");
            if (IsInitialized || code is null || !TextEquals(code, req.SetupCode.Trim().ToUpperInvariant()))
                return null;
            using var tx = _conn.BeginTransaction();
            SetMeta("kdf_salt", req.KdfSalt);
            SetMeta("kdf_iterations", req.KdfIterations.ToString());
            SetMeta("auth_hash", req.AuthHash);
            SetMeta("wrapped_key", req.WrappedSyncKey);
            Exec("DELETE FROM meta WHERE key = 'setup_code'");
            var result = AddDeviceLocked(req.DeviceName);
            tx.Commit();
            return result;
        }
    }

    public JoinParams? GetJoinParams()
    {
        lock (_lock)
        {
            if (!IsInitialized)
                return null;
            return new JoinParams(GetMeta("kdf_salt")!, int.Parse(GetMeta("kdf_iterations")!));
        }
    }

    public string WrappedSyncKey => GetMeta("wrapped_key") ?? "";

    /// <summary>True if the PC proved it knows the sync passphrase.</summary>
    public bool VerifyAuthSecret(string authSecretBase64)
    {
        string? stored = GetMeta("auth_hash");
        if (stored is null)
            return false;
        byte[] secret;
        try
        {
            secret = Convert.FromBase64String(authSecretBase64);
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(secret), Convert.FromBase64String(stored));
    }

    // ---------------------------------------------------------------- devices

    public (DeviceRecord Device, string Token) AddDevice(string name)
    {
        lock (_lock)
            return AddDeviceLocked(name);
    }

    private (DeviceRecord, string) AddDeviceLocked(string name)
    {
        name = CleanName(name);
        string id = Guid.NewGuid().ToString("N")[..12];
        string token = Base64Url(RandomNumberGenerator.GetBytes(32));
        Run("INSERT INTO devices (id, name, token_hash, created) VALUES ($id, $n, $h, $c)",
            ("$id", id), ("$n", name), ("$h", SHA256.HashData(Encoding.UTF8.GetBytes(token))), ("$c", Now()));
        return (new DeviceRecord(id, name), token);
    }

    /// <summary>Finds the PC a bearer token belongs to (null if unknown or removed).</summary>
    public DeviceRecord? Authenticate(string token)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, last_seen FROM devices WHERE token_hash = $h AND revoked = 0";
            cmd.Parameters.AddWithValue("$h", SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                return null;
            var device = new DeviceRecord(r.GetString(0), r.GetString(1));
            long lastSeen = r.IsDBNull(2) ? 0 : r.GetInt64(2);
            r.Close();
            if (Now() - lastSeen > 60_000)
                Run("UPDATE devices SET last_seen = $t WHERE id = $id", ("$t", Now()), ("$id", device.Id));
            return device;
        }
    }

    public List<DeviceInfo> ListDevices(string? currentDeviceId = null)
    {
        lock (_lock)
        {
            var list = new List<DeviceInfo>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, created, last_seen FROM devices WHERE revoked = 0 ORDER BY created";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new DeviceInfo(r.GetString(0), r.GetString(1), FromDb(r.GetInt64(2)),
                    r.IsDBNull(3) ? null : FromDb(r.GetInt64(3)), r.GetString(0) == currentDeviceId));
            return list;
        }
    }

    public bool RevokeDevice(string id)
    {
        lock (_lock)
            return Run("UPDATE devices SET revoked = 1 WHERE id = $id AND revoked = 0", ("$id", id)) > 0;
    }

    // ---------------------------------------------------------------- notes

    public ChangesResponse GetChanges(long since, int limit = 500)
    {
        lock (_lock)
        {
            var notes = new List<RemoteNote>();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT n.id, n.revision, n.data, n.deleted, n.updated, n.device_id, COALESCE(d.name, '')
                    FROM notes n LEFT JOIN devices d ON d.id = n.device_id
                    WHERE n.revision > $since ORDER BY n.revision LIMIT $limit
                    """;
                cmd.Parameters.AddWithValue("$since", since);
                cmd.Parameters.AddWithValue("$limit", limit + 1);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    notes.Add(ReadNote(r));
            }
            bool more = notes.Count > limit;
            if (more)
                notes.RemoveAt(notes.Count - 1);
            return new ChangesResponse(Sequence, notes, more);
        }
    }

    private long Sequence => long.TryParse(GetMeta("seq"), out long s) ? s : 0;

    private static RemoteNote ReadNote(SqliteDataReader r) =>
        new(Guid.Parse(r.GetString(0)), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt32(3) == 1,
            FromDb(r.GetInt64(4)), r.GetString(5), r.GetString(6));

    private RemoteNote? GetNoteLocked(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT n.id, n.revision, n.data, n.deleted, n.updated, n.device_id, COALESCE(d.name, '')
            FROM notes n LEFT JOIN devices d ON d.id = n.device_id WHERE n.id = $id
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadNote(r) : null;
    }

    /// <summary>
    /// Stores a new version of a note if <paramref name="baseRevision"/> is the current one
    /// (or the note is new / was deleted at that revision). Otherwise returns the current copy.
    /// </summary>
    public WriteResult Put(Guid id, long baseRevision, string? data, DeviceRecord device, int revisionsToKeep)
    {
        lock (_lock)
        {
            RemoteNote? current = GetNoteLocked(id);
            if (current is not null && current.Revision != baseRevision)
                return new WriteResult(null, current);
            if (data is null && (current is null || current.Deleted))
                return new WriteResult(null, null, NotFound: true);

            using var tx = _conn.BeginTransaction();
            long rev = Sequence + 1;
            SetMeta("seq", rev.ToString());
            long now = Now();
            Run("""
                INSERT INTO notes (id, revision, data, deleted, updated, device_id) VALUES ($id, $rev, $data, $del, $now, $dev)
                ON CONFLICT(id) DO UPDATE SET revision = $rev, data = $data, deleted = $del, updated = $now, device_id = $dev
                """,
                ("$id", id.ToString()), ("$rev", rev), ("$data", (object?)data ?? DBNull.Value),
                ("$del", data is null ? 1 : 0), ("$now", now), ("$dev", device.Id));
            Run("INSERT INTO revisions (note_id, revision, data, deleted, created, device_id) VALUES ($id, $rev, $data, $del, $now, $dev)",
                ("$id", id.ToString()), ("$rev", rev), ("$data", (object?)data ?? DBNull.Value),
                ("$del", data is null ? 1 : 0), ("$now", now), ("$dev", device.Id));
            if (revisionsToKeep > 0)
                Run("""
                    DELETE FROM revisions WHERE note_id = $id AND revision NOT IN
                        (SELECT revision FROM revisions WHERE note_id = $id ORDER BY revision DESC LIMIT $keep)
                    """, ("$id", id.ToString()), ("$keep", revisionsToKeep));
            tx.Commit();
            return new WriteResult(rev, null);
        }
    }

    public List<RevisionInfo> GetRevisions(Guid id)
    {
        lock (_lock)
        {
            var list = new List<RevisionInfo>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT r.revision, r.created, r.deleted, COALESCE(d.name, '')
                FROM revisions r LEFT JOIN devices d ON d.id = r.device_id
                WHERE r.note_id = $id ORDER BY r.revision DESC
                """;
            cmd.Parameters.AddWithValue("$id", id.ToString());
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new RevisionInfo(r.GetInt64(0), FromDb(r.GetInt64(1)), r.GetInt32(2) == 1, r.GetString(3)));
            return list;
        }
    }

    public RemoteNote? GetRevision(Guid id, long revision)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT r.note_id, r.revision, r.data, r.deleted, r.created, r.device_id, COALESCE(d.name, '')
                FROM revisions r LEFT JOIN devices d ON d.id = r.device_id
                WHERE r.note_id = $id AND r.revision = $rev
                """;
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.Parameters.AddWithValue("$rev", revision);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadNote(r) : null;
        }
    }

    /// <summary>Forgets notes deleted more than <paramref name="days"/> ago (and their old versions).</summary>
    public int PurgeDeleted(int days)
    {
        if (days <= 0)
            return 0;
        lock (_lock)
        {
            long cutoff = Now() - days * 86_400_000L;
            using var tx = _conn.BeginTransaction();
            Run("DELETE FROM revisions WHERE note_id IN (SELECT id FROM notes WHERE deleted = 1 AND updated < $c)", ("$c", cutoff));
            int n = Run("DELETE FROM notes WHERE deleted = 1 AND updated < $c", ("$c", cutoff));
            tx.Commit();
            return n;
        }
    }

    public (int Notes, int Devices) Counts()
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT (SELECT COUNT(*) FROM notes WHERE deleted = 0), (SELECT COUNT(*) FROM devices WHERE revoked = 0)";
            using var r = cmd.ExecuteReader();
            r.Read();
            return (r.GetInt32(0), r.GetInt32(1));
        }
    }

    public void Dispose() => _conn.Dispose();

    // ---------------------------------------------------------------- helpers

    private static string CleanName(string name)
    {
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
            name = "PC";
        return name.Length > 64 ? name[..64] : name;
    }

    private static bool TextEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static DateTime FromDb(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    private string? GetMeta(string key)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    private void SetMeta(string key, string value) =>
        Run("INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
            ("$k", key), ("$v", value));

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private int Run(string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteNonQuery();
    }
}
