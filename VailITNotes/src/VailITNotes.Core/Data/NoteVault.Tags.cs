using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace VailITNotes.Core.Data;

/// <summary>A tag in use, with how many notes have it (archived notes included).</summary>
public sealed record TagCount(string Tag, int Count);

/// <summary>A search the user saved under a name.</summary>
public sealed record SavedSearch(string Name, string Query);

/// <summary>One note, or one history version of a note, decrypted for searching.</summary>
public sealed record SearchDocument(
    Guid NoteId,
    Guid? VersionId,
    string Title,
    string Body,
    NoteProps Props,
    DateTime CreatedUtc,
    DateTime ModifiedUtc,
    bool Synced,
    bool Conflict)
{
    public string DisplayTitle => NoteTitles.Display(Title, Body);
}

/// <summary>Tags, pinned and archived flags, tag colours and saved searches.</summary>
public sealed partial class NoteVault
{
    private static readonly JsonSerializerOptions PropsJson = new(JsonSerializerDefaults.Web);

    // ---------------------------------------------------------------- schema

    /// <summary>Adds the tag columns to older vaults (format 2 → 3).</summary>
    private void MigrateForTags()
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(notes)";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                columns.Add(r.GetString(1));
        }
        if (!columns.Contains("props"))
            Execute("ALTER TABLE notes ADD COLUMN props BLOB");            // encrypted tags + flags
        if (!columns.Contains("sync_base_props"))
            Execute("ALTER TABLE notes ADD COLUMN sync_base_props BLOB");  // encrypted tags + flags as last synced
    }

    // ---------------------------------------------------------------- per note

    private byte[] EncryptProps(Guid id, NoteProps props) =>
        Key.EncryptString(JsonSerializer.Serialize(props, PropsJson), Ctx(id, "props"));

    private NoteProps DecryptProps(Guid id, byte[]? blob) =>
        blob is null ? NoteProps.Empty
            : JsonSerializer.Deserialize<NoteProps>(Key.DecryptString(blob, Ctx(id, "props")), PropsJson) ?? NoteProps.Empty;

    public NoteProps GetProps(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT props FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return DecryptProps(id, cmd.ExecuteScalar() as byte[]);
    }

    /// <summary>Changes a note's tags or flags. Does not change its modified time; it is synced like an edit.</summary>
    public void SetProps(Guid id, NoteProps props)
    {
        if (GetProps(id).Equals(props))
            return;
        Run("UPDATE notes SET props = $p, local_seq = local_seq + 1, sync_dirty = 1 WHERE id = $id",
            ("$id", id.ToString()), ("$p", EncryptProps(id, props)));
    }

    /// <summary>Sets tags and flags that came from sync (with the version they were merged from).</summary>
    internal void SetPropsFromSync(Guid id, NoteProps props, NoteProps baseProps) =>
        Run("UPDATE notes SET props = $p, sync_base_props = $bp WHERE id = $id",
            ("$id", id.ToString()), ("$p", EncryptProps(id, props)), ("$bp", EncryptBaseProps(id, baseProps)));

    internal NoteProps? GetSyncBaseProps(Guid id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT sync_base_props FROM notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return cmd.ExecuteScalar() is byte[] blob
            ? JsonSerializer.Deserialize<NoteProps>(Key.DecryptString(blob, Ctx(id, "sync_base_props")), PropsJson)
            : null;
    }

    internal void SetSyncBaseProps(Guid id, NoteProps props) =>
        Run("UPDATE notes SET sync_base_props = $bp WHERE id = $id",
            ("$id", id.ToString()), ("$bp", EncryptBaseProps(id, props)));

    private byte[] EncryptBaseProps(Guid id, NoteProps props) =>
        Key.EncryptString(JsonSerializer.Serialize(props, PropsJson), Ctx(id, "sync_base_props"));

    // ---------------------------------------------------------------- tags across notes

    /// <summary>Every tag in use, with counts, sorted by name.</summary>
    public IReadOnlyList<TagCount> ListTags()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach ((Guid _, NoteProps props) in AllProps())
            foreach (string t in props.Tags)
                counts[t] = counts.TryGetValue(t, out int n) ? n + 1 : 1;
        return counts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new TagCount(kv.Key, kv.Value)).ToList();
    }

    private List<(Guid Id, NoteProps Props)> AllProps()
    {
        var list = new List<(Guid, NoteProps)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, props FROM notes WHERE props IS NOT NULL";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = Guid.Parse(r.GetString(0));
            list.Add((id, DecryptProps(id, (byte[])r[1])));
        }
        return list;
    }

    /// <summary>
    /// Renames a tag on every note ("work" to "job" also renames "work/acme" to "job/acme").
    /// Renaming to an empty name removes the tag. Returns the ids of the notes changed.
    /// </summary>
    public IReadOnlyList<Guid> RenameTag(string oldTag, string newTag)
    {
        oldTag = NoteProps.NormalizeTag(oldTag);
        newTag = NoteProps.NormalizeTag(newTag);
        var changed = new List<Guid>();
        if (oldTag.Length == 0)
            return changed;
        using var tx = _conn.BeginTransaction();
        foreach ((Guid id, NoteProps props) in AllProps())
        {
            if (!props.HasTag(oldTag))
                continue;
            var tags = props.Tags.Select(t =>
                    !NoteProps.TagIsWithin(t, oldTag) ? t
                    : newTag.Length == 0 ? ""
                    : newTag + t[oldTag.Length..])
                .ToList();
            NoteProps updated = props.WithTags(tags);
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE notes SET props = $p, local_seq = local_seq + 1, sync_dirty = 1 WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.Parameters.AddWithValue("$p", EncryptProps(id, updated));
            cmd.ExecuteNonQuery();
            changed.Add(id);
        }
        tx.Commit();
        if (newTag.Length == 0)
            SetTagColor(oldTag, null);
        else if (GetTagColors().TryGetValue(oldTag, out int color))
        {
            SetTagColor(oldTag, null);
            SetTagColor(newTag, color);
        }
        return changed;
    }

    /// <summary>Removes a tag (and the tags inside it) from every note.</summary>
    public IReadOnlyList<Guid> DeleteTag(string tag) => RenameTag(tag, "");

    // ---------------------------------------------------------------- tag colours (this PC only)

    /// <summary>Colours chosen for tags, as ARGB values. Kept on this PC only.</summary>
    public IReadOnlyDictionary<string, int> GetTagColors() =>
        GetEncryptedMeta<Dictionary<string, int>>("tag_colors") is { } d
            ? new Dictionary<string, int>(d, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public void SetTagColor(string tag, int? argb)
    {
        var colors = new Dictionary<string, int>(GetTagColors(), StringComparer.OrdinalIgnoreCase);
        tag = NoteProps.NormalizeTag(tag);
        if (argb is { } c)
            colors[tag] = c;
        else
            colors.Remove(tag);
        SetEncryptedMeta("tag_colors", colors);
    }

    /// <summary>The colour of the note's first tag that has one (tags inside a coloured tag use its colour).</summary>
    public static int? ColorFor(NoteProps props, IReadOnlyDictionary<string, int> colors)
    {
        foreach (string tag in props.Tags)
        {
            string t = tag;
            while (true)
            {
                if (colors.TryGetValue(t, out int c))
                    return c;
                int slash = t.LastIndexOf('/');
                if (slash < 0)
                    break;
                t = t[..slash];
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- saved searches (this PC only)

    public IReadOnlyList<SavedSearch> GetSavedSearches() =>
        GetEncryptedMeta<List<SavedSearch>>("saved_searches") ?? [];

    public void SetSavedSearches(IEnumerable<SavedSearch> searches) =>
        SetEncryptedMeta("saved_searches", searches.ToList());

    // ---------------------------------------------------------------- searching

    /// <summary>
    /// Decrypts notes one at a time for a search (newest first). With <paramref name="includeVersions"/>,
    /// each note's history versions follow it. Nothing decrypted is kept by the vault.
    /// </summary>
    public IEnumerable<SearchDocument> EnumerateForSearch(bool includeVersions)
    {
        IReadOnlyDictionary<Guid, NoteSyncState> states = GetSyncStates();
        var ids = new List<Guid>();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id FROM notes ORDER BY modified DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                ids.Add(Guid.Parse(r.GetString(0)));
        }
        foreach (Guid id in ids)
        {
            Note? note = GetNote(id);
            if (note is null)
                continue;
            states.TryGetValue(id, out NoteSyncState? st);
            bool synced = st is { Synced: true };
            bool conflict = st is { HasConflict: true };
            yield return new SearchDocument(id, null, note.Title, note.Body, note.Props, note.CreatedUtc, note.ModifiedUtc, synced, conflict);
            if (!includeVersions)
                continue;
            foreach (NoteVersionInfo v in ListVersions(id))
            {
                string? body = GetVersionBody(v);
                if (body is not null)
                    yield return new SearchDocument(id, v.Id, v.Title, body, note.Props, note.CreatedUtc, v.CreatedUtc, synced, conflict);
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    private T? GetEncryptedMeta<T>(string name) where T : class =>
        GetMeta("enc." + name) is { } blob
            ? JsonSerializer.Deserialize<T>(Key.DecryptString(blob, "meta:" + name), PropsJson)
            : null;

    private void SetEncryptedMeta<T>(string name, T value)
    {
        using var tx = _conn.BeginTransaction();
        SetMeta("enc." + name, Key.EncryptString(JsonSerializer.Serialize(value, PropsJson), "meta:" + name), tx);
        tx.Commit();
    }
}
