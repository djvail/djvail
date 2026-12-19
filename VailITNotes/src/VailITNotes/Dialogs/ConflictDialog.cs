using VailITNotes.Core.Data;
using VailITNotes.Core.Sync;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>
/// A note was changed on this PC and on another PC in the same place. Shows both versions side by side
/// with the clashing parts highlighted, and an editable result that starts as the recommendation.
/// Changes made in different places are already combined in all three.
/// </summary>
internal sealed class ConflictDialog : ThemedForm
{
    private readonly SyncConflict _conflict;
    private readonly MergeResult _merge;
    private readonly string _recommendedTitle;
    private readonly RichTextBox _local = Viewer();
    private readonly RichTextBox _remote = Viewer();
    private readonly PlainTextBox _result = new() { Dock = DockStyle.Fill, WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false };
    private readonly TextBox _title = new() { Dock = DockStyle.Fill };
    private readonly Label _titleNote = new() { AutoSize = true, Tag = "subtle", Margin = new Padding(3, 2, 3, 6) };
    private readonly Label _position = new() { AutoSize = true, Margin = new Padding(10, 9, 3, 3) };
    private IReadOnlyList<TextRange> _localRanges = [];
    private IReadOnlyList<TextRange> _remoteRanges = [];
    private IReadOnlyList<TextRange> _resultRanges = [];
    private int _current = -1;

    public ConflictDialog(SyncConflict conflict)
    {
        _conflict = conflict;
        _merge = TextMerge.Merge(conflict.BaseBody, conflict.LocalBody, conflict.Remote.Body);
        _recommendedTitle = TextMerge.MergeTitle(conflict.BaseTitle, conflict.LocalTitle, conflict.Remote.Title, out bool titleConflict);

        Text = $"Sync conflict - {conflict.LocalTitle}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1100, 760);
        MinimumSize = new Size(760, 520);
        MinimizeBox = false;
        ShowIcon = false;

        string other = string.IsNullOrWhiteSpace(conflict.Remote.DeviceName) ? "another PC" : conflict.Remote.DeviceName;
        int n = _merge.ConflictCount;
        var intro = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(3, 0, 3, 8),
            Text = $"This note was changed on this PC and on {other} ({conflict.Remote.UpdatedUtc.ToLocalTime():g}). " +
                   "Changes in different places have been combined already. " +
                   (n == 0
                       ? "Only the title clashes."
                       : n == 1
                           ? "One part was changed differently on both, and is highlighted."
                           : $"{n} parts were changed differently on both, and are highlighted.") +
                   " The result below is the suggestion: check it, change it if you like, then Save.",
        };

        var titleRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleRow.Controls.Add(new Label { Text = "Title:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 3) }, 0, 0);
        titleRow.Controls.Add(_title, 1, 0);
        titleRow.Controls.Add(_titleNote, 1, 1);
        _title.Text = _recommendedTitle;
        _titleNote.Text = titleConflict
            ? $"The title was changed on both.   This PC: \"{conflict.LocalTitle}\"    {other}: \"{conflict.Remote.Title}\""
            : "";
        _titleNote.Visible = titleConflict;

        var sides = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        sides.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sides.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sides.Controls.Add(Heading("This PC"), 0, 0);
        sides.Controls.Add(Heading(other), 1, 0);
        sides.Controls.Add(_local, 0, 1);
        sides.Controls.Add(_remote, 1, 1);

        var resultHeader = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0), WrapContents = false };
        var prev = SmallButton("◀ Previous");
        var next = SmallButton("Next ▶");
        resultHeader.Controls.AddRange([Heading("Result (you can edit it)"), prev, next, _position]);
        prev.Click += (_, _) => GoTo(_current - 1);
        next.Click += (_, _) => GoTo(_current + 1);
        prev.Enabled = next.Enabled = n > 0;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12, 10, 12, 4) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.Controls.Add(intro, 0, 0);
        layout.Controls.Add(titleRow, 0, 1);
        layout.Controls.Add(sides, 0, 2);
        layout.Controls.Add(resultHeader, 0, 3);
        layout.Controls.Add(_result, 0, 4);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 4, 10, 10),
            WrapContents = false,
        };
        var mine = DialogButton("Use This PC's");
        var theirs = DialogButton($"Use {Shorten(other)}'s");
        var reset = DialogButton("Suggested");
        var later = DialogButton("Decide Later");
        var save = DialogButton("Save");
        later.DialogResult = DialogResult.Cancel;
        var spacer = new Label { AutoSize = false, Width = 40 };
        buttons.Controls.AddRange([mine, theirs, reset, spacer, save, later]);
        new ToolTip().SetToolTip(mine, "Use this PC's text where they clash (changes in other places are still combined).");
        new ToolTip().SetToolTip(theirs, "Use the other PC's text where they clash (changes in other places are still combined).");
        new ToolTip().SetToolTip(reset, "Go back to the suggestion.");
        new ToolTip().SetToolTip(later, "Keep this PC's version for now. The note shows a reminder until you decide.");

        mine.Click += (_, _) => FillResult(c => c.Local, conflict.LocalTitle);
        theirs.Click += (_, _) => FillResult(c => c.Remote, conflict.Remote.Title);
        reset.Click += (_, _) => FillResult(c => c.Recommended, _recommendedTitle);
        save.Click += (_, _) =>
        {
            if (_title.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Enter a title.", "Sync conflict", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _title.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        CancelButton = later;

        Controls.Add(layout);
        Controls.Add(buttons);
    }

    public override bool ShowsNoteContent => true;

    public string ResultTitle => _title.Text.Trim();

    /// <summary>The text to keep (line breaks as the editor uses them).</summary>
    public string ResultBody => _result.Text;

    private static RichTextBox Viewer() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = RichTextBoxScrollBars.Both,
        DetectUrls = false,
        Margin = new Padding(3, 0, 3, 3),
        HideSelection = false,
    };

    private static Label Heading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI Semibold", 9.5f),
        Margin = new Padding(3, 4, 3, 4),
    };

    private static Button SmallButton(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(80, 26), Margin = new Padding(10, 2, 0, 2) };

    private static Button DialogButton(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(100, 30), Margin = new Padding(3, 3, 6, 3) };

    private static string Shorten(string s) => s.Length > 24 ? s[..22] + "…" : s;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var mono = new Font("Consolas", 10f);
        _local.Font = mono;
        _remote.Font = mono;
        _result.Font = mono;

        string localText = _merge.Build(c => c.Local, out _localRanges);
        string remoteText = _merge.Build(c => c.Remote, out _remoteRanges);
        Display(_local, localText, _localRanges);
        Display(_remote, remoteText, _remoteRanges);
        FillResult(c => c.Recommended, _recommendedTitle);
        if (_resultRanges.Count == 0)
            _position.Text = "";
    }

    public override void ApplyTheme()
    {
        base.ApplyTheme();
        foreach (RichTextBox box in new[] { _local, _remote })
        {
            box.BackColor = Theme.Current.Editor;
            box.ForeColor = Theme.Current.EditorText;
        }
    }

    private static Color Highlight => Theme.Current.IsDark ? Color.FromArgb(92, 72, 18) : Color.FromArgb(255, 234, 160);

    private void FillResult(Func<ConflictChunk, IReadOnlyList<string>> pick, string title)
    {
        string text = _merge.Build(pick, out _resultRanges);
        Display(_result, text, _resultRanges);
        _title.Text = title;
        GoTo(0);
    }

    private static void Display(RichTextBox box, string text, IReadOnlyList<TextRange> ranges)
    {
        box.SuspendLayout();
        box.Text = text;
        box.SelectAll();
        box.SelectionBackColor = box.BackColor;
        foreach (TextRange r in ranges)
        {
            // An empty range (one side deleted the lines) is marked by the line break that follows it.
            int length = Math.Max(r.Length, 1);
            box.Select(Math.Min(r.Start, box.TextLength), Math.Min(length, Math.Max(0, box.TextLength - r.Start)));
            box.SelectionBackColor = Highlight;
        }
        box.Select(0, 0);
        box.ResumeLayout();
    }

    /// <summary>Scrolls all three views to clash number <paramref name="index"/>.</summary>
    private void GoTo(int index)
    {
        int count = _resultRanges.Count;
        if (count == 0)
            return;
        _current = ((index % count) + count) % count;
        Reveal(_local, _localRanges);
        Reveal(_remote, _remoteRanges);
        Reveal(_result, _resultRanges);
        _position.Text = $"{_current + 1} of {count}";
    }

    private void Reveal(RichTextBox box, IReadOnlyList<TextRange> ranges)
    {
        if (_current >= ranges.Count)
            return;
        int start = Math.Min(ranges[_current].Start, box.TextLength);
        // Put the clash near the top, with a few lines of context above it.
        int line = box.GetLineFromCharIndex(start);
        box.Select(box.GetFirstCharIndexFromLine(Math.Max(0, line - 3)), 0);
        box.ScrollToCaret();
        box.Select(start, 0);
    }
}
