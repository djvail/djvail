using VailITNotes.Core;
using VailITNotes.Core.Data;
using VailITNotes.Core.Search;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>
/// Edit > Advanced Search (Ctrl+Shift+F). Searches every note, decrypting each in memory only,
/// with AND / OR / NOT, phrases, wildcards, regular expressions, tags, dates and more.
/// Stays open while you work; it closes when the app locks.
/// </summary>
internal sealed class AdvancedSearchDialog : ThemedForm
{
    private readonly NotesApp _app;
    private readonly TextBox _query = new() { Dock = DockStyle.Fill, PlaceholderText = "budget AND (q3 OR q4) -draft    \"exact phrase\"    /regex/    tag:work    modified:7d" };
    private readonly Button _search = Btn("Search");
    private readonly Button _builder = Btn("Build…");
    private readonly Button _syntax = Btn("Syntax…");
    private readonly CheckBox _matchCase = Check("Match case");
    private readonly CheckBox _wholeWords = Check("Whole words");
    private readonly CheckBox _archived = Check("Include archived notes", true);
    private readonly CheckBox _history = Check("Include history versions");
    private readonly ComboBox _saved = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Margin = new Padding(3, 4, 3, 3) };
    private readonly Button _save = Btn("Save Search…");
    private readonly Button _deleteSaved = Btn("Delete");
    private readonly FlowLayoutPanel _savedRow = new() { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = true,
    };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 9, 3, 3) };
    private readonly Button _open = Btn("Open");
    private readonly Button _openNew = Btn("Open in New Window");
    private readonly Button _tags = Btn("Tags…");
    private readonly Button _replace = Btn("Replace in These Notes…");
    private readonly Button _close = Btn("Close");
    private List<SearchResult> _results = [];
    private bool _linesMode;
    private bool _loadingSaved;
    private Font? _boldFont;

    public AdvancedSearchDialog(NotesApp app)
    {
        _app = app;
        Text = "Advanced search";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(940, 640);
        MinimumSize = new Size(640, 420);
        MinimizeBox = false;
        ShowIcon = false;
        KeyPreview = true;

        var queryRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };
        queryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++)
            queryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _query.Margin = new Padding(3, 5, 3, 3);
        queryRow.Controls.Add(_query, 0, 0);
        queryRow.Controls.Add(_search, 1, 0);
        queryRow.Controls.Add(_builder, 2, 0);
        queryRow.Controls.Add(_syntax, 3, 0);

        var options = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 2) };
        options.Controls.AddRange([_matchCase, _wholeWords, _archived, _history]);

        _savedRow.Controls.AddRange([new Label { Text = "Saved searches:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, _saved, _save, _deleteSaved]);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 4, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        buttons.Controls.AddRange([_tags, _replace, _openNew, _open, _close]);
        bottom.Controls.Add(_status, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10, 8, 10, 8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(queryRow, 0, 0);
        layout.Controls.Add(options, 0, 1);
        layout.Controls.Add(_savedRow, 0, 2);
        layout.Controls.Add(_list, 0, 3);
        layout.Controls.Add(bottom, 0, 4);
        Controls.Add(layout);

        _search.Click += (_, _) => RunSearch();
        _builder.Click += (_, _) => OpenBuilder();
        _syntax.Click += (_, _) => ShowSyntax();
        _close.Click += (_, _) => Close();
        _open.Click += (_, _) => OpenSelected(newWindow: false);
        _openNew.Click += (_, _) => OpenSelected(newWindow: true);
        _tags.Click += (_, _) => TagSelected();
        _replace.Click += (_, _) => ReplaceInResults();
        _save.Click += (_, _) => SaveSearch();
        _deleteSaved.Click += (_, _) => DeleteSavedSearch();
        _saved.SelectedIndexChanged += (_, _) => LoadSavedSearch();
        _query.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                RunSearch();
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Down && _list.Items.Count > 0)
            {
                _list.Focus();
                if (_list.SelectedItems.Count == 0)
                    _list.Items[0].Selected = true;
                e.SuppressKeyPress = true;
            }
        };
        _list.DoubleClick += (_, _) => OpenSelected(newWindow: false);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                OpenSelected(newWindow: e.Shift);
                e.SuppressKeyPress = true;
            }
        };
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        foreach (CheckBox c in new[] { _matchCase, _wholeWords, _archived, _history })
            c.CheckedChanged += (_, _) =>
            {
                if (_results.Count > 0 || _query.Text.Length > 0)
                    RunSearch();
            };

        _list.OwnerDraw = true;
        _list.DrawColumnHeader += (_, e) => e.DrawDefault = true;
        _list.DrawItem += (_, e) => e.DrawDefault = false;
        _list.DrawSubItem += DrawSubItem;
    }

    /// <summary>The editor window that opened this one; notes open there.</summary>
    public EditorForm? Target { get; set; }

    public override bool ShowsNoteContent => true;

    private static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(80, 28), Margin = new Padding(3, 3, 3, 3) };

    private static CheckBox Check(string text, bool on = false) =>
        new() { Text = text, AutoSize = true, Checked = on, Margin = new Padding(3, 4, 12, 3) };

    /// <summary>Brings the window up to date with the settings and (optionally) runs a search.</summary>
    public void Start(string? query)
    {
        AppSettings s = _app.Settings;
        _history.Visible = s.SearchHistoryEnabled;
        if (!s.SearchHistoryEnabled)
            _history.Checked = false;
        _savedRow.Visible = s.SearchSavedEnabled;
        _replace.Visible = s.SearchReplaceEnabled;
        if (_linesMode != s.SearchShowMatchingLines || _list.Columns.Count == 0)
            ConfigureList(s.SearchShowMatchingLines);
        if (s.SearchSavedEnabled)
            FillSaved();
        if (!string.IsNullOrWhiteSpace(query))
        {
            _query.Text = query;
            RunSearch();
        }
        _query.Focus();
        _query.SelectAll();
        UpdateButtons();
    }

    private void ConfigureList(bool lines)
    {
        _linesMode = lines;
        _list.Items.Clear();
        _list.Groups.Clear();
        _list.Columns.Clear();
        if (lines)
        {
            _list.Columns.Add("Line", 70, HorizontalAlignment.Right);
            _list.Columns.Add("Text", 800);
            _list.ShowGroups = true;
        }
        else
        {
            _list.Columns.Add("Note", 340);
            _list.Columns.Add("Tags", 200);
            _list.Columns.Add("Modified", 140);
            _list.Columns.Add("Matches", 80, HorizontalAlignment.Right);
            _list.ShowGroups = false;
        }
    }

    // ---------------------------------------------------------------- searching

    private void RunSearch()
    {
        if (_app.IsLocked)
            return;
        NoteQuery query;
        try
        {
            query = NoteQuery.Parse(_query.Text, new QueryOptions(_matchCase.Checked, _wholeWords.Checked));
        }
        catch (QueryParseException ex)
        {
            ShowStatus(ex.Message, warning: true);
            _query.Focus();
            _query.Select(Math.Min(ex.Position, _query.TextLength), 0);
            return;
        }

        _app.SaveAll(forceVersions: false);
        UseWaitCursor = true;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            _results = NoteSearcher.Run(_app.Vault, new SearchRequest(query,
                IncludeHistory: _history.Visible && _history.Checked,
                IncludeArchived: _archived.Checked,
                MaxLinesPerNote: _linesMode ? 200 : 0)).ToList();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            UseWaitCursor = false;
        }
        Fill();
    }

    private void Fill()
    {
        IReadOnlyDictionary<string, int> colors = _app.TagColors;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Groups.Clear();
        int lineCount = 0;
        foreach (SearchResult r in _results)
        {
            SearchDocument d = r.Document;
            string name = d.DisplayTitle + (r.IsVersion ? $"   (history version, {d.ModifiedUtc.ToLocalTime():g})" : "");
            string tags = d.Props.Tags.Count > 0 ? NoteProps.FormatTagList(d.Props.Tags) : "";
            if (_linesMode)
            {
                string header = name
                    + (d.Props.Pinned ? "   ·   pinned" : "")
                    + (d.Props.Archived ? "   ·   archived" : "")
                    + (tags.Length > 0 ? "   ·   " + tags : "")
                    + $"   ·   {(r.IsVersion ? "" : d.ModifiedUtc.ToLocalTime().ToString("g") + "   ·   ")}"
                    + (r.MatchCount == 1 ? "1 match" : $"{r.MatchCount:N0} matches");
                var group = new ListViewGroup(header) { Tag = r };
                _list.Groups.Add(group);
                if (r.Lines.Count == 0)
                {
                    string why = r.TitleMatched ? "(found in the title)" : "(matches the note's tags or details)";
                    var item = new ListViewItem("", group) { Tag = new Row(r, null) };
                    item.SubItems.Add(why);
                    _list.Items.Add(item);
                }
                foreach (LineMatch line in r.Lines)
                {
                    var item = new ListViewItem(line.Line.ToString("N0"), group) { Tag = new Row(r, line) };
                    item.SubItems.Add(line.Text);
                    _list.Items.Add(item);
                    lineCount++;
                }
            }
            else
            {
                var item = new ListViewItem(name) { Tag = new Row(r, null) };
                item.SubItems.Add(tags);
                item.SubItems.Add(d.ModifiedUtc.ToLocalTime().ToString("g"));
                item.SubItems.Add(r.MatchCount.ToString("N0"));
                if (d.Props.Pinned)
                    item.Font = _boldFont ??= new Font(_list.Font, FontStyle.Bold);
                if (d.Props.Archived || r.IsVersion)
                    item.ForeColor = Theme.Current.SubtleText;
                _list.Items.Add(item);
            }
        }
        if (_list.Items.Count > 0)
            _list.Items[0].Selected = true;
        _list.EndUpdate();

        int notes = _results.Select(r => r.NoteId).Distinct().Count();
        int matches = _results.Sum(r => r.MatchCount);
        ShowStatus(_results.Count == 0
            ? "No notes found."
            : $"{notes:N0} note{(notes == 1 ? "" : "s")}" +
              (_results.Count != notes ? $" ({_results.Count - _results.Count(r => !r.IsVersion):N0} history versions)" : "") +
              (matches > 0 ? $", {matches:N0} match{(matches == 1 ? "" : "es")}" : "") +
              (_linesMode && lineCount > 0 ? $" on {lineCount:N0} line{(lineCount == 1 ? "" : "s")}" : ""), warning: false);
        UpdateButtons();
    }

    private sealed record Row(SearchResult Result, LineMatch? Line);

    private void ShowStatus(string text, bool warning)
    {
        _status.Text = text;
        _status.ForeColor = warning ? Theme.Current.Warning : Theme.Current.SubtleText;
    }

    private List<Row> SelectedRows => _list.SelectedItems.Cast<ListViewItem>().Select(i => (Row)i.Tag!).ToList();

    private void UpdateButtons()
    {
        List<Row> rows = SelectedRows;
        _open.Enabled = _openNew.Enabled = rows.Count > 0;
        _tags.Enabled = rows.Any(r => !r.Result.IsVersion);
        _replace.Enabled = _results.Any(r => !r.IsVersion);
    }

    // ---------------------------------------------------------------- drawing the highlighted lines

    private void DrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item is null || e.SubItem is null)
            return;
        Theme t = Theme.Current;
        bool selected = e.Item.Selected;
        Color back = selected ? (_list.Focused ? t.Accent : t.ButtonHover) : _list.BackColor;
        Color fore = selected && _list.Focused ? Color.White : e.Item.ForeColor;
        using (var b = new SolidBrush(back))
            e.Graphics.FillRectangle(b, e.Bounds);

        Font font = e.Item.Font ?? _list.Font;
        Rectangle r = Rectangle.Inflate(e.Bounds, -4, 0);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                                      | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

        bool highlightColumn = _linesMode && e.ColumnIndex == 1 && e.Item.Tag is Row { Line: not null };
        if (!highlightColumn)
        {
            TextFormatFlags align = _list.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            Color c = _linesMode && e.ColumnIndex == 0 ? t.SubtleText : fore;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, font, r, selected && _list.Focused ? fore : c,
                flags | align | TextFormatFlags.EndEllipsis);
            return;
        }

        // The line, with each match on a coloured background.
        LineMatch line = ((Row)e.Item.Tag!).Line!;
        string text = line.Text.Replace('\t', ' ');
        Color mark = t.IsDark ? Color.FromArgb(120, 92, 20) : Color.FromArgb(255, 226, 120);
        Color markText = t.IsDark ? Color.White : Color.Black;
        using var boldFont = new Font(font, FontStyle.Bold);
        int x = r.Left;
        int pos = 0;
        e.Graphics.SetClip(r);
        foreach ((int start, int length) in line.Spans.OrderBy(s => s.Start))
        {
            if (start < pos || x > r.Right)
                continue;
            x = DrawPiece(e.Graphics, text[pos..start], font, x, r, fore, null);
            x = DrawPiece(e.Graphics, text.Substring(start, length), boldFont, x, r, markText, mark);
            pos = start + length;
        }
        if (pos < text.Length && x < r.Right)
            DrawPiece(e.Graphics, text[pos..], font, x, r, fore, null);
        e.Graphics.ResetClip();
    }

    private static int DrawPiece(Graphics g, string s, Font font, int x, Rectangle r, Color fore, Color? back)
    {
        if (s.Length == 0)
            return x;
        Size size = TextRenderer.MeasureText(g, s, font, new Size(int.MaxValue, r.Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var piece = new Rectangle(x, r.Top, size.Width, r.Height);
        if (back is { } b)
        {
            using var brush = new SolidBrush(b);
            g.FillRectangle(brush, x, r.Top + 2, size.Width, r.Height - 4);
        }
        TextRenderer.DrawText(g, s, font, piece, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        return x + size.Width;
    }

    // ---------------------------------------------------------------- acting on results

    private EditorForm TargetWindow()
    {
        if (Target is { IsDisposed: false })
            return Target;
        Target = _app.Windows.FirstOrDefault(w => !w.IsDisposed) ?? _app.CreateWindow();
        return Target;
    }

    private void OpenSelected(bool newWindow)
    {
        List<Row> rows = SelectedRows;
        if (rows.Count == 0 || _app.IsLocked)
            return;
        EditorForm target = newWindow ? _app.CreateWindow() : TargetWindow();
        if (newWindow)
            target.Show();

        // Several rows of the same note: open the note once, at the first selected match.
        foreach (Row row in rows.GroupBy(r => r.Result.NoteId).Select(g => g.First()))
        {
            (int, int)? select = null;
            if (row.Line is { } line && !row.Result.IsVersion)
            {
                (int start, int length) = line.Spans.Count > 0 ? line.Spans[0] : (0, 0);
                select = (line.Index + start, length);
            }
            _app.OpenNote(row.Result.NoteId, target, select: select);
            if (row.Result.IsVersion && target.FindEditor(row.Result.NoteId) is { } ed)
                _app.ShowHistory(target, ed);
        }
        target.Activate();
    }

    private void TagSelected()
    {
        var ids = SelectedRows.Where(r => !r.Result.IsVersion).Select(r => r.Result.NoteId).Distinct().ToList();
        if (_app.EditTags(this, ids))
            RunSearch();
    }

    private void ReplaceInResults()
    {
        var ids = _results.Where(r => !r.IsVersion).Select(r => r.NoteId).Distinct().ToList();
        if (ids.Count == 0)
            return;
        using var dlg = new ReplaceInNotesDialog(_app, ids, SuggestedFindText());
        if (dlg.ShowDialog(this) == DialogResult.OK)
            RunSearch();
    }

    /// <summary>A simple query (one word or phrase) is a good start for the Find box.</summary>
    private string SuggestedFindText()
    {
        string q = _query.Text.Trim();
        if (q.Length > 1 && q.StartsWith('"') && q.EndsWith('"') && q.IndexOf('"', 1) == q.Length - 1)
            return q[1..^1];
        return q.Any(c => char.IsWhiteSpace(c) || c is ':' or '(' or ')' or '"' or '/' or '*' or '?') || q.StartsWith('-') ? "" : q;
    }

    // ---------------------------------------------------------------- builder and help

    private void OpenBuilder()
    {
        using var dlg = new SearchBuilderDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;
        _query.Text = dlg.Query;
        RunSearch();
    }

    private void ShowSyntax() =>
        MessageBox.Show(this, SyntaxHelp, "Advanced search", MessageBoxButtons.OK, MessageBoxIcon.Information);

    public const string SyntaxHelp =
        "Words\t\tbudget plan   (both must be in the note)\n" +
        "OR, NOT, AND\tbudget OR forecast    budget NOT draft    budget -draft\n" +
        "Brackets\t\tbudget AND (q3 OR q4)\n" +
        "Exact phrase\t\"next steps\"\n" +
        "Wildcards\tinv*    te?t     (* = any characters, ? = one)\n" +
        "Regular expression\t/inv-\\d{4}/    add i (ignore case) or c (match case): /Todo/c\n" +
        "\n" +
        "Only in the title\ttitle:plan    title:\"weekly plan\"\n" +
        "Only in the text\tbody:invoice    body:/^todo/\n" +
        "Tags\t\ttag:work (also finds work/...)    tag:none    tag:*acme\n" +
        "Dates\t\tmodified:today  modified:7d  modified:>2026-06-01\n" +
        "\t\tcreated:2026    created:2026-01..2026-03\n" +
        "Kinds of notes\tis:pinned  is:archived  is:synced  is:local\n" +
        "\t\tis:conflict  is:untitled  is:tagged\n" +
        "Words close together\tnear(invoice, paid, 10)\n" +
        "\n" +
        "OR, NOT and AND must be in capitals. Text matching ignores capitals unless \"Match case\" is ticked.\n" +
        "Searches look inside every note's encrypted text; nothing is stored unencrypted to make them work.";

    // ---------------------------------------------------------------- saved searches

    private void FillSaved()
    {
        _loadingSaved = true;
        string? current = _saved.SelectedItem as string;
        _saved.Items.Clear();
        _saved.Items.Add("(choose a saved search)");
        foreach (SavedSearch s in _app.Vault.GetSavedSearches())
            _saved.Items.Add(s.Name);
        _saved.SelectedIndex = current is not null && _saved.Items.Contains(current) ? _saved.Items.IndexOf(current) : 0;
        _deleteSaved.Enabled = _saved.SelectedIndex > 0;
        _loadingSaved = false;
    }

    private void LoadSavedSearch()
    {
        _deleteSaved.Enabled = _saved.SelectedIndex > 0;
        if (_loadingSaved || _saved.SelectedIndex <= 0 || _app.IsLocked)
            return;
        string name = (string)_saved.SelectedItem!;
        if (_app.Vault.GetSavedSearches().FirstOrDefault(s => s.Name == name) is { } saved)
        {
            _query.Text = saved.Query;
            RunSearch();
        }
    }

    private void SaveSearch()
    {
        if (_query.Text.Trim().Length == 0 || _app.IsLocked)
            return;
        string suggestion = _saved.SelectedIndex > 0 ? (string)_saved.SelectedItem! : "";
        using var dlg = new InputDialog("Save search", "Name:", suggestion)
        {
            Validator = v => v.Trim().Length == 0 ? "Enter a name." : null,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK || _app.IsLocked)
            return;
        string name = dlg.Value.Trim();
        var list = _app.Vault.GetSavedSearches().Where(s => s.Name != name).ToList();
        list.Add(new SavedSearch(name, _query.Text.Trim()));
        _app.Vault.SetSavedSearches(list.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
        _loadingSaved = true;
        FillSaved();
        _saved.SelectedIndex = _saved.Items.IndexOf(name);
        _loadingSaved = false;
    }

    private void DeleteSavedSearch()
    {
        if (_saved.SelectedIndex <= 0 || _app.IsLocked)
            return;
        string name = (string)_saved.SelectedItem!;
        _app.Vault.SetSavedSearches(_app.Vault.GetSavedSearches().Where(s => s.Name != name));
        FillSaved();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _boldFont?.Dispose();
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            _query.Focus();
            _query.SelectAll();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
