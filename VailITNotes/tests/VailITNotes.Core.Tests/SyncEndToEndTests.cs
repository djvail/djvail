using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using VailITNotes.Core.Data;
using VailITNotes.Core.Sync;
using VailITNotes.SyncService;

namespace VailITNotes.Core.Tests;

/// <summary>
/// Runs the real sync service on localhost and two "PCs" (each its own vault and sync engine).
/// </summary>
public sealed class SyncEndToEndTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vailitnotes-sync-" + Guid.NewGuid().ToString("N"));
    private WebApplication _server = null!;
    private Uri _url = null!;
    private string _pin = null!;
    private string _setupCode = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _server = SyncServer.Build([], o =>
        {
            o.DataFolder = Path.Combine(_dir, "server");
            o.Port = 0;
            o.AuthAttemptsPerMinute = 1000;
        }, IPAddress.Loopback);
        await _server.StartAsync();
        _url = SyncApiClient.ParseAddress(_server.Urls.First());
        _pin = _server.Services.GetRequiredService<X509Certificate2>().GetCertHashString(HashAlgorithmName.SHA256);
        _setupCode = _server.Services.GetRequiredService<SyncStore>().GetOrCreateSetupCode()!;
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        await _server.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class Pc : IDisposable
    {
        public NoteVault Vault { get; }
        public SyncEngine Engine { get; }

        public Pc(string path, bool live = false)
        {
            Vault = new NoteVault(path);
            Vault.Initialize("local password " + path);
            Engine = new SyncEngine(Vault, () => new SyncEngineOptions { LiveUpdates = live });
        }

        public void Dispose()
        {
            Engine.Dispose();
            Vault.Dispose();
        }
    }

    private async Task<(Pc A, Pc B)> TwoPcs(bool liveB = false)
    {
        var a = new Pc(Path.Combine(_dir, "a.vault"));
        var b = new Pc(Path.Combine(_dir, "b.vault"), liveB);

        // An unknown self-signed certificate is refused until the user accepts its fingerprint.
        var ex = await Assert.ThrowsAsync<UntrustedCertificateException>(() =>
            a.Engine.ConnectAsync(_url, null, "sync passphrase", "PC-A", _setupCode, false));
        Assert.Equal(_pin, ex.Sha256Hex, ignoreCase: true);

        await a.Engine.ConnectAsync(_url, ex.Sha256Hex, "sync passphrase", "PC-A", _setupCode, false);
        await Assert.ThrowsAsync<SyncServiceException>(() =>
            b.Engine.ConnectAsync(_url, _pin, "wrong passphrase", "PC-B", null, false));
        await b.Engine.ConnectAsync(_url, _pin, "sync passphrase", "PC-B", null, false);
        return (a, b);
    }

    [Fact]
    public async Task Notes_sync_between_pcs_and_the_service_cannot_read_them()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            Note shared = a.Vault.CreateNote("Shopping SecretWord", "milk\neggs", synced: true);
            Note local = a.Vault.CreateNote("Diary", "local only text", synced: false);
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();

            Note onB = b.Vault.GetNote(shared.Id)!;
            Assert.Equal("Shopping SecretWord", onB.Title);
            Assert.Equal("milk\neggs", onB.Body);
            Assert.Null(b.Vault.GetNote(local.Id));

            // The service only has ciphertext, and nothing for the local-only note.
            SyncStore store = _server.Services.GetRequiredService<SyncStore>();
            ChangesResponse all = store.GetChanges(0);
            RemoteNote stored = Assert.Single(all.Notes);
            Assert.Equal(shared.Id, stored.Id);
            Assert.DoesNotContain("SecretWord", Encoding.UTF8.GetString(Convert.FromBase64String(stored.Data!)));
            byte[] db = File.ReadAllBytes(Path.Combine(_dir, "server", "sync.db"));
            Assert.DoesNotContain("SecretWord", Encoding.UTF8.GetString(db));
            Assert.DoesNotContain("local only", Encoding.UTF8.GetString(db));
        }
    }

    [Fact]
    public async Task Edits_on_both_pcs_to_different_lines_are_merged()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            Note n = a.Vault.CreateNote("List", "one\ntwo\nthree", synced: true);
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();

            a.Vault.UpdateNote(n.Id, "List", "ONE\ntwo\nthree");
            b.Vault.UpdateNote(n.Id, "List", "one\ntwo\nTHREE");
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync(); // conflict on upload → merged → uploaded
            await a.Engine.SyncNowAsync();

            Assert.Equal("ONE\ntwo\nTHREE", a.Vault.GetNote(n.Id)!.Body);
            Assert.Equal("ONE\ntwo\nTHREE", b.Vault.GetNote(n.Id)!.Body);
            Assert.False(a.Vault.GetSyncState(n.Id)!.Dirty);
            Assert.False(b.Vault.GetSyncState(n.Id)!.Dirty);
            // B kept its pre-merge text in its local history.
            Assert.Contains(b.Vault.ListVersions(n.Id), v => b.Vault.GetVersionBody(v) == "one\ntwo\nTHREE");
        }
    }

    [Fact]
    public async Task Tags_and_flags_sync_and_changes_on_both_pcs_combine()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            Note n = a.Vault.CreateNote("", "Untitled note\nline two", synced: true, props: new NoteProps(["work"], false, false));
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();
            Assert.Equal(["work"], b.Vault.GetProps(n.Id).Tags);
            Assert.Equal("", b.Vault.GetNote(n.Id)!.Title);

            // A adds a tag and pins it; B removes "work", adds "home" and edits the text.
            a.Vault.SetProps(n.Id, new NoteProps(["work", "urgent"], true, false));
            b.Vault.SetProps(n.Id, new NoteProps(["home"], false, false));
            b.Vault.UpdateNote(n.Id, "", "Untitled note\nline two\nline three");
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();
            await a.Engine.SyncNowAsync();

            foreach (Pc pc in new[] { a, b })
            {
                Note got = pc.Vault.GetNote(n.Id)!;
                Assert.Equal(["home", "urgent"], got.Props.Tags);
                Assert.True(got.Props.Pinned);
                Assert.Equal("Untitled note\nline two\nline three", got.Body);
                Assert.False(pc.Vault.GetSyncState(n.Id)!.Dirty);
            }
        }
    }

    [Fact]
    public async Task Edits_to_the_same_line_wait_for_the_user_then_sync()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            Note n = a.Vault.CreateNote("Plan", "start\nmiddle\nend", synced: true);
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();

            a.Vault.UpdateNote(n.Id, "Plan", "start\nmiddle from A\nend");
            b.Vault.UpdateNote(n.Id, "Plan", "start\nmiddle from B\nend");
            await a.Engine.SyncNowAsync();
            int conflictEvents = 0;
            b.Engine.ConflictsChanged += (_, _) => conflictEvents++;
            await b.Engine.SyncNowAsync();

            Assert.True(conflictEvents > 0);
            SyncConflict c = b.Vault.GetConflict(n.Id)!;
            Assert.Equal("start\nmiddle\nend", c.BaseBody);
            Assert.Equal("start\nmiddle from B\nend", c.LocalBody);
            Assert.Equal("start\nmiddle from A\nend", c.Remote.Body);
            Assert.Equal("PC-A", c.Remote.DeviceName);
            Assert.Empty(b.Vault.GetPendingUploads()); // nothing is uploaded until the user decides

            string resolved = TextMerge.Merge(c.BaseBody, c.LocalBody, c.Remote.Body).ToText();
            b.Engine.ResolveConflict(n.Id, "Plan", resolved);
            await b.Engine.SyncNowAsync();
            await a.Engine.SyncNowAsync();

            Assert.Equal("start\nmiddle from B\nmiddle from A\nend", a.Vault.GetNote(n.Id)!.Body);
            Assert.Null(b.Vault.GetConflict(n.Id));
        }
    }

    [Fact]
    public async Task Sync_can_be_turned_off_per_note_and_deletes_propagate()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            Note keep = a.Vault.CreateNote("Keep", "k", synced: true);
            Note gone = a.Vault.CreateNote("Gone", "g", synced: true);
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();

            // Turning sync off on A: A's later edits stay on A.
            a.Vault.SetSyncMode(keep.Id, false);
            a.Vault.UpdateNote(keep.Id, "Keep", "private edit");
            a.Vault.DeleteNote(gone.Id);
            await a.Engine.SyncNowAsync();
            await b.Engine.SyncNowAsync();

            Assert.Equal("k", b.Vault.GetNote(keep.Id)!.Body);
            Assert.Null(b.Vault.GetNote(gone.Id));

            // ...and the deleted note can be restored from the service.
            IReadOnlyList<ServerNoteView> server = await b.Engine.GetServerNotesAsync();
            ServerNoteView deleted = Assert.Single(server, v => v.Deleted);
            Assert.Equal("Gone", deleted.Title);
            await b.Engine.RestoreAsync(deleted);
            Assert.Equal("g", b.Vault.GetNote(gone.Id)!.Body);
        }
    }

    [Fact]
    public async Task Other_pcs_are_notified_of_changes_straight_away()
    {
        (Pc a, Pc b) = await TwoPcs(liveB: true);
        using (a)
        using (b)
        {
            var added = new TaskCompletionSource<RemoteChangeEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            b.Engine.NoteAdded += (_, e) => added.TrySetResult(e);
            await Task.Delay(1500); // let B's live connection open

            Note n = a.Vault.CreateNote("Ping", "hello", synced: true);
            await a.Engine.SyncNowAsync();

            RemoteChangeEventArgs e = await added.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(n.Id, e.NoteId);
            Assert.Equal("PC-A", e.DeviceName);
            b.Engine.Stop(); // stop before reading B's vault from this thread
            Assert.Equal("hello", b.Vault.GetNote(n.Id)!.Body);
        }
    }

    [Fact]
    public async Task A_removed_pc_can_no_longer_sync()
    {
        (Pc a, Pc b) = await TwoPcs();
        using (a)
        using (b)
        {
            List<DeviceInfo> devices = await a.Engine.GetDevicesAsync();
            Assert.Equal(2, devices.Count);
            await a.Engine.RevokeDeviceAsync(devices.Single(d => d.Name == "PC-B").Id);

            b.Vault.CreateNote("x", "y", synced: true);
            await b.Engine.SyncNowAsync();
            Assert.Equal(SyncStatus.Error, b.Engine.Status);
        }
    }
}
