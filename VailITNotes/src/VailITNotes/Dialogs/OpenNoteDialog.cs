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
    private readonly Button _advanced = new() { Text = "Advanced Search…", AutoSize = true, MinimumSize = new Size(84, 28) };
    private readonly TreeView _tagTree = new()
    {
        Dock = DockStyle.Left,
        Width = 210,
        HideSelection = false,
        FullRowSelect = true,
        ShowLines = false,
        BorderStyle = BorderStyle.FixedSingle,
        ItemHeight = 22,
    };
    private readonly ContextMenuStrip _listMenu = new();
    private readonly ContextMenuStrip _tagMenu = new();
    private List<NoteInfo> _all = [];
    private string _filter = "all"; // all, pinned, untagged, archived, or "tag:" + name
    private Font? _boldFont;
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 250 };
    private List<NoteInfo> _results = [];
    private int _sortColumn = 3;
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

        _list.Columns.Add("Title", 280);
        _list.Columns.Add("Tags", 150);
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
        listPanel.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 8 });
        listPanel.Controls.Add(_tagTree);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(10, 6, 10, 10) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([_advanced, _delete, _openNew, _open, _cancel]);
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
            _sortDescending = e.Column == _sortColumn ? !_sortDescending : e.Column > 1;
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
        _advanced.Click += (_, _) =>
        {
            AdvancedRequested = true;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _tagTree.AfterSelect += (_, e) =>
        {
            _filter = e.Node?.Tag as string ?? "all";
            Filter();
        };
        _tagTree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
            {
                if (e.Node is null)
                    return;
                _tagTree.SelectedNode = e.Node;
                if (e.Node.Tag is string f && f.StartsWith("tag:", StringComparison.Ordinal))
                    _tagMenu.Show(_tagTree, e.Location);
            }
        };
        BuildMenus();
    }

    /// <summary>The user clicked Advanced Search (the caller opens it with <see cref="SearchText"/>).</summary>
    public bool AdvancedRequested { get; private set; }

    public string SearchText => _search.Text.Trim();

    public override void ApplyTheme()
    {
        base.ApplyTheme();
        _tagTree.BackColor = Theme.Current.Input;
        _tagTree.ForeColor = Theme.Current.Text;
        _tagTree.LineColor = Theme.Current.Border;
        var renderer = new ThemedToolStripRenderer(Theme.Current);
        _listMenu.Renderer = renderer;
        _tagMenu.Renderer = renderer;
        if (_tagTree.IsHandleCreated)
            Native.UseDarkControlTheme(_tagTree.Handle, Theme.Current.IsDark);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _debounce.Dispose();
            _boldFont?.Dispose();
            _listMenu.Dispose();
            _tagMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---------------------------------------------------------------- menus

    private List<Guid> SelectedNoteIds => _list.SelectedItems.Cast<ListViewItem>().Select(i => (Guid)i.Tag!).ToList();

    private void BuildMenus()
    {
        var tags = new ToolStripMenuItem("Tags…");
        tags.Click += (_, _) =>
        {
            if (_app.EditTags(this, SelectedNoteIds))
                Refresh_();
        };
        var pin = new ToolStripMenuItem("Pin");
        pin.Click += (_, _) => { ToggleFlag(pinned: true); };
        var archive = new ToolStripMenuItem("Archive");
        archive.Click += (_, _) => { ToggleFlag(pinned: false); };
        var delete = new ToolStripMenuItem("Delete…");
        delete.Click += (_, _) => DeleteSelected();
        _listMenu.Items.AddRange([tags, pin, archive, new ToolStripSeparator(), delete]);
        _listMenu.Opening += (_, e) =>
        {
            var sel = SelectedInfos();
            if (sel.Count == 0)
            {
                e.Cancel = true;
                return;
            }
            pin.Text = sel.All(n => n.Props.Pinned) ? "Unpin" : "Pin";
            archive.Text = sel.All(n => n.Props.Archived) ? "Unarchive" : "Archive";
        };
        _list.ContextMenuStrip = _listMenu;

        var rename = new ToolStripMenuItem("Rename Tag…");
        rename.Click += (_, _) => RenameSelectedTag();
        var color = new ToolStripMenuItem("Tag Colour…");
        color.Click += (_, _) => PickTagColor();
        var noColor = new ToolStripMenuItem("No Colour");
        noColor.Click += (_, _) =>
        {
            if (SelectedTag() is { } t)
            {
                _app.SetTagColor(t, null);
                Refresh_();
            }
        };
        var remove = new ToolStripMenuItem("Remove Tag from All Notes…");
        remove.Click += (_, _) => RemoveSelectedTag();
        _tagMenu.Items.AddRange([rename, color, noColor, new ToolStripSeparator(), remove]);
    }

    private List<NoteInfo> SelectedInfos()
    {
        var ids = SelectedNoteIds.ToHashSet();
        return _results.Where(n => ids.Contains(n.Id)).ToList();
    }

    private void ToggleFlag(bool pinned)
    {
        var sel = SelectedInfos();
        if (sel.Count == 0)
            return;
        var ids = sel.Select(n => n.Id).ToList();
        if (pinned)
            _app.SetPinned(ids, !sel.All(n => n.Props.Pinned));
        else
            _app.SetArchived(ids, !sel.All(n => n.Props.Archived));
        Refresh_();
    }

    private string? SelectedTag() =>
        _tagTree.SelectedNode?.Tag is string f && f.StartsWith("tag:", StringComparison.Ordinal) ? f[4..] : null;

    private void RenameSelectedTag()
    {
        if (SelectedTag() is not { } tag)
            return;
        using var dlg = new InputDialog("Rename tag", "New name:", tag,
            "Notes with this tag (and the tags inside it) get the new name. Use / to move it inside another tag.")
        {
            Validator = v => NoteProps.NormalizeTag(v).Length == 0 ? "Enter a name." : null,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK || _app.IsLocked)
            return;
        string newTag = NoteProps.NormalizeTag(dlg.Value);
        _app.RenameTag(tag, newTag);
        _filter = "tag:" + newTag;
        Refresh_();
    }

    private void RemoveSelectedTag()
    {
        if (SelectedTag() is not { } tag)
            return;
        int count = _all.Count(n => n.Props.HasTag(tag));
        if (MessageBox.Show(this, $"Remove the tag \"{tag}\" (and the tags inside it) from {count} note{(count == 1 ? "" : "s")}?\n\nThe notes themselves are not deleted.",
                "Remove tag", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _app.RenameTag(tag, "");
        _filter = "all";
        Refresh_();
    }

    private void PickTagColor()
    {
        if (SelectedTag() is not { } tag)
            return;
        using var dlg = new ColorDialog { FullOpen = true, AnyColor = true };
        if (_app.TagColors.TryGetValue(tag, out int argb))
            dlg.Color = Color.FromArgb(argb);
        if (dlg.ShowDialog(this) == DialogResult.OK && !_app.IsLocked)
        {
            _app.SetTagColor(tag, dlg.Color);
            Refresh_();
        }
    }

    // ---------------------------------------------------------------- tag panel

    private void FillTagTree()
    {
        IReadOnlyDictionary<string, int> colors = _app.TagColors;
        var live = _all.Where(n => !n.Props.Archived).ToList();
        _tagTree.BeginUpdate();
        _tagTree.Nodes.Clear();
        TreeNode Add(TreeNodeCollection parent, string text, string tag)
        {
            var node = new TreeNode(text) { Tag = tag };
            parent.Add(node);
            return node;
        }
        Add(_tagTree.Nodes, $"All notes ({live.Count})", "all");
        Add(_tagTree.Nodes, $"Pinned ({live.Count(n => n.Props.Pinned)})", "pinned");
        Add(_tagTree.Nodes, $"Untagged ({live.Count(n => n.Props.Tags.Count == 0)})", "untagged");
        Add(_tagTree.Nodes, $"Archived ({_all.Count(n => n.Props.Archived)})", "archived");

        // Every tag and every parent of a nested tag ("work/acme" also shows "work").
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NoteInfo n in _all)
            foreach (string t in n.Props.Tags)
            {
                string[] parts = t.Split('/');
                for (int i = 1; i <= parts.Length; i++)
                    names.Add(string.Join('/', parts.Take(i)));
            }
        if (names.Count > 0)
        {
            TreeNode root = Add(_tagTree.Nodes, "Tags", "all");
            root.NodeFont = _boldFont ??= new Font(Font, FontStyle.Bold);
            var byName = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                int slash = name.LastIndexOf('/');
                TreeNodeCollection parent = slash < 0 ? root.Nodes : byName[name[..slash]].Nodes;
                int count = live.Count(n => n.Props.HasTag(name));
                TreeNode node = Add(parent, $"{(slash < 0 ? name : name[(slash + 1)..])} ({count})", "tag:" + name);
                if (colors.TryGetValue(name, out int argb))
                    node.ForeColor = Color.FromArgb(argb);
                byName[name] = node;
            }
            root.Expand();
        }
        TreeNode? select = FindNode(_tagTree.Nodes, _filter) ?? _tagTree.Nodes[0];
        _tagTree.SelectedNode = select;
        select.EnsureVisible();
        _tagTree.EndUpdate();
    }

    private static TreeNode? FindNode(TreeNodeCollection nodes, string tag)
    {
        foreach (TreeNode n in nodes)
        {
            if (n.Tag as string == tag && n.Text != "Tags")
                return n;
            if (FindNode(n.Nodes, tag) is { } found)
                return found;
        }
        return null;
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
        _all = notes.ToList();
        FillTagTree(); // selecting the node runs Filter()
        Filter();
    }

    /// <summary>Applies the tag panel's choice to the notes found.</summary>
    private void Filter()
    {
        string f = _filter;
        _results = _all.Where(n => f switch
        {
            "archived" => n.Props.Archived,
            "pinned" => n.Props.Pinned && !n.Props.Archived,
            "untagged" => n.Props.Tags.Count == 0 && !n.Props.Archived,
            _ when f.StartsWith("tag:", StringComparison.Ordinal) => n.Props.HasTag(f[4..]) && !n.Props.Archived,
            _ => !n.Props.Archived,
        }).ToList();
        Fill();
    }

    private void Fill()
    {
        IEnumerable<NoteInfo> sorted = _sortColumn switch
        {
            0 => _results.OrderBy(n => n.DisplayTitle, StringComparer.CurrentCultureIgnoreCase),
            1 => _results.OrderBy(n => NoteProps.FormatTagList(n.Props.Tags), StringComparer.CurrentCultureIgnoreCase),
            2 => _results.OrderBy(n => n.CreatedUtc),
            4 => _results.OrderBy(n => n.Length),
            5 => _results.OrderBy(n => _app.IsNoteSynced(n.Id)),
            _ => _results.OrderBy(n => n.ModifiedUtc),
        };
        if (_sortDescending)
            sorted = sorted.Reverse();
        // Pinned notes always come first.
        sorted = sorted.OrderByDescending(n => n.Props.Pinned);
        IReadOnlyDictionary<string, int> colors = _app.TagColors;

        IReadOnlyDictionary<Guid, NoteSyncState> sync = _app.Vault.GetSyncStates();
        var selected = new HashSet<Guid>(_list.SelectedItems.Cast<ListViewItem>().Select(i => (Guid)i.Tag!));
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (NoteInfo n in sorted)
        {
            var item = new ListViewItem((n.Props.Pinned ? "📌 " : "") + n.DisplayTitle) { Tag = n.Id, UseItemStyleForSubItems = false };
            if (n.Props.Pinned)
                item.Font = _boldFont ??= new Font(Font, FontStyle.Bold);
            if (n.Props.Archived)
                item.ForeColor = Theme.Current.SubtleText;
            ListViewItem.ListViewSubItem tagsCell = item.SubItems.Add(NoteProps.FormatTagList(n.Props.Tags));
            if (NoteVault.ColorFor(n.Props, colors) is { } argb)
                tagsCell.ForeColor = Color.FromArgb(argb);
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
        _countLabel.Text = (_results.Count == 1 ? "1 note" : $"{_results.Count:N0} notes")
            + (_filter != "archived" && _all.Count(n => n.Props.Archived) is int hidden and > 0 ? $"  ({hidden:N0} archived not shown)" : "");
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
}
