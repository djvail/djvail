using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using VailITNotes.Core.Sync;

namespace VailITNotes.Core.Data;

/// <summary>A note's sync details on this PC.</summary>
/// <param name="Synced">True when the note is kept in sync; false when it is local only.</param>
/// <param name="Revision">The service revision this PC last had (0 = never uploaded).</param>
/// <param name="Dirty">Changed here since the last upload.</param>
/// <param name="LocalSeq">Increases with every local save (detects edits made during an upload).</param>
/// <param name="HasConflict">Changed on another PC as well, waiting for the user to decide.</param>
public sealed record NoteSyncState(bool Synced, long Revision, bool Dirty, long LocalSeq, bool HasConflict);

/// <summary>The other PC's version of a note in conflict, as received from the service.</summary>
public sealed record PendingRemote(string Title, string Body, long Revision, string DeviceName, DateTime UpdatedUtc);

/// <summary>Everything needed to show a sync conflict side by side.</summary>
public sealed record SyncConflict(Guid NoteId, string BaseTitle, string BaseBody, string LocalTitle, string LocalBody, PendingRemote Remote);

public sealed partial class NoteVault
{
    // ---------------------------------------------------------------- schema

    /// <summary>Adds the sync columns to vaults created before sync existed (format 1 → 2).</summary>
    private void MigrateForSync()
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(notes)";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                columns.Add(r.GetString(1));
        }

        (string Name, string Sql)[] added =
        [
            ("sync_mode", "INTEGER NOT NULL DEFAULT 0"),   // 1 = synced, 0 = this PC only
            ("sync_rev", "INTEGER NOT NULL DEFAULT 0"),    // last service revision seen
            ("sync_dirty", "INTEGER NOT NULL DEFAULT 0"),  // changed here since last upload
            ("local_seq", "INTEGER NOT NULL DEFAULT 0"),   // bumped by every local save
            ("sync_base", "BLOB"),                         // encrypted text as last synced (the merge base)
            ("sync_conflict", "BLOB"),                     // encrypted other-PC version awaiting a decision
        ];
        foreach ((string name, string sql) in added)
            if (!columns.Contains(name))
                Execute($"ALTER TABLE notes ADD COLUMN {name} {sql}");

        Execute("""
            CREATE TABLE IF NOT EXISTS sync_outbox (
                note_id  TEXT PRIMARY KEY,
                base_rev INTEGER NOT NULL);
            """);
    }

    // ---------------------------------------------------------------- per-note state

    public NoteSyncState? GetSyncState(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT sync_mode, sync_rev, sync_dirty, local_seq, sync_conflict IS NOT NULL FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadState(r) : null;
    }

    public IReadOnlyDictionary<Guid, NoteSyncState> GetSyncStates()
    {
        var map = new Dictionary<Guid, NoteSyncState>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT sync_mode, sync_rev, sync_dirty, local_seq, sync_conflict IS NOT NULL, id FROM notes";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            map[Guid.Parse(r.GetString(5))] = ReadState(r);
        return map;
    }

    private static NoteSyncState ReadState(SqliteDataReader r) =>
        new(r.GetInt32(0) == 1, r.GetInt64(1), r.GetInt32(2) == 1, r.GetInt64(3), r.GetInt32(4) == 1);

    /// <summary>Synced notes changed here that are ready to upload (conflicts wait for the user).</summary>
    public IReadOnlyList<Guid> GetPendingUploads()
    {
        var ids = new List<Guid>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id FROM notes WHERE sync_mode = 1 AND sync_dirty = 1 AND sync_conflict IS NULL";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            ids.Add(Guid.Parse(r.GetString(0)));
        return ids;
    }

    public IReadOnlyList<Guid> GetConflictedNotes()
    {
        var ids = new List<Guid>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id FROM notes WHERE sync_mode = 1 AND sync_conflict IS NOT NULL ORDER BY modified DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            ids.Add(Guid.Parse(r.GetString(0)));
        return ids;
    }

    /// <summary>
    /// Turns sync on or off for a note. Turning it off keeps the note here and leaves the copy on
    /// the service (and other PCs) alone. Turning it back on uploads this PC's version.
    /// </summary>
    public void SetSyncMode(Guid id, bool synced)
    {
        Run(synced
                ? "UPDATE notes SET sync_mode = 1, sync_dirty = 1 WHERE id = $id"
                : "UPDATE notes SET sync_mode = 0, sync_conflict = NULL WHERE id = $id",
            ("$id", id.ToString()));
    }

    /// <summary>Turns sync on or off for every note.</summary>
    public void SetSyncModeForAll(bool synced) =>
        Execute(synced
            ? "UPDATE notes SET sync_mode = 1, sync_dirty = 1"
            : "UPDATE notes SET sync_mode = 0, sync_conflict = NULL");

    /// <summary>Records a successful upload. The note stays "dirty" if it was edited during the upload.</summary>
    public void MarkUploaded(Guid id, long revision, string title, string body, long uploadedLocalSeq)
    {
        Run("""
            UPDATE notes SET sync_rev = $rev, sync_base = $base,
                sync_dirty = CASE WHEN local_seq = $seq THEN 0 ELSE 1 END
            WHERE id = $id
            """,
            ("$id", id.ToString()), ("$rev", revision), ("$seq", uploadedLocalSeq),
            ("$base", EncryptBase(id, title, body)));
    }

    /// <summary>
    /// Replaces the note's text with a version from the service (or a merge of both).
    /// <paramref name="needsUpload"/> is true when the text is a merge the service has not seen yet.
    /// </summary>
    public DateTime ApplyRemote(Guid id, string title, string body, string remoteTitle, string remoteBody, long revision, bool needsUpload)
    {
        DateTime now = DateTime.UtcNow;
        Run("""
            UPDATE notes SET title = $t, body = $b, modified = $m, length = $len,
                local_seq = local_seq + 1, sync_rev = $rev, sync_base = $base,
                sync_dirty = $dirty, sync_conflict = NULL
            WHERE id = $id
            """,
            ("$id", id.ToString()),
            ("$t", Key.EncryptString(title, Ctx(id, "title"))),
            ("$b", Key.EncryptString(body, Ctx(id, "body"))),
            ("$m", ToDb(now)), ("$len", body.Length), ("$rev", revision),
            ("$base", EncryptBase(id, remoteTitle, remoteBody)),
            ("$dirty", needsUpload ? 1 : 0));
        return now;
    }

    /// <summary>Adds a note that was created on another PC (same id everywhere).</summary>
    public void CreateFromRemote(Guid id, SyncNotePayload note, long revision)
    {
        DateTime now = DateTime.UtcNow;
        NoteProps props = note.Props ?? NoteProps.Empty;
        Run("""
            INSERT INTO notes (id, title, body, created, modified, length, sync_mode, sync_rev, sync_dirty, sync_base, props, sync_base_props)
            VALUES ($id, $t, $b, $c, $m, $len, 1, $rev, 0, $base, $p, $bp)
            """,
            ("$p", EncryptProps(id, props)), ("$bp", EncryptBaseProps(id, props)),
            ("$id", id.ToString()),
            ("$t", Key.EncryptString(note.Title, Ctx(id, "title"))),
            ("$b", Key.EncryptString(note.Body, Ctx(id, "body"))),
            ("$c", ToDb(note.CreatedUtc == default ? now : note.CreatedUtc)), ("$m", ToDb(now)),
            ("$len", note.Body.Length), ("$rev", revision),
            ("$base", EncryptBase(id, note.Title, note.Body)));
    }

    /// <summary>The note's title and text as they were when last in step with the service.</summary>
    public (string Title, string Body)? GetSyncBase(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT sync_base FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        if (cmd.ExecuteScalar() is not byte[] blob)
            return null;
        var b = JsonSerializer.Deserialize<string[]>(Key.DecryptString(blob, Ctx(id, "sync_base")))!;
        return (b[0], b[1]);
    }

    private byte[] EncryptBase(Guid id, string title, string body) =>
        Key.EncryptString(JsonSerializer.Serialize(new[] { title, body }), Ctx(id, "sync_base"));

    // ---------------------------------------------------------------- conflicts

    /// <summary>Stores the other PC's version until the user decides how to combine them.</summary>
    public void SetConflict(Guid id, PendingRemote remote) =>
        Run("UPDATE notes SET sync_conflict = $c WHERE id = $id",
            ("$id", id.ToString()),
            ("$c", Key.EncryptString(JsonSerializer.Serialize(remote), Ctx(id, "sync_conflict"))));

    public SyncConflict? GetConflict(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT sync_conflict FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        if (cmd.ExecuteScalar() is not byte[] blob)
            return null;
        var remote = JsonSerializer.Deserialize<PendingRemote>(Key.DecryptString(blob, Ctx(id, "sync_conflict")))!;
        Note? local = GetNote(id);
        if (local is null)
            return null;
        (string Title, string Body) b = GetSyncBase(id) ?? ("", "");
        return new SyncConflict(id, b.Title, b.Body, local.Title, local.Body, remote);
    }

    /// <summary>Saves the user's combined text; it is uploaded on the next sync.</summary>
    public DateTime ResolveConflict(Guid id, string title, string body)
    {
        SyncConflict c = GetConflict(id) ?? throw new InvalidOperationException("The note has no sync conflict.");
        return ApplyRemote(id, title, body, c.Remote.Title, c.Remote.Body, c.Remote.Revision, needsUpload: true);
    }

    // ---------------------------------------------------------------- deletions waiting to upload

    public IReadOnlyList<(Guid NoteId, long BaseRevision)> GetPendingDeletes()
    {
        var list = new List<(Guid, long)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT note_id, base_rev FROM sync_outbox";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add((Guid.Parse(r.GetString(0)), r.GetInt64(1)));
        return list;
    }

    public void RemovePendingDelete(Guid id) =>
        Run("DELETE FROM sync_outbox WHERE note_id = $id", ("$id", id.ToString()));

    /// <summary>
    /// Forgets everything about the sync service (when disconnecting). Notes stay on this PC and keep
    /// their synced / local-only choice; synced notes upload again if this PC connects later.
    /// </summary>
    public void ResetSyncState()
    {
        Execute("""
            UPDATE notes SET sync_rev = 0, sync_base = NULL, sync_base_props = NULL, sync_conflict = NULL,
                sync_dirty = CASE WHEN sync_mode = 1 THEN 1 ELSE 0 END;
            DELETE FROM sync_outbox;
            DELETE FROM meta WHERE key LIKE 'sync.%';
            """);
    }

    // ---------------------------------------------------------------- sync settings stored in the vault

    /// <summary>A non-secret value (server address, last change number, ...).</summary>
    public string? GetSyncValue(string name) =>
        GetMeta("sync." + name) is { } v ? Encoding.UTF8.GetString(v) : null;

    public void SetSyncValue(string name, string? value)
    {
        if (value is null)
            Run("DELETE FROM meta WHERE key = $k", ("$k", "sync." + name));
        else
            Run("INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                ("$k", "sync." + name), ("$v", Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>A secret (device token, sync key), encrypted with this vault's key.</summary>
    public byte[]? GetSyncSecret(string name)
    {
        byte[]? blob = GetMeta("sync.secret." + name);
        return blob is null ? null : Convert.FromBase64String(Key.DecryptString(blob, "meta:sync.secret." + name));
    }

    public void SetSyncSecret(string name, byte[] value) =>
        Run("INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
            ("$k", "sync.secret." + name),
            ("$v", Key.EncryptString(Convert.ToBase64String(value), "meta:sync.secret." + name)));

    private void Run(string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }
}
