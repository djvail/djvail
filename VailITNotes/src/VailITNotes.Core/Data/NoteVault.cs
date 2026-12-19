using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using VailITNotes.Core.Security;

namespace VailITNotes.Core.Data;

/// <summary>
/// The encrypted note store: one SQLite file holding all notes and their history.
///
/// Titles and bodies are encrypted with the vault's data key; only ids, timestamps and lengths
/// are stored in the clear (so notes can be listed and sorted by date without decrypting).
/// Every method that reads or writes note text needs the vault to be unlocked.
/// The class is not thread-safe: use it from one thread at a time.
/// </summary>
public sealed partial class NoteVault : IDisposable
{
    public const int FormatVersion = 3;

    private readonly SqliteConnection _conn;
    private VaultKey? _key;

    public string FilePath { get; }

    public NoteVault(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        _conn = new SqliteConnection(csb.ToString());
        _conn.Open();
        Execute("PRAGMA secure_delete = ON;");
        Execute("PRAGMA foreign_keys = ON;");
        CreateSchema();
    }

    public bool IsInitialized => GetMeta("wrapped_key") is not null;

    public bool IsUnlocked => _key is { IsDisposed: false };

    private VaultKey Key => IsUnlocked ? _key! : throw new InvalidOperationException("The vault is locked.");

    // ---------------------------------------------------------------- password and locking

    /// <summary>Creates the data key for a new vault and protects it with the password.</summary>
    public void Initialize(string password)
    {
        if (IsInitialized)
            throw new InvalidOperationException("The vault already has a password.");
        ValidatePassword(password);

        var key = new VaultKey(VaultCrypto.RandomBytes(VaultCrypto.KeySize));
        using (var tx = _conn.BeginTransaction())
        {
            StoreWrappedKey(key, password, tx);
            SetMeta("format_version", BitConverter.GetBytes(FormatVersion), tx);
            SetMeta("created_utc", BitConverter.GetBytes(DateTime.UtcNow.Ticks), tx);
            tx.Commit();
        }
        _key?.Dispose();
        _key = key;
    }

    /// <summary>Returns false if the password is wrong.</summary>
    public bool TryUnlock(string password)
    {
        VaultKey? key = TryUnwrap(password);
        if (key is null)
            return false;
        _key?.Dispose();
        _key = key;
        return true;
    }

    /// <summary>Wipes the data key from memory. Note text cannot be read until unlocked again.</summary>
    public void Lock()
    {
        _key?.Dispose();
        _key = null;
    }

    /// <summary>Returns false if the current password is wrong.</summary>
    public bool ChangePassword(string currentPassword, string newPassword)
    {
        ValidatePassword(newPassword);
        using VaultKey? key = TryUnwrap(currentPassword);
        if (key is null)
            return false;
        using var tx = _conn.BeginTransaction();
        StoreWrappedKey(key, newPassword, tx);
        tx.Commit();
        return true;
    }

    public static void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("The password cannot be empty.", nameof(password));
    }

    private void StoreWrappedKey(VaultKey key, string password, SqliteTransaction tx)
    {
        byte[] salt = VaultCrypto.RandomBytes(VaultCrypto.SaltSize);
        int iterations = VaultCrypto.DefaultIterations;
        byte[] kek = VaultCrypto.DeriveKey(password, salt, iterations);
        try
        {
            SetMeta("kdf", "PBKDF2-HMAC-SHA256"u8.ToArray(), tx);
            SetMeta("kdf_salt", salt, tx);
            SetMeta("kdf_iterations", BitConverter.GetBytes(iterations), tx);
            SetMeta("wrapped_key", key.WrapWith(kek), tx);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private VaultKey? TryUnwrap(string password)
    {
        byte[]? wrapped = GetMeta("wrapped_key");
        byte[]? salt = GetMeta("kdf_salt");
        byte[]? iter = GetMeta("kdf_iterations");
        if (wrapped is null || salt is null || iter is null)
            throw new InvalidOperationException("The vault has not been set up with a password.");

        byte[] kek = VaultCrypto.DeriveKey(password, salt, BitConverter.ToInt32(iter));
        try
        {
            return new VaultKey(VaultCrypto.Open(kek, wrapped, NoteVaultContexts.DataKey));
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    // ---------------------------------------------------------------- notes

    /// <param name="synced">Keep the note in step with the sync service (otherwise it stays on this PC only).</param>
    /// <param name="title">Empty for a note named by its first line.</param>
    public Note CreateNote(string title, string body, bool synced = false, NoteProps? props = null)
    {
        props ??= NoteProps.Empty;
        var id = Guid.NewGuid();
        DateTime now = DateTime.UtcNow;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO notes (id, title, body, created, modified, length, sync_mode, sync_dirty, props) VALUES ($id, $t, $b, $c, $m, $len, $sync, $sync, $p)";
        cmd.Parameters.AddWithValue("$p", EncryptProps(id, props));
        cmd.Parameters.AddWithValue("$sync", synced ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", Key.EncryptString(title, Ctx(id, "title")));
        cmd.Parameters.AddWithValue("$b", Key.EncryptString(body, Ctx(id, "body")));
        cmd.Parameters.AddWithValue("$c", ToDb(now));
        cmd.Parameters.AddWithValue("$m", ToDb(now));
        cmd.Parameters.AddWithValue("$len", body.Length);
        cmd.ExecuteNonQuery();
        return new Note(id, title, body, now, now) { Props = props };
    }

    public IReadOnlyList<NoteInfo> ListNotes()
    {
        var list = new List<NoteInfo>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, title, created, modified, length, props FROM notes ORDER BY modified DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadInfo(r));
        return list;
    }

    /// <summary>Reads id, title, created, modified, length, props (in that order). Untitled notes get their first line as the name.</summary>
    private NoteInfo ReadInfo(SqliteDataReader r)
    {
        var id = Guid.Parse(r.GetString(0));
        string title = Key.DecryptString((byte[])r[1], Ctx(id, "title"));
        string display = string.IsNullOrWhiteSpace(title) ? NoteTitles.FromBody(GetBody(id) ?? "") : title;
        return new NoteInfo(id, title, FromDb(r.GetInt64(2)), FromDb(r.GetInt64(3)), r.GetInt32(4))
        {
            DisplayTitle = display,
            Props = DecryptProps(id, r.IsDBNull(5) ? null : (byte[])r[5]),
        };
    }

    private string? GetBody(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT body FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return cmd.ExecuteScalar() is byte[] blob ? Key.DecryptString(blob, Ctx(id, "body")) : null;
    }

    public Note? GetNote(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT title, body, created, modified, props FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            return null;
        return new Note(id,
            Key.DecryptString((byte[])r[0], Ctx(id, "title")),
            Key.DecryptString((byte[])r[1], Ctx(id, "body")),
            FromDb(r.GetInt64(2)), FromDb(r.GetInt64(3)))
        {
            Props = DecryptProps(id, r.IsDBNull(4) ? null : (byte[])r[4]),
        };
    }

    /// <summary>Saves new text for a note and returns the new modified time (UTC).</summary>
    public DateTime UpdateNote(Guid id, string title, string body)
    {
        DateTime now = DateTime.UtcNow;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE notes SET title = $t, body = $b, modified = $m, length = $len, local_seq = local_seq + 1, sync_dirty = 1 WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", Key.EncryptString(title, Ctx(id, "title")));
        cmd.Parameters.AddWithValue("$b", Key.EncryptString(body, Ctx(id, "body")));
        cmd.Parameters.AddWithValue("$m", ToDb(now));
        cmd.Parameters.AddWithValue("$len", body.Length);
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException("The note no longer exists.");
        return now;
    }

    public DateTime RenameNote(Guid id, string title)
    {
        DateTime now = DateTime.UtcNow;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE notes SET title = $t, modified = $m, local_seq = local_seq + 1, sync_dirty = 1 WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", Key.EncryptString(title, Ctx(id, "title")));
        cmd.Parameters.AddWithValue("$m", ToDb(now));
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException("The note no longer exists.");
        return now;
    }

    /// <summary>
    /// Deletes a note and all of its history. A synced note is also queued for deletion on the
    /// sync service (and so on your other PCs), unless <paramref name="thisPcOnly"/> is true.
    /// </summary>
    public void DeleteNote(Guid id, bool thisPcOnly = false)
    {
        using var tx = _conn.BeginTransaction();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            string outbox = "INSERT OR REPLACE INTO sync_outbox (note_id, base_rev) "
                + "SELECT id, sync_rev FROM notes WHERE id = $id AND sync_mode = 1 AND sync_rev > 0; ";
            cmd.CommandText = (thisPcOnly ? "" : outbox)
                + "DELETE FROM versions WHERE note_id = $id; DELETE FROM notes WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>
    /// Finds notes whose title (and optionally body) contains <paramref name="text"/>.
    /// Bodies are decrypted one at a time and not kept.
    /// </summary>
    public IReadOnlyList<NoteInfo> Search(string text, bool searchBodies, bool matchCase = false)
    {
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        var list = new List<NoteInfo>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, title, created, modified, length, props, body FROM notes ORDER BY modified DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = Guid.Parse(r.GetString(0));
            string title = Key.DecryptString((byte[])r[1], Ctx(id, "title"));
            string? body = searchBodies || string.IsNullOrWhiteSpace(title) ? Key.DecryptString((byte[])r[6], Ctx(id, "body")) : null;
            string display = string.IsNullOrWhiteSpace(title) ? NoteTitles.FromBody(body!) : title;
            NoteProps props = DecryptProps(id, r.IsDBNull(5) ? null : (byte[])r[5]);
            bool hit = display.Contains(text, cmp)
                || props.Tags.Any(t => t.Contains(text, cmp))
                || (searchBodies && body!.Contains(text, cmp));
            if (hit)
                list.Add(new NoteInfo(id, title, FromDb(r.GetInt64(2)), FromDb(r.GetInt64(3)), r.GetInt32(4))
                {
                    DisplayTitle = display,
                    Props = props,
                });
        }
        return list;
    }

    // ---------------------------------------------------------------- history

    /// <summary>
    /// Saves a history version of a note, then deletes the oldest versions beyond
    /// <paramref name="maxVersions"/> (0 = keep all).
    /// </summary>
    public NoteVersionInfo AddVersion(Guid noteId, string title, string body, int maxVersions)
    {
        var id = Guid.NewGuid();
        DateTime now = DateTime.UtcNow;
        using var tx = _conn.BeginTransaction();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO versions (id, note_id, created, title, body, length) VALUES ($id, $n, $c, $t, $b, $len)";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.Parameters.AddWithValue("$n", noteId.ToString());
            cmd.Parameters.AddWithValue("$c", ToDb(now));
            cmd.Parameters.AddWithValue("$t", Key.EncryptString(title, VCtx(id, noteId, "title")));
            cmd.Parameters.AddWithValue("$b", Key.EncryptString(body, VCtx(id, noteId, "body")));
            cmd.Parameters.AddWithValue("$len", body.Length);
            cmd.ExecuteNonQuery();
        }
        if (maxVersions > 0)
            PruneVersions(noteId, maxVersions, tx);
        tx.Commit();
        return new NoteVersionInfo(id, noteId, title, now, body.Length);
    }

    /// <summary>Lists a note's versions, newest first.</summary>
    public IReadOnlyList<NoteVersionInfo> ListVersions(Guid noteId)
    {
        var list = new List<NoteVersionInfo>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, title, created, length FROM versions WHERE note_id = $n ORDER BY created DESC, rowid DESC";
        cmd.Parameters.AddWithValue("$n", noteId.ToString());
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = Guid.Parse(r.GetString(0));
            list.Add(new NoteVersionInfo(id, noteId, Key.DecryptString((byte[])r[1], VCtx(id, noteId, "title")),
                FromDb(r.GetInt64(2)), r.GetInt32(3)));
        }
        return list;
    }

    public string? GetVersionBody(NoteVersionInfo version)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT body FROM versions WHERE id = $id AND note_id = $n";
        cmd.Parameters.AddWithValue("$id", version.Id.ToString());
        cmd.Parameters.AddWithValue("$n", version.NoteId.ToString());
        return cmd.ExecuteScalar() is byte[] blob
            ? Key.DecryptString(blob, VCtx(version.Id, version.NoteId, "body"))
            : null;
    }

    /// <summary>Returns the body of the newest version, or null if the note has none.</summary>
    public string? GetLatestVersionBody(Guid noteId)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, body FROM versions WHERE note_id = $n ORDER BY created DESC, rowid DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$n", noteId.ToString());
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            return null;
        var id = Guid.Parse(r.GetString(0));
        return Key.DecryptString((byte[])r[1], VCtx(id, noteId, "body"));
    }

    public void DeleteVersion(NoteVersionInfo version)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM versions WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", version.Id.ToString());
        cmd.ExecuteNonQuery();
    }

    /// <summary>Applies a new "versions to keep" limit to every note.</summary>
    public void PruneAllVersions(int maxVersions)
    {
        if (maxVersions <= 0)
            return;
        using var tx = _conn.BeginTransaction();
        var ids = new List<string>();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT note_id FROM versions GROUP BY note_id HAVING COUNT(*) > $max";
            cmd.Parameters.AddWithValue("$max", maxVersions);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                ids.Add(r.GetString(0));
        }
        foreach (string id in ids)
            PruneVersions(Guid.Parse(id), maxVersions, tx);
        tx.Commit();
    }

    private void PruneVersions(Guid noteId, int maxVersions, SqliteTransaction tx)
    {
        using var cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM versions WHERE note_id = $n AND id NOT IN (
                SELECT id FROM versions WHERE note_id = $n ORDER BY created DESC, rowid DESC LIMIT $max)
            """;
        cmd.Parameters.AddWithValue("$n", noteId.ToString());
        cmd.Parameters.AddWithValue("$max", maxVersions);
        cmd.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------- maintenance

    /// <summary>Copies the (still encrypted) vault to another file, safely, while it is open.</summary>
    public void BackupTo(string destinationPath)
    {
        if (File.Exists(destinationPath))
            File.Delete(destinationPath);
        using var dest = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        dest.Open();
        _conn.BackupDatabase(dest);
    }

    public void Dispose()
    {
        Lock();
        _conn.Dispose();
    }

    // ---------------------------------------------------------------- helpers

    private static string Ctx(Guid noteId, string field) => $"note:{noteId:N}:{field}";
    private static string VCtx(Guid versionId, Guid noteId, string field) => $"version:{versionId:N}:{noteId:N}:{field}";

    private static long ToDb(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static DateTime FromDb(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    private void CreateSchema()
    {
        Execute("""
            CREATE TABLE IF NOT EXISTS meta (
                key   TEXT PRIMARY KEY,
                value BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS notes (
                id       TEXT PRIMARY KEY,
                title    BLOB NOT NULL,
                body     BLOB NOT NULL,
                created  INTEGER NOT NULL,
                modified INTEGER NOT NULL,
                length   INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS versions (
                id      TEXT PRIMARY KEY,
                note_id TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
                created INTEGER NOT NULL,
                title   BLOB NOT NULL,
                body    BLOB NOT NULL,
                length  INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS ix_versions_note ON versions(note_id, created);
            """);
        MigrateForSync();
        MigrateForTags();
    }

    private void Execute(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private byte[]? GetMeta(string key)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as byte[];
    }

    private void SetMeta(string key, byte[] value, SqliteTransaction tx)
    {
        using var cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }
}
