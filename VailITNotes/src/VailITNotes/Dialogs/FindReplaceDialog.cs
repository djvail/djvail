using VailITNotes.Core;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>Find and replace in the active note of one editor window. Stays open while you edit.</summary>
internal sealed class FindReplaceDialog : ThemedForm
{
    private readonly EditorForm _owner;
    private readonly TableLayoutPanel _grid = new() { AutoSize = true, ColumnCount = 3, Padding = new Padding(10), Dock = DockStyle.Fill };
    private readonly TextBox _find = new() { Width = 300 };
    private readonly TextBox _replace = new() { Width = 300 };
    private readonly Label _replaceLabel = new() { Text = "Replace with:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
    private readonly CheckBox _matchCase = new() { Text = "Match case", AutoSize = true };
    private readonly CheckBox _wholeWord = new() { Text = "Whole word", AutoSize = true };
    private readonly CheckBox _regex = new() { Text = "Regular expression", AutoSize = true };
    private readonly CheckBox _wrap = new() { Text = "Wrap around", AutoSize = true, Checked = true };
    private readonly Button _next = Btn("Find Next");
    private readonly Button _prev = Btn("Find Previous");
    private readonly Button _replaceOne = Btn("Replace");
    private readonly Button _replaceAll = Btn("Replace All");
    private readonly Button _close = Btn("Close");
    private readonly Label _status = new() { AutoSize = true, Tag = "subtle", Margin = new Padding(3, 8, 3, 3) };

    public FindReplaceDialog(EditorForm owner)
    {
        _owner = owner;
        Text = "Find";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;

        var grid = _grid;
        grid.Controls.Add(new Label { Text = "Find what:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, 0, 0);
        grid.Controls.Add(_find, 1, 0);
        grid.Controls.Add(_replaceLabel, 0, 1);
        grid.Controls.Add(_replace, 1, 1);

        var options = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(0, 6, 0, 0) };
        options.Controls.AddRange([_matchCase, _wholeWord, _regex, _wrap]);
        grid.Controls.Add(options, 1, 2);
        grid.Controls.Add(_status, 1, 3);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(8, 0, 0, 0) };
        buttons.Controls.AddRange([_next, _prev, _replaceOne, _replaceAll, _close]);
        grid.Controls.Add(buttons, 2, 0);
        grid.SetRowSpan(buttons, 4);
        Controls.Add(grid);

        AcceptButton = _next;
        _next.Click += (_, _) => FindNext(backward: false);
        _prev.Click += (_, _) => FindNext(backward: true);
        _replaceOne.Click += (_, _) => ReplaceOne();
        _replaceAll.Click += (_, _) => ReplaceAll();
        _close.Click += (_, _) => Hide();
        _find.TextChanged += (_, _) => _status.Text = "";
    }

    public override bool ShowsNoteContent => false;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitClientTo(_grid);
    }

    public string SearchText => _find.Text;

    private static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(110, 26), Margin = new Padding(3, 2, 3, 2) };

    private SearchOptions Options => new(_matchCase.Checked, _wholeWord.Checked, _regex.Checked, _wrap.Checked);

    public void ShowFor(bool replace, string selectedText)
    {
        Text = replace ? "Replace" : "Find";
        _replaceLabel.Visible = replace;
        _replace.Visible = replace;
        _replaceOne.Visible = replace;
        _replaceAll.Visible = replace;
        if (!string.IsNullOrEmpty(selectedText) && !selectedText.Contains('\n') && selectedText.Length < 200)
            _find.Text = selectedText;
        FitClientTo(_grid);
        if (!Visible)
        {
            Show(_owner);
            // Top-right corner of the editor window.
            Location = new Point(Math.Max(_owner.Left, _owner.Right - Width - 40), _owner.Top + 90);
        }
        Activate();
        _find.SelectAll();
        _find.Focus();
        _status.Text = "";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                Hide();
                return true;
            case Keys.F3:
                FindNext(false);
                return true;
            case Keys.Shift | Keys.F3:
                FindNext(true);
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Keep the options for next time: just hide.
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    public bool FindNext(bool backward)
    {
        NoteEditor? ed = _owner.ActiveEditor;
        if (ed is null || _find.TextLength == 0 || ed.IsUnloaded)
            return false;
        RichTextBox box = ed.Box;
        int start = backward ? box.SelectionStart : box.SelectionStart + box.SelectionLength;
        TextMatch? m;
        try
        {
            m = TextSearch.Find(ed.CurrentText, _find.Text, start, Options, backward);
        }
        catch (ArgumentException ex)
        {
            _status.Text = "Invalid expression: " + ex.Message;
            return false;
        }
        if (m is null)
        {
            _status.Text = "Not found.";
            System.Media.SystemSounds.Beep.Play();
            return false;
        }
        _status.Text = "";
        box.Select(m.Value.Index, m.Value.Length);
        box.ScrollToCaret();
        return true;
    }

    private void ReplaceOne()
    {
        NoteEditor? ed = _owner.ActiveEditor;
        if (ed is null || _find.TextLength == 0 || ed.IsUnloaded)
            return;
        try
        {
            string? replacement = TextSearch.ReplacementFor(ed.Box.SelectedText, _find.Text, _replace.Text, Options);
            if (replacement is not null)
                ed.Box.SelectedText = replacement;
        }
        catch (ArgumentException ex)
        {
            _status.Text = "Invalid expression: " + ex.Message;
            return;
        }
        FindNext(backward: false);
    }

    private void ReplaceAll()
    {
        NoteEditor? ed = _owner.ActiveEditor;
        if (ed is null || _find.TextLength == 0 || ed.IsUnloaded)
            return;
        try
        {
            string result = TextSearch.ReplaceAll(ed.CurrentText, _find.Text, _replace.Text,
                Options with { WrapAround = true }, out int count);
            if (count > 0)
                ed.ReplaceAllText(result); // one undo step
            _status.Text = count == 1 ? "Replaced 1 match." : $"Replaced {count:N0} matches.";
        }
        catch (ArgumentException ex)
        {
            _status.Text = "Invalid expression: " + ex.Message;
        }
    }
}
