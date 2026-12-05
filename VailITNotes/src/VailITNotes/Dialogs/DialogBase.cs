using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>A fixed-size dialog with a body and OK / Cancel buttons at the bottom right.</summary>
internal class DialogBase : ThemedForm
{
    protected readonly TableLayoutPanel Body = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        Padding = new Padding(14, 12, 14, 4),
    };

    protected readonly FlowLayoutPanel Buttons = new()
    {
        Dock = DockStyle.Bottom,
        FlowDirection = FlowDirection.RightToLeft,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10, 6, 10, 10),
        WrapContents = false,
    };

    protected readonly Button OkButton = new() { Text = "OK", MinimumSize = new Size(84, 28), AutoSize = true };
    protected readonly Button CancelButton_ = new() { Text = "Cancel", MinimumSize = new Size(84, 28), AutoSize = true, DialogResult = DialogResult.Cancel };

    public DialogBase(string title, bool withCancel = true)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        OkButton.Click += (_, _) => OnOk();
        if (withCancel)
            Buttons.Controls.Add(CancelButton_);
        Buttons.Controls.Add(OkButton);
        AcceptButton = OkButton;
        CancelButton = withCancel ? CancelButton_ : OkButton;

        Controls.Add(Body);
        Controls.Add(Buttons);

        // Grow the window when the content grows (for example when an error message appears).
        Body.SizeChanged += (_, _) =>
        {
            if (_loaded)
                FitClientTo(Body, Buttons);
        };
    }

    private bool _loaded;

    protected override void OnLoad(EventArgs e)
    {
        FitClientTo(Body, Buttons);
        base.OnLoad(e); // applies the theme (which can change button sizes) and centres the window
        _loaded = true;
        if (FitClientTo(Body, Buttons))
        {
            if (StartPosition == FormStartPosition.CenterParent && Owner is not null)
                CenterToParent();
            else
                CenterToScreen();
        }
    }

    /// <summary>Validate and close with OK. Override to add checks.</summary>
    protected virtual void OnOk()
    {
        DialogResult = DialogResult.OK;
        Close();
    }

    protected static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(3, 6, 3, 3),
    };
}
