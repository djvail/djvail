using VailITNotes.Core.Data;
using VailITNotes.Core.Sync;
using VailITNotes.Dialogs;
using VailITNotes.UI;

namespace VailITNotes;

/// <summary>The app's side of sync: reacting to changes from other PCs, and the sync commands.</summary>
internal sealed partial class NotesApp
{
    public SyncEngine Sync { get; }

    /// <summary>New notes are synced when this PC is connected and the setting says so.</summary>
    public bool NewNotesSynced => Settings.SyncNewNotesByDefault && Sync.IsConfigured;

    private SyncEngine CreateSyncEngine()
    {
        var engine = new SyncEngine(Vault, () => new SyncEngineOptions
        {
            AutoAddRemoteNotes = Settings.AutoAddRemoteNotes,
            MaxVersionsPerNote = Settings.MaxVersionsPerNote,
        });

        engine.StatusChanged += (_, _) => ForEachWindow(w => w.UpdateSyncStatus());

        // Make sure an open editor's latest typing is saved before sync touches the note.
        engine.BeforeNoteChange += (_, id) =>
        {
            foreach (EditorForm w in _windows)
                if (w.FindEditor(id) is { } ed)
                    SaveEditor(ed);
        };

        engine.NoteUpdated += (_, e) =>
        {
            Note? note = Vault.GetNote(e.NoteId);
            if (note is null)
                return;
            foreach (EditorForm w in _windows)
            {
                if (w.FindEditor(e.NoteId) is not { } ed)
                    continue;
                ed.ApplyExternalChange(note);
                ed.TagColor = TagColorFor(note.Props);
                ed.LastVersionHash = NoteEditor.Hash(note.Body);
                ed.LastVersionUtc = DateTime.UtcNow;
                w.RefreshTabs();
            }
            Notify(e.Merged
                ? $"\"{note.DisplayTitle}\": your changes were combined with changes from {e.DeviceName}"
                : $"\"{note.DisplayTitle}\" was updated on {e.DeviceName}", e.NoteId);
        };

        engine.NoteAdded += (_, e) =>
        {
            if (Vault.GetNote(e.NoteId) is { } note)
                Notify($"New note from {e.DeviceName}: \"{note.DisplayTitle}\"", null);
        };

        engine.NoteDeleted += (_, e) =>
        {
            foreach (EditorForm w in _windows.ToList())
            {
                if (w.FindEditor(e.NoteId) is not { } ed)
                    continue;
                if (e.KeptAsLocal)
                    w.RefreshTabs();
                else
                    w.CloseEditor(ed, save: false);
            }
            Notify(e.KeptAsLocal
                ? $"A note was deleted on {e.DeviceName}. It had changes here that were not synced, so this PC kept it as a local-only note."
                : $"A note was deleted on {e.DeviceName}. (Tools > Sync can restore it.)", null);
        };

        engine.ConflictsChanged += (_, _) =>
        {
            ForEachWindow(w => w.UpdateSyncStatus());
            int count = engine.ConflictedNotes.Count;
            if (count > 0)
                Notify(count == 1
                    ? "A note was changed here and on another PC in the same place. Click to review it."
                    : $"{count} notes were changed here and on another PC in the same place. Click to review.", null, isConflict: true);
        };
        return engine;
    }

    private void ForEachWindow(Action<EditorForm> action)
    {
        foreach (EditorForm w in _windows.ToList())
            if (!w.IsDisposed)
                action(w);
    }

    /// <summary>Shows a short message in every window's status bar (and flashes the taskbar if the app is in the background).</summary>
    private void Notify(string message, Guid? noteId, bool isConflict = false) =>
        ForEachWindow(w => w.ShowNotice(message, isConflict, noteId is { } id && w.FindEditor(id) is not null));

    /// <summary>Turns sync on or off for an open note (File > Sync This Note).</summary>
    public void SetNoteSynced(NoteEditor ed, bool synced, IWin32Window owner)
    {
        if (IsLocked)
            return;
        if (synced && !Sync.IsConfigured)
        {
            if (MessageBox.Show(owner, "This PC is not connected to a sync service yet.\n\nSet up sync now?", "Sync",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                ShowSyncDialog(owner);
            if (!Sync.IsConfigured)
                return;
        }
        SaveEditor(ed);
        Vault.SetSyncMode(ed.NoteId, synced);
        Sync.RequestSync(0);
        ForEachWindow(w => w.RefreshTabs());
    }

    public bool IsNoteSynced(Guid id) => !IsLocked && Vault.GetSyncState(id) is { Synced: true };

    public void ShowSyncDialog(IWin32Window owner)
    {
        if (IsLocked)
            return;
        SaveAll(forceVersions: false);
        using var dlg = new SyncDialog(this);
        dlg.ShowDialog(owner);
        ForEachWindow(w =>
        {
            w.UpdateSyncStatus();
            w.RefreshTabs();
        });
    }

    /// <summary>Opens the side-by-side view for a note in conflict (or the first one waiting).</summary>
    public void ReviewConflict(IWin32Window owner, Guid? noteId = null)
    {
        if (IsLocked)
            return;
        Guid? id = noteId ?? Sync.ConflictedNotes.FirstOrDefault();
        if (id is not { } nid || nid == Guid.Empty)
        {
            MessageBox.Show(owner, "There are no sync conflicts to review.", "Sync", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        foreach (EditorForm w in _windows)
            if (w.FindEditor(nid) is { } open)
                SaveEditor(open);
        SyncConflict? conflict = Vault.GetConflict(nid);
        if (conflict is null)
            return;

        using var dlg = new ConflictDialog(conflict);
        if (dlg.ShowDialog(owner) != DialogResult.OK || IsLocked)
            return;
        Sync.ResolveConflict(nid, dlg.ResultTitle, dlg.ResultBody);

        if (Vault.GetNote(nid) is { } note)
        {
            foreach (EditorForm w in _windows)
            {
                if (w.FindEditor(nid) is not { } ed)
                    continue;
                ed.ApplyExternalChange(note);
                w.RefreshTabs();
            }
        }
        ForEachWindow(w => w.UpdateSyncStatus());

        // More waiting? Offer the next one.
        if (Sync.ConflictedNotes.Count > 0
            && MessageBox.Show(owner, "Another note needs the same decision. Review it now?", "Sync",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            ReviewConflict(owner);
    }
}
