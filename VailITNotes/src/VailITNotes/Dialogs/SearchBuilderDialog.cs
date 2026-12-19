using System.Text;

namespace VailITNotes.Dialogs;

/// <summary>Fills in an advanced search from simple boxes, for anyone who does not want to type the search language.</summary>
internal sealed class SearchBuilderDialog : DialogBase
{
    private readonly TextBox _all = Box();
    private readonly TextBox _phrase = Box();
    private readonly TextBox _any = Box();
    private readonly TextBox _none = Box();
    private readonly TextBox _regex = Box();
    private readonly ComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly TextBox _tags = Box();
    private readonly DateTimePicker _after = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 140 };
    private readonly DateTimePicker _before = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 140 };
    private readonly CheckBox _pinned = Check("Pinned notes only");
    private readonly CheckBox _synced = Check("Synced notes only");
    private readonly CheckBox _conflict = Check("Notes with a sync conflict");
    private readonly CheckBox _untitled = Check("Notes without a title");
    private readonly TableLayoutPanel _grid = new() { AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };

    public SearchBuilderDialog() : base("Build a search")
    {
        OkButton.Text = "Search";
        _scope.Items.AddRange(["Title and text", "Title only", "Text only"]);
        _scope.SelectedIndex = 0;

        Row("All of these words:", _all);
        Row("This exact phrase:", _phrase);
        Row("Any of these words:", _any);
        Row("None of these words:", _none);
        Row("Regular expression:", _regex);
        Row("Look in:", _scope);
        Row("Tags (any of, with commas):", _tags);
        Row("Modified on or after:", _after);
        Row("Modified on or before:", _before);
        Body.Controls.Add(_grid);
        Body.Controls.Add(_pinned);
        Body.Controls.Add(_synced);
        Body.Controls.Add(_conflict);
        Body.Controls.Add(_untitled);
        Body.Controls.Add(Hint("The search is written into the box, so you can see and change it, and learn the shortcuts."));
    }

    private static TextBox Box() => new() { Width = 300 };

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 2, 3, 2) };

    private void Row(string caption, Control scope)
    {
        int row = _grid.RowCount++;
        _grid.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 10, 3) }, 0, row);
        _grid.Controls.Add(scope, 1, row);
    }

    /// <summary>The search written in the search language.</summary>
    public string Query
    {
        get
        {
            string scope = _scope.SelectedIndex switch { 1 => "title:", 2 => "body:", _ => "" };
            var parts = new List<string>();
            foreach (string w in Words(_all.Text))
                parts.Add(scope + Quote(w));
            if (_phrase.Text.Trim().Length > 0)
                parts.Add(scope + "\"" + _phrase.Text.Trim().Replace("\"", "\\\"") + "\"");
            List<string> any = Words(_any.Text).Select(w => scope + Quote(w)).ToList();
            if (any.Count == 1)
                parts.Add(any[0]);
            else if (any.Count > 1)
                parts.Add("(" + string.Join(" OR ", any) + ")");
            foreach (string w in Words(_none.Text))
                parts.Add("-" + scope + Quote(w));
            if (_regex.Text.Length > 0)
                parts.Add(scope + "/" + _regex.Text.Replace("/", "\\/") + "/");
            List<string> tags = _tags.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(t => "tag:" + Quote(t)).ToList();
            if (tags.Count == 1)
                parts.Add(tags[0]);
            else if (tags.Count > 1)
                parts.Add("(" + string.Join(" OR ", tags) + ")");
            if (_after.Checked)
                parts.Add($"modified:>={_after.Value:yyyy-MM-dd}");
            if (_before.Checked)
                parts.Add($"modified:<={_before.Value:yyyy-MM-dd}");
            if (_pinned.Checked)
                parts.Add("is:pinned");
            if (_synced.Checked)
                parts.Add("is:synced");
            if (_conflict.Checked)
                parts.Add("is:conflict");
            if (_untitled.Checked)
                parts.Add("is:untitled");
            return string.Join(" ", parts);
        }
    }

    private static IEnumerable<string> Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Puts quotes round a word that would otherwise mean something special.</summary>
    private static string Quote(string w)
    {
        bool plain = w.Length > 0 && w[0] is not ('-' or '!' or '/' or '"')
                     && w is not ("AND" or "OR" or "NOT")
                     && !w.Any(c => char.IsWhiteSpace(c) || c is ':' or '(' or ')' or '"' or '*' or '?' or '|' or '&');
        if (plain)
            return w;
        var sb = new StringBuilder("\"");
        sb.Append(w.Replace("\"", "\\\""));
        return sb.Append('"').ToString();
    }
}
