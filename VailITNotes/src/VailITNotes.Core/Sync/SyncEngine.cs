using System.Net;
using System.Security.Cryptography;
using System.Text;
using VailITNotes.Core.Data;
using VailITNotes.Core.Security;

namespace VailITNotes.Core.Sync;

public enum SyncStatus
{
    /// <summary>This PC is not connected to a sync service.</summary>
    NotConfigured,
    /// <summary>Connected before, but sync is paused (app locked).</summary>
    Paused,
    Connecting,
    Online,
    /// <summary>The service cannot be reached; changes are kept and sent later.</summary>
    Offline,
    /// <summary>Needs attention (removed from the service, certificate changed, ...).</summary>
    Error,
}

public sealed class SyncEngineOptions
{
    /// <summary>Add notes created on other PCs to this PC automatically.</summary>
    public bool AutoAddRemoteNotes { get; init; } = true;
    public int MaxVersionsPerNote { get; init; } = 100;
    /// <summary>Listen for change notices and sync on a timer. Off only in tests that sync by hand.</summary>
    public bool LiveUpdates { get; init; } = true;
}

/// <summary>A note as the service has it, decrypted for display in the Sync window.</summary>
public sealed record ServerNoteView(Guid Id, string Title, long Revision, DateTime UpdatedUtc, string DeviceName, bool Deleted, bool OnThisPc);

public sealed class RemoteChangeEventArgs(Guid noteId, string deviceName) : EventArgs
{
    public Guid NoteId { get; } = noteId;
    public string DeviceName { get; } = deviceName;
    /// <summary>For updates: this PC's unsynced edits were combined with the other PC's.</summary>
    public bool Merged { get; init; }
    /// <summary>For deletions: the note had unsynced edits here, so it was kept as a local-only note.</summary>
    public bool KeptAsLocal { get; init; }
}

/// <summary>
/// Keeps synced notes in step with VailITNotes Sync Service.
///
/// * Uploads notes changed here; downloads notes changed elsewhere (as soon as the service
///   announces them over a WebSocket, and every few minutes as a fallback).
/// * When both sides changed a note, combines the edits line by line (<see cref="TextMerge"/>).
///   Overlapping edits are stored as a conflict for the user to decide.
/// * Notes are encrypted with the sync key before they leave this PC.
///
/// Call every method on the same thread (the UI thread in the app); events are raised there too.
/// The vault must be unlocked while syncing: <see cref="Stop"/> before locking it.
/// </summary>
public sealed class SyncEngine : IDisposable
{
    private readonly NoteVault _vault;
    private readonly Func<SyncEngineOptions> _options;
    private readonly SynchronizationContext? _context;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _debounce;
    private readonly Timer _periodic;
    private SyncApiClient? _api;
    private byte[]? _syncKey;
    private string? _deviceId;
    private CancellationTokenSource? _cts;
    private bool _again;
    private bool _listening;

    public SyncEngine(NoteVault vault, Func<SyncEngineOptions>? options = null)
    {
        _vault = vault;
        _options = options ?? (() => new SyncEngineOptions());
        _context = SynchronizationContext.Current;
        _debounce = new Timer(_ => OnContext(() => _ = SyncNowAsync()));
        _periodic = new Timer(_ => OnContext(() => _ = SyncNowAsync()));
    }

    public SyncStatus Status { get; private set; } = SyncStatus.NotConfigured;
    public string StatusText { get; private set; } = "Sync is not set up";
    public DateTime? LastSyncUtc { get; private set; }
    public bool IsRunning => _api is not null;

    public bool IsConfigured => _vault.IsUnlocked ? _vault.GetSyncValue("server") is not null : Status != SyncStatus.NotConfigured;
    public string? ServerAddress => _vault.GetSyncValue("server");
    public string? DeviceName => _vault.GetSyncValue("deviceName");
    public string? CertificatePin => _vault.GetSyncValue("pin");

    public event EventHandler? StatusChanged;
    /// <summary>Raised before a note is changed by sync, so an open editor can save first.</summary>
    public event EventHandler<Guid>? BeforeNoteChange;
    public event EventHandler<RemoteChangeEventArgs>? NoteUpdated;
    public event EventHandler<RemoteChangeEventArgs>? NoteAdded;
    public event EventHandler<RemoteChangeEventArgs>? NoteDeleted;
    public event EventHandler? ConflictsChanged;

    private void OnContext(Action action)
    {
        if (_context is null)
            action();
        else
            _context.Post(_ => action(), null);
    }

    private void SetStatus(SyncStatus status, string text)
    {
        if (Status == status && StatusText == text)
            return;
        Status = status;
        StatusText = text;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- connecting

    /// <summary>
    /// Connects this PC to a sync service: creates the sync space when <paramref name="setupCode"/>
    /// is given (first PC), otherwise joins it with the sync passphrase.
    /// </summary>
    /// <exception cref="UntrustedCertificateException">Ask the user to check the fingerprint, then call again with it as <paramref name="pin"/>.</exception>
    public async Task ConnectAsync(Uri server, string? pin, string passphrase, string deviceName, string? setupCode, bool syncExistingNotes)
    {
        Stop();
        using var api = new SyncApiClient(server, pin);
        ServerInfo info = await api.GetInfoAsync();
        JoinResponse joined;
        byte[] syncKey;

        if (setupCode is not null)
        {
            if (info.Initialized)
                throw new SyncServiceException(HttpStatusCode.Conflict,
                    "This sync service is already set up. Choose \"Join\" and use the sync passphrase.");
            byte[] salt = VaultCrypto.RandomBytes(VaultCrypto.SaltSize);
            int iterations = VaultCrypto.DefaultIterations;
            (byte[] kek, byte[] auth) = await Task.Run(() => SyncCrypto.DeriveKeys(passphrase, salt, iterations));
            syncKey = VaultCrypto.RandomBytes(VaultCrypto.KeySize);
            try
            {
                joined = await api.SetupAsync(new SetupRequest(setupCode.Trim().ToUpperInvariant(),
                    Convert.ToBase64String(salt), iterations,
                    Convert.ToBase64String(SyncCrypto.AuthHash(auth)),
                    Convert.ToBase64String(SyncCrypto.WrapSyncKey(kek, syncKey)), deviceName));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
                CryptographicOperations.ZeroMemory(auth);
            }
        }
        else
        {
            if (!info.Initialized)
                throw new SyncServiceException(HttpStatusCode.NotFound,
                    "This sync service has not been set up yet. On the first PC choose \"Create\" and enter the setup code the service shows.");
            JoinParams jp = await api.GetJoinParamsAsync();
            (byte[] kek, byte[] auth) = await Task.Run(() =>
                SyncCrypto.DeriveKeys(passphrase, Convert.FromBase64String(jp.KdfSalt), jp.KdfIterations));
            try
            {
                joined = await api.JoinAsync(new JoinRequest(Convert.ToBase64String(auth), deviceName));
                syncKey = SyncCrypto.UnwrapSyncKey(kek, Convert.FromBase64String(joined.WrappedSyncKey));
            }
            catch (CryptographicException)
            {
                throw new SyncServiceException(HttpStatusCode.Forbidden, "The sync passphrase is not right.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
                CryptographicOperations.ZeroMemory(auth);
            }
        }

        _vault.ResetSyncState();
        if (syncExistingNotes)
            _vault.SetSyncModeForAll(true);
        _vault.SetSyncValue("server", server.ToString());
        _vault.SetSyncValue("pin", pin);
        _vault.SetSyncValue("serverId", joined.ServerId);
        _vault.SetSyncValue("deviceId", joined.DeviceId);
        _vault.SetSyncValue("deviceName", deviceName);
        _vault.SetSyncValue("lastSeq", "0");
        _vault.SetSyncSecret("token", Encoding.UTF8.GetBytes(joined.DeviceToken));
        _vault.SetSyncSecret("key", syncKey);
        CryptographicOperations.ZeroMemory(syncKey);
        Start();
    }

    /// <summary>Disconnects this PC. Notes stay here; the service and other PCs are not changed.</summary>
    public async Task DisconnectAsync()
    {
        string? deviceId = _deviceId;
        SyncApiClient? api = _api;
        if (api is not null && deviceId is not null)
        {
            try
            {
                await api.RevokeDeviceAsync(deviceId);
            }
            catch (Exception ex) when (ex is HttpRequestException or SyncServiceException or TaskCanceledException or UntrustedCertificateException)
            {
                // Offline: the service keeps the entry until it is removed from another PC.
            }
        }
        Stop();
        _vault.ResetSyncState();
        SetStatus(SyncStatus.NotConfigured, "Sync is not set up");
    }

    // ---------------------------------------------------------------- running

    /// <summary>Starts syncing (after unlocking). Does nothing if this PC is not connected.</summary>
    public void Start()
    {
        if (_api is not null || !_vault.IsUnlocked)
            return;
        string? server = _vault.GetSyncValue("server");
        byte[]? token = _vault.GetSyncSecret("token");
        byte[]? key = _vault.GetSyncSecret("key");
        if (server is null || token is null || key is null)
        {
            SetStatus(SyncStatus.NotConfigured, "Sync is not set up");
            return;
        }
        string tokenText = Encoding.UTF8.GetString(token);
        _syncKey = key;
        _deviceId = _vault.GetSyncValue("deviceId");
        _api = new SyncApiClient(new Uri(server), _vault.GetSyncValue("pin"), tokenText);
        _cts = new CancellationTokenSource();
        SetStatus(SyncStatus.Connecting, "Connecting…");

        if (!_options().LiveUpdates)
            return;
        CancellationToken ct = _cts.Token;
        SyncApiClient api = _api;
        _ = Task.Run(() => api.ListenAsync(tokenText,
            notice =>
            {
                if (notice.DeviceId != _deviceId)
                    OnContext(() => RequestSync(300));
            },
            connected => OnContext(() =>
            {
                if (ct.IsCancellationRequested)
                    return;
                _listening = connected;
                if (connected)
                    RequestSync(0); // catch up on anything missed while disconnected
                else if (Status == SyncStatus.Online)
                    SetStatus(SyncStatus.Offline, "Offline: changes will be sent when the sync service is back");
            }),
            ct));
        _periodic.Change(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        RequestSync(0);
    }

    /// <summary>Stops syncing and wipes the sync key from memory (before locking).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _api?.Dispose();
        _api = null;
        _listening = false;
        if (_syncKey is not null)
            CryptographicOperations.ZeroMemory(_syncKey);
        _syncKey = null;
        _debounce.Change(Timeout.Infinite, Timeout.Infinite);
        _periodic.Change(Timeout.Infinite, Timeout.Infinite);
        if (Status != SyncStatus.NotConfigured)
            SetStatus(SyncStatus.Paused, "Sync paused");
    }

    /// <summary>Syncs soon (changes made in quick succession are sent together).</summary>
    public void RequestSync(int delayMs = 1500)
    {
        if (_api is not null && _options().LiveUpdates)
            _debounce.Change(delayMs, Timeout.Infinite);
    }

    /// <summary>Uploads local changes, then downloads changes from other PCs.</summary>
    public async Task SyncNowAsync()
    {
        if (_api is null || _syncKey is null || _cts is null)
            return;
        if (!await _gate.WaitAsync(0))
        {
            _again = true; // a sync is running: go round once more when it finishes
            return;
        }
        CancellationToken ct = _cts.Token;
        try
        {
            do
            {
                _again = false;
                await PushDeletesAsync(ct);
                await PushChangesAsync(ct);
                await PullAsync(ct);
            }
            while (_again && !ct.IsCancellationRequested);
            LastSyncUtc = DateTime.UtcNow;
            int conflicts = _vault.GetConflictedNotes().Count;
            SetStatus(SyncStatus.Online, conflicts > 0
                ? $"{conflicts} note{(conflicts == 1 ? "" : "s")} need{(conflicts == 1 ? "s" : "")} your attention"
                : $"Synced {DateTime.Now:t}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (InvalidOperationException) when (!_vault.IsUnlocked)
        {
            // Locked part-way through: picks up again after unlocking.
        }
        catch (SyncServiceException ex) when (ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            Stop();
            SetStatus(SyncStatus.Error, "This PC was removed from sync. Connect again in Tools > Sync.");
        }
        catch (UntrustedCertificateException)
        {
            SetStatus(SyncStatus.Error, "The sync service's certificate changed. Check it in Tools > Sync.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or SyncServiceException)
        {
            SetStatus(SyncStatus.Offline, "Offline: changes will be sent when the sync service is back");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task PushDeletesAsync(CancellationToken ct)
    {
        foreach ((Guid id, long baseRev) in _vault.GetPendingDeletes())
        {
            try
            {
                await _api!.DeleteNoteAsync(id, baseRev, ct);
            }
            catch (SyncConflictException ex) when (ex.Current.DeviceId == _deviceId && !ex.Current.Deleted)
            {
                // Our own upload landed after the delete was queued: delete that revision instead.
                await _api!.DeleteNoteAsync(id, ex.Current.Revision, ct);
            }
            catch (SyncConflictException)
            {
                // Edited on another PC after it was deleted here: keep their edits (it comes back).
            }
            _vault.RemovePendingDelete(id);
        }
    }

    private async Task PushChangesAsync(CancellationToken ct)
    {
        foreach (Guid id in _vault.GetPendingUploads())
        {
            ct.ThrowIfCancellationRequested();
            NoteSyncState? state = _vault.GetSyncState(id);
            Note? note = _vault.GetNote(id);
            if (state is null || note is null)
                continue;
            string data = SyncCrypto.EncryptNote(_syncKey!, id, new SyncNotePayload(note.Title, note.Body, note.CreatedUtc) { Props = note.Props });
            try
            {
                PutNoteResponse resp = await _api!.PutNoteAsync(id, state.Revision, data, ct);
                _vault.MarkUploaded(id, resp.Revision, note.Title, note.Body, state.LocalSeq);
                _vault.SetSyncBaseProps(id, note.Props);
            }
            catch (SyncConflictException ex)
            {
                ApplyRemote(ex.Current);
                _again = true; // upload the merged text
            }
        }
    }

    private async Task PullAsync(CancellationToken ct)
    {
        long since = long.TryParse(_vault.GetSyncValue("lastSeq"), out long s) ? s : 0;
        while (true)
        {
            ChangesResponse resp = await _api!.GetChangesAsync(since, ct);
            foreach (RemoteNote n in resp.Notes)
                ApplyRemote(n);
            since = resp.HasMore && resp.Notes.Count > 0 ? resp.Notes[^1].Revision : resp.Latest;
            _vault.SetSyncValue("lastSeq", since.ToString());
            if (!resp.HasMore)
                break;
        }
        if (_vault.GetPendingUploads().Count > 0)
            _again = true;
    }

    /// <summary>Brings one note from the service into this PC (no network calls, so it cannot be interleaved with edits).</summary>
    private void ApplyRemote(RemoteNote r)
    {
        NoteSyncState? state = _vault.GetSyncState(r.Id);
        var args = new RemoteChangeEventArgs(r.Id, r.DeviceName);

        if (r.Deleted)
        {
            if (state is null || !state.Synced || state.Revision >= r.Revision)
                return;
            BeforeNoteChange?.Invoke(this, r.Id);
            state = _vault.GetSyncState(r.Id)!;
            if (state.Dirty)
            {
                // Unsynced edits here: keep them, as a note on this PC only.
                _vault.SetSyncMode(r.Id, false);
                NoteDeleted?.Invoke(this, new RemoteChangeEventArgs(r.Id, r.DeviceName) { KeptAsLocal = true });
            }
            else
            {
                _vault.DeleteNote(r.Id, thisPcOnly: true);
                NoteDeleted?.Invoke(this, args);
            }
            ConflictsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        SyncNotePayload remote;
        try
        {
            remote = SyncCrypto.DecryptNote(_syncKey!, r.Id, r.Data!);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or System.Text.Json.JsonException)
        {
            return; // not readable with our key (corrupt or tampered): ignore it
        }

        if (state is null)
        {
            if (_options().AutoAddRemoteNotes)
            {
                _vault.CreateFromRemote(r.Id, remote, r.Revision);
                NoteAdded?.Invoke(this, args);
            }
            return;
        }
        if (!state.Synced || r.Revision <= state.Revision)
            return;

        if (state.HasConflict)
        {
            // Still waiting for the user: compare against the newest version instead.
            _vault.SetConflict(r.Id, new PendingRemote(remote.Title, remote.Body, r.Revision, r.DeviceName, r.UpdatedUtc));
            ConflictsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        BeforeNoteChange?.Invoke(this, r.Id); // lets an open editor save first
        state = _vault.GetSyncState(r.Id)!;
        Note local = _vault.GetNote(r.Id)!;
        NoteProps? baseProps = _vault.GetSyncBaseProps(r.Id);
        // A PC with VailITNotes 1.1 sends no tags: treat that as "tags unchanged".
        NoteProps remoteProps = remote.Props ?? baseProps ?? local.Props;

        if (!state.Dirty)
        {
            KeepLocalVersion(local, remote.Title, remote.Body);
            _vault.ApplyRemote(r.Id, remote.Title, remote.Body, remote.Title, remote.Body, r.Revision, needsUpload: false);
            _vault.SetPropsFromSync(r.Id, remoteProps, remoteProps);
            NoteUpdated?.Invoke(this, args);
            return;
        }

        // Changed here and there: combine the edits. Tags and flags always combine.
        NoteProps props = NoteProps.Merge(baseProps, local.Props, remoteProps);
        (string Title, string Body) b = _vault.GetSyncBase(r.Id) ?? ("", "");
        MergeResult merged = TextMerge.Merge(b.Body, local.Body, remote.Body);
        string title = TextMerge.MergeTitle(b.Title, local.Title, remote.Title, out bool titleConflict);
        if (!merged.HasConflicts && !titleConflict)
        {
            string body = merged.ToText();
            KeepLocalVersion(local, title, body);
            _vault.ApplyRemote(r.Id, title, body, remote.Title, remote.Body, r.Revision, needsUpload: true);
            _vault.SetPropsFromSync(r.Id, props, remoteProps);
            NoteUpdated?.Invoke(this, new RemoteChangeEventArgs(r.Id, r.DeviceName) { Merged = true });
        }
        else
        {
            _vault.SetPropsFromSync(r.Id, props, remoteProps);
            _vault.SetConflict(r.Id, new PendingRemote(remote.Title, remote.Body, r.Revision, r.DeviceName, r.UpdatedUtc));
            ConflictsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Saves this PC's text in the note's local history before sync replaces it.</summary>
    private void KeepLocalVersion(Note local, string newTitle, string newBody)
    {
        if (local.Body != newBody || local.Title != newTitle)
            _vault.AddVersion(local.Id, local.Title, local.Body, _options().MaxVersionsPerNote);
    }

    // ---------------------------------------------------------------- conflicts

    public IReadOnlyList<Guid> ConflictedNotes => _vault.IsUnlocked ? _vault.GetConflictedNotes() : [];

    /// <summary>Saves the user's decision for a conflict and uploads it.</summary>
    public void ResolveConflict(Guid id, string title, string body)
    {
        Note? local = _vault.GetNote(id);
        if (local is not null)
            KeepLocalVersion(local, title, body);
        _vault.ResolveConflict(id, title, body);
        ConflictsChanged?.Invoke(this, EventArgs.Empty);
        RequestSync(0);
    }

    // ---------------------------------------------------------------- the Sync window

    private SyncApiClient Api => _api ?? throw new InvalidOperationException("Sync is not running.");

    /// <summary>Every note on the service (decrypted titles), including recently deleted ones.</summary>
    public async Task<IReadOnlyList<ServerNoteView>> GetServerNotesAsync()
    {
        var all = new List<RemoteNote>();
        long since = 0;
        while (true)
        {
            ChangesResponse resp = await Api.GetChangesAsync(since);
            all.AddRange(resp.Notes);
            if (!resp.HasMore || resp.Notes.Count == 0)
                break;
            since = resp.Notes[^1].Revision;
        }

        IReadOnlyDictionary<Guid, NoteSyncState> states = _vault.GetSyncStates();
        var views = new List<ServerNoteView>();
        foreach (RemoteNote n in all)
        {
            string title = "(cannot be read)";
            RemoteNote? readable = n;
            if (n.Deleted)
            {
                // Show the title it had before it was deleted.
                readable = null;
                List<RevisionInfo> revs = await Api.GetRevisionsAsync(n.Id);
                if (revs.FirstOrDefault(v => !v.Deleted) is { } last)
                    readable = await Api.GetRevisionAsync(n.Id, last.Revision);
            }
            if (readable?.Data is { } data)
            {
                try
                {
                    SyncNotePayload p = SyncCrypto.DecryptNote(_syncKey!, n.Id, data);
                    title = NoteTitles.Display(p.Title, p.Body);
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                }
            }
            bool here = states.TryGetValue(n.Id, out NoteSyncState? st) && st.Synced;
            views.Add(new ServerNoteView(n.Id, title, n.Revision, n.UpdatedUtc, n.DeviceName, n.Deleted, here));
        }
        return views;
    }

    /// <summary>Starts keeping a note from the service on this PC.</summary>
    public async Task AddToThisPcAsync(ServerNoteView view)
    {
        NoteSyncState? state = _vault.GetSyncState(view.Id);
        if (state is not null)
        {
            _vault.SetSyncMode(view.Id, true); // a local-only copy already here: sync it again
        }
        else
        {
            RemoteNote current = await Api.GetRevisionAsync(view.Id, view.Revision);
            SyncNotePayload payload = SyncCrypto.DecryptNote(_syncKey!, view.Id, current.Data!);
            _vault.CreateFromRemote(view.Id, payload, current.Revision);
            NoteAdded?.Invoke(this, new RemoteChangeEventArgs(view.Id, current.DeviceName));
        }
        RequestSync(0);
    }

    /// <summary>
    /// Deletes a note from the service. This PC keeps it as a local-only note;
    /// other PCs remove their copy (or keep it as local-only if it has unsynced edits).
    /// </summary>
    public async Task RemoveFromServerAsync(ServerNoteView view)
    {
        await Api.DeleteNoteAsync(view.Id, view.Revision);
        if (_vault.GetSyncState(view.Id) is not null)
            _vault.SetSyncMode(view.Id, false);
        RequestSync(0);
    }

    /// <summary>Brings back a note deleted from the service (it keeps old versions for a while).</summary>
    public async Task RestoreAsync(ServerNoteView view)
    {
        List<RevisionInfo> revs = await Api.GetRevisionsAsync(view.Id);
        RevisionInfo last = revs.FirstOrDefault(v => !v.Deleted)
            ?? throw new InvalidOperationException("The service no longer has a copy of this note.");
        RemoteNote old = await Api.GetRevisionAsync(view.Id, last.Revision);
        PutNoteResponse put = await Api.PutNoteAsync(view.Id, view.Revision, old.Data!);
        if (_vault.GetSyncState(view.Id) is null)
        {
            SyncNotePayload payload = SyncCrypto.DecryptNote(_syncKey!, view.Id, old.Data!);
            _vault.CreateFromRemote(view.Id, payload, put.Revision);
            NoteAdded?.Invoke(this, new RemoteChangeEventArgs(view.Id, DeviceName ?? ""));
        }
        RequestSync(0);
    }

    public Task<List<DeviceInfo>> GetDevicesAsync() => Api.GetDevicesAsync();

    public Task RevokeDeviceAsync(string deviceId) => Api.RevokeDeviceAsync(deviceId);

    public void Dispose()
    {
        Stop();
        _debounce.Dispose();
        _periodic.Dispose();
        _gate.Dispose();
    }
}
