namespace VailITNotes.UI;

/// <summary>
/// Covers a whole editor window while the app is locked and asks for the password.
/// Unlocking from any window unlocks every window.
/// </summary>
internal sealed class LockOverlay : Panel
{
    private readonly NotesApp _app;
    private readonly TableLayoutPanel _card = new();
    private readonly Label _title = new();
    private readonly Label _message = new();
    private readonly TextBox _password = new();
    private readonly Button _unlock = new();
    private readonly Label _error = new();
    private int _failures;
    private bool _busy;

    public LockOverlay(NotesApp app)
    {
        _app = app;

        _title.Text = "VailITNotes is locked";
        _title.AutoSize = true;
        _title.Font = new Font("Segoe UI", 14f, FontStyle.Regular);
        _title.Margin = new Padding(0, 0, 0, 6);

        _message.Text = "Your notes are hidden. Enter your password to show them again.";
        _message.AutoSize = true;
        _message.MaximumSize = new Size(360, 0);
        _message.Margin = new Padding(0, 0, 0, 14);

        _password.UseSystemPasswordChar = true;
        _password.Width = 260;
        _password.Margin = new Padding(0, 0, 8, 0);
        _password.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = UnlockAsync();
            }
        };

        _unlock.Text = "Unlock";
        _unlock.AutoSize = true;
        _unlock.Click += (_, _) => _ = UnlockAsync();

        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(_password);
        row.Controls.Add(_unlock);

        _error.AutoSize = true;
        _error.Tag = "warning";
        _error.Margin = new Padding(0, 8, 0, 0);

        _card.AutoSize = true;
        _card.ColumnCount = 1;
        _card.Padding = new Padding(28, 24, 28, 24);
        _card.Controls.Add(_title);
        _card.Controls.Add(_message);
        _card.Controls.Add(row);
        _card.Controls.Add(_error);

        Controls.Add(_card);
        Resize += (_, _) => CenterCard();
        _card.SizeChanged += (_, _) => CenterCard();
    }

    private void CenterCard() =>
        _card.Location = new Point(Math.Max(0, (Width - _card.Width) / 2), Math.Max(0, (Height - _card.Height) / 2 - 30));

    public void ApplyTheme(Theme t)
    {
        BackColor = t.Window;
        _card.BackColor = t.Window;
        t.ApplyChildren(this);
        _title.ForeColor = t.Text;
        _error.ForeColor = t.Warning;
    }

    public void Reset()
    {
        _password.Clear();
        _error.Text = "";
        _busy = false;
        _password.Enabled = true;
        _unlock.Enabled = true;
        CenterCard();
        FocusPassword();
    }

    public void FocusPassword()
    {
        if (Visible && _password.CanFocus)
            _password.Focus();
    }

    private async Task UnlockAsync()
    {
        if (_busy || _password.TextLength == 0)
            return;
        _busy = true;
        _password.Enabled = false;
        _unlock.Enabled = false;
        _error.Text = "Checking…";
        string pwd = _password.Text;
        bool ok;
        try
        {
            ok = await _app.UnlockAsync(pwd);
        }
        catch (Exception ex)
        {
            ok = false;
            _error.Text = ex.Message;
        }

        if (ok)
        {
            _failures = 0;
            Reset();
            return;
        }

        _failures++;
        // Slow down repeated guessing a little more after each wrong try.
        if (_failures >= 3)
            await Task.Delay(Math.Min(10, _failures) * 500);
        _error.Text = _failures == 1 ? "Wrong password." : $"Wrong password ({_failures} tries).";
        _password.Enabled = true;
        _unlock.Enabled = true;
        _busy = false;
        _password.SelectAll();
        _password.Focus();
    }
}
