using VailITNotes.Core.Data;

namespace VailITNotes.Dialogs;

/// <summary>Create a password (first run), unlock at start-up, or change the password.</summary>
internal sealed class PasswordDialog : DialogBase
{
    public const int MinimumLength = 8;

    private enum Mode { Create, Unlock, Change }

    private readonly NoteVault _vault;
    private readonly Mode _mode;
    private readonly TextBox _current = NewBox();
    private readonly TextBox _new = NewBox();
    private readonly TextBox _confirm = NewBox();
    private readonly CheckBox _show = new() { Text = "Show password", AutoSize = true };
    private readonly Label _error = new() { AutoSize = true, Tag = "warning", MaximumSize = new Size(360, 0) };
    private int _failures;

    private PasswordDialog(NoteVault vault, Mode mode, string title) : base(title)
    {
        _vault = vault;
        _mode = mode;
        OkButton.Text = mode switch
        {
            Mode.Create => "Create",
            Mode.Unlock => "Unlock",
            _ => "Change",
        };

        switch (mode)
        {
            case Mode.Create:
                Body.Controls.Add(Caption("Welcome to VailITNotes"));
                Body.Controls.Add(Hint(
                    "Choose a password. All of your notes are encrypted with it.\n\n" +
                    "Important: the password is not stored anywhere and cannot be reset. " +
                    "If you forget it, your notes cannot be recovered."));
                AddField("Password:", _new);
                AddField("Confirm password:", _confirm);
                break;
            case Mode.Unlock:
                Body.Controls.Add(Hint("Enter your password to open your notes."));
                AddField("Password:", _current);
                break;
            case Mode.Change:
                AddField("Current password:", _current);
                AddField("New password:", _new);
                AddField("Confirm new password:", _confirm);
                break;
        }
        _show.CheckedChanged += (_, _) =>
        {
            foreach (TextBox tb in new[] { _current, _new, _confirm })
                tb.UseSystemPasswordChar = !_show.Checked;
        };
        Body.Controls.Add(_show);
        Body.Controls.Add(_error);
    }

    public static PasswordDialog ForCreate(NoteVault vault) =>
        new(vault, Mode.Create, "VailITNotes - Create password") { ShowInTaskbar = true, StartPosition = FormStartPosition.CenterScreen };

    public static PasswordDialog ForUnlock(NoteVault vault) =>
        new(vault, Mode.Unlock, "VailITNotes - Unlock") { ShowInTaskbar = true, StartPosition = FormStartPosition.CenterScreen };

    public static PasswordDialog ForChange(NoteVault vault) => new(vault, Mode.Change, "Change password");

    private static TextBox NewBox() => new() { UseSystemPasswordChar = true, Width = 320, Margin = new Padding(3, 3, 3, 6) };

    private void AddField(string caption, TextBox box)
    {
        Body.Controls.Add(Caption(caption));
        Body.Controls.Add(box);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        (_mode == Mode.Create ? _new : _current).Focus();
        Activate();
    }

    protected override async void OnOk()
    {
        _error.Text = "";
        if (_mode != Mode.Unlock)
        {
            if (_new.TextLength < MinimumLength)
            {
                _error.Text = $"Use at least {MinimumLength} characters. A short phrase is easy to remember and hard to guess.";
                _new.Focus();
                return;
            }
            if (_new.Text != _confirm.Text)
            {
                _error.Text = "The passwords do not match.";
                _confirm.SelectAll();
                _confirm.Focus();
                return;
            }
        }
        else if (_current.TextLength == 0)
        {
            return;
        }

        string current = _current.Text;
        string next = _new.Text;
        SetBusy(true);
        bool ok;
        try
        {
            ok = _mode switch
            {
                Mode.Create => await Task.Run(() => { _vault.Initialize(next); return true; }),
                Mode.Unlock => await Task.Run(() => _vault.TryUnlock(current)),
                _ => await Task.Run(() => _vault.ChangePassword(current, next)),
            };
        }
        catch (Exception ex)
        {
            SetBusy(false);
            _error.Text = ex.Message;
            return;
        }

        if (ok)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        _failures++;
        if (_failures >= 3)
            await Task.Delay(Math.Min(10, _failures) * 500);
        SetBusy(false);
        _error.Text = _mode == Mode.Change ? "The current password is wrong." : "Wrong password.";
        _current.SelectAll();
        _current.Focus();
    }

    private void SetBusy(bool busy)
    {
        UseWaitCursor = busy;
        OkButton.Enabled = !busy;
        CancelButton_.Enabled = !busy;
        foreach (TextBox tb in new[] { _current, _new, _confirm })
            tb.Enabled = !busy;
        if (busy)
            _error.Text = _mode == Mode.Create ? "Setting up the vault…" : "Checking…";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Do not close half-way through a key derivation.
        if (!OkButton.Enabled && DialogResult != DialogResult.OK)
            e.Cancel = true;
        base.OnFormClosing(e);
    }
}
