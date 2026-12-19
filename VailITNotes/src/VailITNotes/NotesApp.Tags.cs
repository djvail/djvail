using VailITNotes.Core;
using VailITNotes.Core.Data;
using VailITNotes.Dialogs;
using VailITNotes.UI;

namespace VailITNotes;

/// <summary>Tags, pinned and archived notes, and the advanced search window.</summary>
internal sealed partial class NotesApp
{
    private IReadOnlyDictionary<string, int>? _tagColors;
    private AdvancedSearchDialog? _search;

    /// <summary>Colours chosen for tags (cached until a colour changes).</summary>
    public IReadOnlyDictionary<string, int> TagColors => _tagColors ??= IsLocked
        ? new Dictionary<string, int>()
        : Vault.GetTagColors();

    public Color? TagColorFor(NoteProps props) =>
        IsLocked || props.Tags.Count == 0 ? null
        : NoteVault.ColorFor(props, TagColors) is { } argb ? Color.FromArgb(argb) : null;

    /// <summary>Opens the tag window for one or more notes (the open editor's note, or notes picked in a list).</summary>
    public bool EditTags(IWin32Window owner, IReadOnlyList<Guid> ids)
    {
        if (IsLocked || ids.Count == 0)
            return false;
        foreach (Guid id in ids)
            if (FindOpenEditor(id) is { } open)
                SaveEditor(open);
        var current = ids.Select(id => (Id: id, Props: Vault.GetProps(id))).ToList();
        string what = ids.Count == 1
            ? $"\"{Vault.GetNote(ids[0])?.DisplayTitle ?? NoteTitles.Untitled}\""
            : $"{ids.Count} notes";
        using var dlg = new TagsDialog(what, current.Select(c => c.Props).ToList(), Vault.ListTags());
        if (dlg.ShowDialog(owner) != DialogResult.OK || IsLocked)
            return false;
        foreach ((Guid id, NoteProps props) in current)
            Vault.SetProps(id, dlg.Apply(props));
        PropsChanged(ids);
        return true;
    }

    public void SetPinned(IReadOnlyList<Guid> ids, bool pinned)
    {
        if (IsLocked)
            return;
        foreach (Guid id in ids)
            Vault.SetProps(id, Vault.GetProps(id).WithPinned(pinned));
        PropsChanged(ids);
    }

    public void SetArchived(IReadOnlyList<Guid> ids, bool archived)
    {
        if (IsLocked)
            return;
        foreach (Guid id in ids)
            Vault.SetProps(id, Vault.GetProps(id).WithArchived(archived));
        PropsChanged(ids);
    }

    /// <summary>Renames a tag on every note (an empty name removes it). Asks first when many notes change.</summary>
    public void RenameTag(string oldTag, string newTag)
    {
        if (IsLocked)
            return;
        SaveAll(forceVersions: false);
        IReadOnlyList<Guid> changed = Vault.RenameTag(oldTag, newTag);
        _tagColors = null;
        PropsChanged(changed);
    }

    public void SetTagColor(string tag, Color? color)
    {
        if (IsLocked)
            return;
        Vault.SetTagColor(tag, color?.ToArgb());
        _tagColors = null;
        foreach (EditorForm w in _windows)
        {
            foreach (NoteEditor ed in w.Editors)
                ed.TagColor = TagColorFor(ed.Props);
            w.RefreshTabs();
        }
    }

    /// <summary>Updates open editors after tags or flags changed, and sends the change to the sync service.</summary>
    public void PropsChanged(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        foreach (EditorForm w in _windows)
        {
            foreach (NoteEditor ed in w.Editors)
            {
                if (!set.Contains(ed.NoteId) || ed.IsUnloaded)
                    continue;
                ed.Props = Vault.GetProps(ed.NoteId);
                ed.TagColor = TagColorFor(ed.Props);
            }
            w.RefreshTabs();
        }
        if (set.Count > 0)
            Sync.RequestSync();
    }

    public NoteEditor? FindOpenEditor(Guid id)
    {
        foreach (EditorForm w in _windows)
            if (w.FindEditor(id) is { } ed)
                return ed;
        return null;
    }

    // ---------------------------------------------------------------- advanced search

    /// <summary>Opens the advanced search window (one for the whole app; it stays open while you work).</summary>
    public void ShowAdvancedSearch(EditorForm owner, string? query = null)
    {
        if (IsLocked)
            return;
        SaveAll(forceVersions: false);
        if (_search is null || _search.IsDisposed)
        {
            _search = new AdvancedSearchDialog(this);
            _search.FormClosed += (_, _) => _search = null;
        }
        _search.Target = owner;
        if (!_search.Visible)
            _search.Show(owner);
        _search.Activate();
        _search.Start(query);
    }

    /// <summary>
    /// Replaces text in many notes. Each changed note keeps its old text as a history version first,
    /// so the change can be undone from Note History.
    /// </summary>
    public int ReplaceInNotes(IReadOnlyList<(Guid Id, string NewBody)> changes)
    {
        if (IsLocked)
            return 0;
        int done = 0;
        foreach ((Guid id, string newBody) in changes)
        {
            NoteEditor? open = FindOpenEditor(id);
            if (open is not null)
                SaveEditor(open);
            Note? note = Vault.GetNote(id);
            if (note is null || note.Body == newBody)
                continue;
            Vault.AddVersion(id, note.Title, note.Body, Settings.MaxVersionsPerNote);
            DateTime modified = Vault.UpdateNote(id, note.Title, newBody);
            done++;
            foreach (EditorForm w in _windows)
            {
                if (w.FindEditor(id) is not { } ed)
                    continue;
                ed.ApplyExternalChange(note with { Body = newBody, ModifiedUtc = modified });
                ed.LastVersionHash = NoteEditor.Hash(newBody);
                ed.LastVersionUtc = DateTime.UtcNow;
                w.RefreshTabs();
            }
        }
        if (done > 0)
            Sync.RequestSync();
        return done;
    }
}
