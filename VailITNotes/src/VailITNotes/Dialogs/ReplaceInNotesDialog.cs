using VailITNotes.Core;
using VailITNotes.Core.Data;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>
/// Replaces text in the notes an advanced search found, after showing each change.
/// Every changed note keeps its old text as a history version, so the change can be undone.
/// </summary>
internal sealed class ReplaceInNotesDialog : ThemedForm
{
    private readonly NotesApp _app;
    private readonly IReadOnlyList<Guid> _ids;
    private readonly TextBox _find = new() { Dock = DockStyle.Fill };
    private readonly TextBox _with = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _regex = Check("Regular expression ($1 in \"Replace with\" puts back a group)");
    private readonly CheckBox _matchCase = Check("Match case");
    private readonly CheckBox _wholeWord = Check("Whole words");
    private readonly ListView _preview = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        CheckBoxes = true,
        HideSelection = false,
    };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, Tag = "subtle", Margin = new Padding(3, 9, 3, 3) };
    private readonly Button _showChanges = Btn("Show Changes");
    private readonly Button _apply = Btn("Replace in Ticked Notes");
    private readonly Button _cancel = Btn("Cancel");
    private List<(Guid Id, string NewBody)> _changes = [];

    public ReplaceInNotesDialog(NotesApp app, IReadOnlyList<Guid> noteIds, string find)
    {
        _app = app;
        _ids = noteIds;
        Text = $"Replace in {noteIds.Count} note{(noteIds.Count == 1 ? "" : "s")}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(860, 560);
        MinimumSize = new Size(560, 380);
        MinimizeBox = false;
        ShowIcon = false;
        CancelButton = _cancel;
        _cancel.DialogResult = DialogResult.Cancel;
        _find.Text = find;

        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.Controls.Add(Caption("Find:"), 0, 0);
        fields.Controls.Add(_find, 1, 0);
        fields.Controls.Add(Caption("Replace with:"), 0, 1);
        fields.Controls.Add(_with, 1, 1);
        var options = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        options.Controls.AddRange([_matchCase, _wholeWord, _regex, _showChanges]);

        _preview.Columns.Add("Note", 260);
        _preview.Columns.Add("Changes", 70, HorizontalAlignment.Right);
        _preview.Columns.Add("First change", 480);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 4, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        buttons.Controls.AddRange([_apply, _cancel]);
        bottom.Controls.Add(_status, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10, 8, 10, 8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(fields, 0, 0);
        layout.Controls.Add(options, 0, 1);
        layout.Controls.Add(_preview, 0, 2);
        layout.Controls.Add(bottom, 0, 3);
        Controls.Add(layout);

        _showChanges.Click += (_, _) => Preview();
        _apply.Click += (_, _) => Apply();
        foreach (Control c in new Control[] { _find, _with, _regex, _matchCase, _wholeWord })
            c.TextChanged += (_, _) => Invalidated_();
        foreach (CheckBox c in new[] { _regex, _matchCase, _wholeWord })
            c.CheckedChanged += (_, _) => Invalidated_();
        AcceptButton = _showChanges;
        _apply.Enabled = false;
        _status.Text = "Type what to find and what to put instead, then click Show Changes.";
    }

    public override bool ShowsNoteContent => true;

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) };

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };

    private static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(84, 28) };

    private SearchOptions Options => new(_matchCase.Checked, _wholeWord.Checked, _regex.Checked);

    /// <summary>The preview no longer matches the boxes: it must be shown again before replacing.</summary>
    private void Invalidated_()
    {
        if (_changes.Count == 0 && _preview.Items.Count == 0)
            return;
        _changes.Clear();
        _preview.Items.Clear();
        _apply.Enabled = false;
        AcceptButton = _showChanges;
        _status.Text = "Click Show Changes again.";
    }

    private void Preview()
    {
        if (_app.IsLocked)
            return;
        _preview.Items.Clear();
        _changes.Clear();
        if (_find.Text.Length == 0)
        {
            _status.Text = "Type what to find.";
            return;
        }
        try
        {
            _ = TextSearch.BuildRegex(_find.Text, Options);
        }
        catch (ArgumentException ex)
        {
            _status.Text = "The regular expression has a mistake: " + ex.Message;
            return;
        }

        _app.SaveAll(forceVersions: false);
        int total = 0;
        _preview.BeginUpdate();
        foreach (Guid id in _ids)
        {
            Note? note = _app.Vault.GetNote(id);
            if (note is null)
                continue;
            string replaced;
            int count;
            try
            {
                replaced = TextSearch.ReplaceAll(note.Body, _find.Text, _with.Text, Options, out count);
            }
            catch (Exception ex) when (ex is ArgumentException or System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                _status.Text = ex.Message;
                break;
            }
            if (count == 0 || replaced == note.Body)
                continue;
            _changes.Add((id, replaced));
            total += count;
            var item = new ListViewItem(note.DisplayTitle) { Checked = true, Tag = _changes.Count - 1 };
            item.SubItems.Add(count.ToString("N0"));
            item.SubItems.Add(FirstChange(note.Body, replaced));
            _preview.Items.Add(item);
        }
        _preview.EndUpdate();
        _apply.Enabled = _changes.Count > 0;
        if (_changes.Count > 0)
            AcceptButton = _apply;
        _status.Text = _changes.Count == 0
            ? "Nothing to replace in these notes."
            : $"{total:N0} change{(total == 1 ? "" : "s")} in {_changes.Count:N0} note{(_changes.Count == 1 ? "" : "s")}. Untick a note to leave it as it is.";
    }

    /// <summary>"old line  →  new line" for the first line that changes.</summary>
    private static string FirstChange(string before, string after)
    {
        string[] a = before.Split('\n');
        string[] b = after.Split('\n');
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i])
                return $"{Short(a[i])}   →   {Short(b[i])}";
        return a.Length != b.Length ? "(lines added or removed)" : "";
    }

    private static string Short(string s)
    {
        s = s.Trim();
        return s.Length <= 90 ? s : s[..88] + "…";
    }

    private void Apply()
    {
        var chosen = _preview.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => _changes[(int)i.Tag!]).ToList();
        if (chosen.Count == 0 || _app.IsLocked)
            return;
        if (MessageBox.Show(this,
                $"Replace in {chosen.Count} note{(chosen.Count == 1 ? "" : "s")}?\n\n" +
                "Each note's current text is saved in its Note History first, so you can go back to it.",
                "Replace", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        int done = _app.ReplaceInNotes(chosen);
        MessageBox.Show(this, $"Replaced in {done} note{(done == 1 ? "" : "s")}.", "Replace", MessageBoxButtons.OK, MessageBoxIcon.Information);
        DialogResult = DialogResult.OK;
        Close();
    }
}
