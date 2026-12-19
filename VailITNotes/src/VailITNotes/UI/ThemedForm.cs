namespace VailITNotes.UI;

/// <summary>
/// Base for every window: Segoe UI, DPI scaling, and the current light/dark theme.
/// </summary>
internal class ThemedForm : Form
{
    public ThemedForm()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        Icon = AppIconCache.Value;
        ShowInTaskbar = false;
    }

    /// <summary>
    /// True for windows that show note text or titles. They are closed when the app locks.
    /// </summary>
    public virtual bool ShowsNoteContent => false;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle, Theme.Current.IsDark);
    }

    protected override void OnLoad(EventArgs e)
    {
        ApplyTheme();
        base.OnLoad(e);
    }

    public virtual void ApplyTheme() => Theme.Current.Apply(this);

    /// <summary>
    /// Sizes the window so the given panels (stacked top to bottom) fit exactly.
    /// Used instead of Form.AutoSize, which does not size windows with docked panels correctly.
    /// Returns true if the size changed.
    /// </summary>
    protected bool FitClientTo(params Control[] stacked)
    {
        int width = 0;
        int height = 0;
        foreach (Control c in stacked)
        {
            Size p = c.GetPreferredSize(Size.Empty);
            width = Math.Max(width, p.Width);
            height += p.Height;
        }
        var size = new Size(width, height);
        if (ClientSize == size)
            return false;
        ClientSize = size;
        return true;
    }

    /// <summary>A label with the theme's "subtle" grey colour.</summary>
    protected static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Tag = "subtle",
        MaximumSize = new Size(460, 0),
        Margin = new Padding(3, 2, 3, 8),
    };

    private static readonly Lazy<Icon?> AppIconCache = new(() =>
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            return null;
        }
    });
}
