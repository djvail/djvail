using VailITNotes.Core.Data;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>Lists a note's saved versions; preview, copy, delete or restore any of them.</summary>
internal sealed class HistoryDialog : ThemedForm
{
    private readonly NotesApp _app;
    private readonly NoteEditor _editor;
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
    };
    private readonly TextBox _preview = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
    };
    private readonly Button _restore = new() { Text = "Restore This Version", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _copy = new() { Text = "Copy Text", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _delete = new() { Text = "Delete Version", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _close = new() { Text = "Close", AutoSize = true, MinimumSize = new Size(84, 28), DialogResult = DialogResult.Cancel };
    private readonly Label _info = new() { AutoSize = true, Tag = "subtle", Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
    private IReadOnlyList<NoteVersionInfo> _versions = [];

    public HistoryDialog(NotesApp app, NoteEditor editor)
    {
        _app = app;
        _editor = editor;
        Text = $"History - {editor.DisplayTitle}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(900, 560);
        MinimumSize = new Size(600, 360);
        MinimizeBox = false;
        ShowIcon = false;

        _list.Columns.Add("Saved", 150);
        _list.Columns.Add("Title", 140);
        _list.Columns.Add("Size", 70, HorizontalAlignment.Right);
        try
        {
            _preview.Font = new Font(app.Settings.FontName, Math.Min(app.Settings.FontSize, 11f));
        }
        catch (ArgumentException)
        {
        }

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Padding = new Padding(10, 10, 4, 0);
        split.Panel2.Padding = new Padding(4, 10, 10, 0);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_preview);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(10, 6, 10, 10) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([_delete, _copy, _restore, _close]);
        bottom.Controls.Add(_info, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        Controls.Add(split);
        // Set once the window has its real size (setting it earlier can throw).
        Load += (_, _) => split.SplitterDistance = Math.Min(LogicalToDeviceUnits(330), Math.Max(50, split.Width - 150));
        Controls.Add(bottom);
        CancelButton = _close;

        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _restore.Click += (_, _) => Restore();
        _copy.Click += (_, _) =>
        {
            if (_preview.TextLength > 0)
                Clipboard.SetText(_preview.Text.Replace("\n", "\r\n"));
        };
        _delete.Click += (_, _) => DeleteSelected();
        Load_();
    }

    public override bool ShowsNoteContent => true;

    private NoteVersionInfo? Selected =>
        _list.SelectedIndices.Count > 0 ? _versions[_list.SelectedIndices[0]] : null;

    private void Load_()
    {
        _versions = _app.Vault.ListVersions(_editor.NoteId);
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (NoteVersionInfo v in _versions)
        {
            var item = new ListViewItem(v.CreatedUtc.ToLocalTime().ToString("g"));
            item.SubItems.Add(string.IsNullOrWhiteSpace(v.Title) ? "(from first line)" : v.Title);
            item.SubItems.Add(v.Length.ToString("N0"));
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        _info.Text = _versions.Count == 1 ? "1 saved version" : $"{_versions.Count:N0} saved versions";
        if (_list.Items.Count > 0)
            _list.Items[0].Selected = true;
        ShowSelected();
    }

    private void ShowSelected()
    {
        NoteVersionInfo? v = Selected;
        _restore.Enabled = _copy.Enabled = _delete.Enabled = v is not null;
        _preview.Text = v is null || _app.IsLocked ? "" : (_app.Vault.GetVersionBody(v) ?? "").Replace("\n", "\r\n");
    }

    private void Restore()
    {
        NoteVersionInfo? v = Selected;
        if (v is null || _app.IsLocked)
            return;
        string? body = _app.Vault.GetVersionBody(v);
        if (body is null)
            return;
        // Keep what is there now as a version too, so the restore can itself be undone.
        _app.SaveEditor(_editor, forceVersion: true);
        _editor.ReplaceAllText(body);
        _app.SaveEditor(_editor, forceVersion: true);
        DialogResult = DialogResult.OK;
        Close();
    }

    private void DeleteSelected()
    {
        NoteVersionInfo? v = Selected;
        if (v is null || _app.IsLocked)
            return;
        if (MessageBox.Show(this, $"Delete the version saved {v.CreatedUtc.ToLocalTime():g}?", "Delete version",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _app.Vault.DeleteVersion(v);
        Load_();
    }
}
