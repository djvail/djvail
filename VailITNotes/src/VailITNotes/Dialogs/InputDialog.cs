namespace VailITNotes.Dialogs;

/// <summary>Asks for one line of text (a note title, a line number, ...).</summary>
internal sealed class InputDialog : DialogBase
{
    private readonly TextBox _box = new() { Width = 380, Margin = new Padding(3, 3, 3, 3) };
    private readonly Label _error = new() { AutoSize = true, Tag = "warning", Visible = false };

    public InputDialog(string title, string prompt, string initial, string? hint = null) : base(title)
    {
        Body.Controls.Add(Caption(prompt));
        Body.Controls.Add(_box);
        if (hint is not null)
            Body.Controls.Add(Hint(hint));
        Body.Controls.Add(_error);
        _box.Text = initial;
    }

    public string Value => _box.Text;

    /// <summary>Returns an error message, or null when the value is acceptable.</summary>
    public Func<string, string?>? Validator { get; init; }

    public override bool ShowsNoteContent => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.SelectAll();
        _box.Focus();
    }

    protected override void OnOk()
    {
        if (Validator?.Invoke(_box.Text) is { } error)
        {
            _error.Text = error;
            _error.Visible = true;
            _box.Focus();
            return;
        }
        base.OnOk();
    }
}
