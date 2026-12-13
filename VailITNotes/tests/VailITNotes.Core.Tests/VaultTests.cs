using VailITNotes.Core.Data;

namespace VailITNotes.Core.Tests;

public sealed class VaultTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vailitnotes-tests-" + Guid.NewGuid().ToString("N"));
    private string VaultPath => Path.Combine(_dir, "test.vault");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void New_vault_needs_a_password_and_round_trips_notes()
    {
        Guid id;
        using (var v = new NoteVault(VaultPath))
        {
            Assert.False(v.IsInitialized);
            v.Initialize("correct horse");
            Assert.True(v.IsUnlocked);
            id = v.CreateNote("Shopping", "milk\neggs").Id;
        }

        using (var v = new NoteVault(VaultPath))
        {
            Assert.True(v.IsInitialized);
            Assert.False(v.IsUnlocked);
            Assert.Throws<InvalidOperationException>(() => v.ListNotes());
            Assert.False(v.TryUnlock("wrong"));
            Assert.True(v.TryUnlock("correct horse"));
            var note = v.GetNote(id)!;
            Assert.Equal("Shopping", note.Title);
            Assert.Equal("milk\neggs", note.Body);
        }
    }

    [Fact]
    public void Note_text_is_not_stored_in_plain_text()
    {
        using (var v = new NoteVault(VaultPath))
        {
            v.Initialize("pw");
            v.CreateNote("SecretTitleXYZ", "SecretBodyXYZ");
            v.AddVersion(v.ListNotes()[0].Id, "SecretTitleXYZ", "SecretBodyXYZ", 0);
        }
        byte[] raw = File.ReadAllBytes(VaultPath);
        string asText = System.Text.Encoding.UTF8.GetString(raw);
        Assert.DoesNotContain("SecretTitleXYZ", asText);
        Assert.DoesNotContain("SecretBodyXYZ", asText);
    }

    [Fact]
    public void Lock_wipes_access_and_unlock_restores_it()
    {
        using var v = new NoteVault(VaultPath);
        v.Initialize("pw");
        var n = v.CreateNote("a", "b");
        v.Lock();
        Assert.False(v.IsUnlocked);
        Assert.Throws<InvalidOperationException>(() => v.GetNote(n.Id));
        Assert.True(v.TryUnlock("pw"));
        Assert.Equal("b", v.GetNote(n.Id)!.Body);
    }

    [Fact]
    public void Change_password_keeps_notes()
    {
        Guid id;
        using (var v = new NoteVault(VaultPath))
        {
            v.Initialize("old");
            id = v.CreateNote("t", "body").Id;
            Assert.False(v.ChangePassword("nope", "new"));
            Assert.True(v.ChangePassword("old", "new"));
        }
        using (var v = new NoteVault(VaultPath))
        {
            Assert.False(v.TryUnlock("old"));
            Assert.True(v.TryUnlock("new"));
            Assert.Equal("body", v.GetNote(id)!.Body);
        }
    }

    [Fact]
    public void Update_rename_search_and_delete()
    {
        using var v = new NoteVault(VaultPath);
        v.Initialize("pw");
        var a = v.CreateNote("Alpha", "the quick brown fox");
        var b = v.CreateNote("Beta", "lazy dog");
        v.UpdateNote(a.Id, "Alpha", "the quick red fox");
        v.RenameNote(b.Id, "Gamma");

        Assert.Single(v.Search("gamma", searchBodies: false));
        Assert.Empty(v.Search("red", searchBodies: false));
        Assert.Equal(a.Id, Assert.Single(v.Search("RED", searchBodies: true)).Id);
        Assert.Empty(v.Search("RED", searchBodies: true, matchCase: true));

        v.AddVersion(b.Id, "Gamma", "v1", 0);
        v.DeleteNote(b.Id);
        Assert.Null(v.GetNote(b.Id));
        Assert.Empty(v.ListVersions(b.Id));
        Assert.Single(v.ListNotes());
    }

    [Fact]
    public void Versions_are_listed_newest_first_and_pruned()
    {
        using var v = new NoteVault(VaultPath);
        v.Initialize("pw");
        var n = v.CreateNote("t", "0");
        for (int i = 1; i <= 5; i++)
            v.AddVersion(n.Id, "t", i.ToString(), maxVersions: 3);

        var versions = v.ListVersions(n.Id);
        Assert.Equal(3, versions.Count);
        Assert.Equal(["5", "4", "3"], versions.Select(x => v.GetVersionBody(x)!));
        Assert.Equal("5", v.GetLatestVersionBody(n.Id));

        v.PruneAllVersions(1);
        Assert.Single(v.ListVersions(n.Id));
    }

    [Fact]
    public void A_vault_from_before_sync_is_upgraded_and_its_notes_stay_local()
    {
        Directory.CreateDirectory(_dir);
        Guid id;
        using (var v = new NoteVault(VaultPath))
        {
            v.Initialize("pw");
            id = v.CreateNote("Old", "note").Id;
        }
        // Make it look like a version 1.0 vault: no sync columns.
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={VaultPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE notes_old AS SELECT id, title, body, created, modified, length FROM notes;
                DROP TABLE notes; ALTER TABLE notes_old RENAME TO notes; DROP TABLE sync_outbox;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var v = new NoteVault(VaultPath))
        {
            Assert.True(v.TryUnlock("pw"));
            Assert.Equal("note", v.GetNote(id)!.Body);
            NoteSyncState state = v.GetSyncState(id)!;
            Assert.False(state.Synced);
            v.UpdateNote(id, "Old", "edited");
            Assert.Empty(v.GetPendingUploads()); // local-only notes never upload
        }
    }

    [Fact]
    public void Backup_is_an_openable_copy()
    {
        string backup = Path.Combine(_dir, "backup.vault");
        Guid id;
        using (var v = new NoteVault(VaultPath))
        {
            v.Initialize("pw");
            id = v.CreateNote("t", "kept").Id;
            v.BackupTo(backup);
        }
        using var copy = new NoteVault(backup);
        Assert.True(copy.TryUnlock("pw"));
        Assert.Equal("kept", copy.GetNote(id)!.Body);
    }
}
