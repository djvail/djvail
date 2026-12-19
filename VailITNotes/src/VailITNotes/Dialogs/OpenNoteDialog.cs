using VailITNotes.Core.Data;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>
/// Find and open notes by title, by text inside the note, or by date. Also deletes notes.
/// </summary>
internal sealed class OpenNoteDialog : ThemedForm
{
    private readonly NotesApp _app;
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Search titles…" };
    private readonly CheckBox _inBody = new() { Text = "Search note text too", AutoSize = true, Margin = new Padding(10, 5, 3, 3) };
    private readonly CheckBox _matchCase = new() { Text = "Match case", AutoSize = true, Margin = new Padding(10, 5, 3, 3) };
    private readonly ComboBox _dateField = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = true,
    };
    private readonly Label _countLabel = new() { AutoSize = true, Tag = "subtle", Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
    private readonly Button _open = new() { Text = "Open", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _openNew = new() { Text = "Open in New Window", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _delete = new() { Text = "Delete…", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, MinimumSize = new Size(84, 28), DialogResult = DialogResult.Cancel };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 250 };
    private List<NoteInfo> _results = [];
    private int _sortColumn = 2;
    private bool _sortDescending = true;

    public OpenNoteDialog(NotesApp app)
    {
        _app = app;
        Text = "Open note";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(760, 520);
        MinimumSize = new Size(560, 360);
        MinimizeBox = false;
        ShowIcon = false;

        _dateField.Items.AddRange(["Modified", "Created"]);
        _dateField.SelectedIndex = 0;
        _from.Value = DateTime.Today.AddMonths(-1);
        _to.Value = DateTime.Today;

        _list.Columns.Add("Title", 330);
        _list.Columns.Add("Created", 140);
        _list.Columns.Add("Modified", 140);
        _list.Columns.Add("Size", 80, HorizontalAlignment.Right);
        _list.Columns.Add("Sync", 80);

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(10, 10, 10, 0) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.Controls.Add(_search, 0, 0);
        searchRow.Controls.Add(_inBody, 1, 0);
        searchRow.Controls.Add(_matchCase, 2, 0);

        var dateRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 6, 10, 6), WrapContents = false };
        dateRow.Controls.Add(new Label { Text = "Date:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        dateRow.Controls.Add(_dateField);
        dateRow.Controls.Add(new Label { Text = "from", AutoSize = true, Margin = new Padding(10, 7, 3, 3) });
        dateRow.Controls.Add(_from);
        dateRow.Controls.Add(new Label { Text = "to", AutoSize = true, Margin = new Padding(10, 7, 3, 3) });
        dateRow.Controls.Add(_to);
        var today = new LinkLabel { Text = "Today", AutoSize = true, Margin = new Padding(14, 7, 3, 3) };
        today.LinkClicked += (_, _) => SetRange(DateTime.Today, DateTime.Today);
        var week = new LinkLabel { Text = "7 days", AutoSize = true, Margin = new Padding(8, 7, 3, 3) };
        week.LinkClicked += (_, _) => SetRange(DateTime.Today.AddDays(-6), DateTime.Today);
        var any = new LinkLabel { Text = "Any date", AutoSize = true, Margin = new Padding(8, 7, 3, 3) };
        any.LinkClicked += (_, _) => { _from.Checked = false; _to.Checked = false; Refresh_(); };
        dateRow.Controls.AddRange([today, week, any]);

        var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0) };
        listPanel.Controls.Add(_list);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(10, 6, 10, 10) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([_delete, _openNew, _open, _cancel]);
        bottom.Controls.Add(_countLabel, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        Controls.Add(listPanel);
        Controls.Add(dateRow);
        Controls.Add(searchRow);
        Controls.Add(bottom);
        AcceptButton = _open;
        CancelButton = _cancel;

        _search.TextChanged += (_, _) => Debounce();
        _inBody.CheckedChanged += (_, _) =>
        {
            _search.PlaceholderText = _inBody.Checked ? "Search titles and note text…" : "Search titles…";
            Refresh_();
        };
        _matchCase.CheckedChanged += (_, _) => Refresh_();
        _dateField.SelectedIndexChanged += (_, _) => Refresh_();
        _from.ValueChanged += (_, _) => Refresh_();
        _to.ValueChanged += (_, _) => Refresh_();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh_(); };
        _list.DoubleClick += (_, _) => Accept(newWindow: false);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ColumnClick += (_, e) =>
        {
            _sortDescending = e.Column == _sortColumn ? !_sortDescending : e.Column != 0;
            _sortColumn = e.Column;
            Fill();
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
                DeleteSelected();
        };
        _search.KeyDown += (_, e) =>
        {
            // Arrow keys in the search box move through the list.
            if (e.KeyCode is Keys.Down or Keys.Up && _list.Items.Count > 0)
            {
                int i = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;
                i = Math.Clamp(i + (e.KeyCode == Keys.Down ? 1 : -1), 0, _list.Items.Count - 1);
                _list.SelectedIndices.Clear();
                _list.Items[i].Selected = true;
                _list.Items[i].Focused = true;
                _list.EnsureVisible(i);
                e.Handled = true;
            }
        };
        _open.Click += (_, _) => Accept(newWindow: false);
        _openNew.Click += (_, _) => Accept(newWindow: true);
        _delete.Click += (_, _) => DeleteSelected();
    }

    public override bool ShowsNoteContent => true;

    public IReadOnlyList<Guid> SelectedIds { get; private set; } = [];
    public bool OpenInNewWindow { get; private set; }

    /// <summary>The search text, when note text was searched (to highlight it in the opened note).</summary>
    public string? HighlightText => _inBody.Checked && _search.TextLength > 0 ? _search.Text : null;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Refresh_();
        _search.Focus();
    }

    private void SetRange(DateTime from, DateTime to)
    {
        _from.Value = from;
        _to.Value = to;
        _from.Checked = true;
        _to.Checked = true;
        Refresh_();
    }

    private void Debounce()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void Refresh_()
    {
        if (_app.IsLocked)
            return;
        string q = _search.Text.Trim();
        IEnumerable<NoteInfo> notes = q.Length == 0
            ? _app.Vault.ListNotes()
            : _app.Vault.Search(q, _inBody.Checked, _matchCase.Checked);

        bool byCreated = _dateField.SelectedIndex == 1;
        if (_from.Checked)
        {
            DateTime from = _from.Value.Date;
            notes = notes.Where(n => (byCreated ? n.CreatedUtc : n.ModifiedUtc).ToLocalTime() >= from);
        }
        if (_to.Checked)
        {
            DateTime toExclusive = _to.Value.Date.AddDays(1);
            notes = notes.Where(n => (byCreated ? n.CreatedUtc : n.ModifiedUtc).ToLocalTime() < toExclusive);
        }
        _results = notes.ToList();
        Fill();
    }

    private void Fill()
    {
        IEnumerable<NoteInfo> sorted = _sortColumn switch
        {
            0 => _results.OrderBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase),
            1 => _results.OrderBy(n => n.CreatedUtc),
            3 => _results.OrderBy(n => n.Length),
            4 => _results.OrderBy(n => _app.IsNoteSynced(n.Id)),
            _ => _results.OrderBy(n => n.ModifiedUtc),
        };
        if (_sortDescending)
            sorted = sorted.Reverse();

        IReadOnlyDictionary<Guid, NoteSyncState> sync = _app.Vault.GetSyncStates();
        var selected = new HashSet<Guid>(_list.SelectedItems.Cast<ListViewItem>().Select(i => (Guid)i.Tag!));
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (NoteInfo n in sorted)
        {
            var item = new ListViewItem(n.Title) { Tag = n.Id };
            item.SubItems.Add(n.CreatedUtc.ToLocalTime().ToString("g"));
            item.SubItems.Add(n.ModifiedUtc.ToLocalTime().ToString("g"));
            item.SubItems.Add(FormatSize(n.Length));
            item.SubItems.Add(sync.TryGetValue(n.Id, out NoteSyncState? st)
                ? st.HasConflict ? "Conflict" : st.Synced ? "Synced" : "Local"
                : "Local");
            item.Selected = selected.Contains(n.Id);
            _list.Items.Add(item);
        }
        if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0)
            _list.Items[0].Selected = true;
        _list.EndUpdate();
        _countLabel.Text = _results.Count == 1 ? "1 note" : $"{_results.Count:N0} notes";
        UpdateButtons();
    }

    private static string FormatSize(int chars) =>
        chars < 1000 ? $"{chars} ch" : chars < 1_000_000 ? $"{chars / 1000.0:0.#} K" : $"{chars / 1_000_000.0:0.#} M";

    private void UpdateButtons()
    {
        bool any = _list.SelectedItems.Count > 0;
        _open.Enabled = any;
        _openNew.Enabled = any;
        _delete.Enabled = any;
    }

    private void Accept(bool newWindow)
    {
        if (_list.SelectedItems.Count == 0)
            return;
        SelectedIds = _list.SelectedItems.Cast<ListViewItem>().Select(i => (Guid)i.Tag!).ToList();
        OpenInNewWindow = newWindow;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void DeleteSelected()
    {
        var items = _list.SelectedItems.Cast<ListViewItem>().ToList();
        if (items.Count == 0)
            return;
        string what = items.Count == 1 ? $"\"{items[0].Text}\"" : $"these {items.Count} notes";
        bool anySynced = items.Any(i => _app.IsNoteSynced((Guid)i.Tag!));
        string extra = anySynced ? "\n\nSynced notes are also deleted from your other PCs (Tools > Sync can restore them for 90 days)." : "";
        if (MessageBox.Show(this, $"Delete {what} and all history?{extra}\n\nThis cannot be undone on this PC.", "Delete",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        foreach (ListViewItem item in items)
            _app.DeleteNote((Guid)item.Tag!);
        Refresh_();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _debounce.Dispose();
        base.Dispose(disposing);
    }
}
