using Microsoft.Win32;
using VailITNotes.Core;

namespace VailITNotes.UI;

/// <summary>Colours for light and dark mode, and helpers that apply them to any control tree.</summary>
internal sealed class Theme
{
    public required bool IsDark { get; init; }
    public required Color Window { get; init; }
    public required Color Text { get; init; }
    public required Color SubtleText { get; init; }
    public required Color Editor { get; init; }
    public required Color EditorText { get; init; }
    public required Color Gutter { get; init; }
    public required Color GutterText { get; init; }
    public required Color GutterCurrentText { get; init; }
    public required Color TabStrip { get; init; }
    public required Color TabActive { get; init; }
    public required Color TabInactive { get; init; }
    public required Color TabHover { get; init; }
    public required Color TabText { get; init; }
    public required Color TabInactiveText { get; init; }
    public required Color Border { get; init; }
    public required Color Accent { get; init; }
    public required Color Input { get; init; }
    public required Color Button { get; init; }
    public required Color ButtonHover { get; init; }
    public required Color Menu { get; init; }
    public required Color MenuHover { get; init; }
    public required Color StatusBar { get; init; }
    public required Color StatusText { get; init; }
    public required Color Warning { get; init; }

    public static readonly Theme Dark = new()
    {
        IsDark = true,
        Window = Color.FromArgb(32, 32, 32),
        Text = Color.FromArgb(230, 230, 230),
        SubtleText = Color.FromArgb(160, 160, 160),
        Editor = Color.FromArgb(30, 30, 30),
        EditorText = Color.FromArgb(220, 220, 220),
        Gutter = Color.FromArgb(30, 30, 30),
        GutterText = Color.FromArgb(110, 118, 129),
        GutterCurrentText = Color.FromArgb(200, 200, 200),
        TabStrip = Color.FromArgb(37, 37, 38),
        TabActive = Color.FromArgb(30, 30, 30),
        TabInactive = Color.FromArgb(45, 45, 46),
        TabHover = Color.FromArgb(58, 58, 60),
        TabText = Color.FromArgb(240, 240, 240),
        TabInactiveText = Color.FromArgb(160, 160, 160),
        Border = Color.FromArgb(63, 63, 70),
        Accent = Color.FromArgb(0, 120, 212),
        Input = Color.FromArgb(45, 45, 48),
        Button = Color.FromArgb(55, 55, 58),
        ButtonHover = Color.FromArgb(70, 70, 74),
        Menu = Color.FromArgb(43, 43, 43),
        MenuHover = Color.FromArgb(65, 65, 68),
        StatusBar = Color.FromArgb(37, 37, 38),
        StatusText = Color.FromArgb(190, 190, 190),
        Warning = Color.FromArgb(255, 185, 0),
    };

    public static readonly Theme Light = new()
    {
        IsDark = false,
        Window = Color.FromArgb(249, 249, 249),
        Text = Color.FromArgb(25, 25, 25),
        SubtleText = Color.FromArgb(100, 100, 100),
        Editor = Color.White,
        EditorText = Color.FromArgb(20, 20, 20),
        Gutter = Color.FromArgb(245, 245, 245),
        GutterText = Color.FromArgb(140, 140, 140),
        GutterCurrentText = Color.FromArgb(30, 30, 30),
        TabStrip = Color.FromArgb(232, 232, 232),
        TabActive = Color.White,
        TabInactive = Color.FromArgb(222, 222, 222),
        TabHover = Color.FromArgb(208, 208, 208),
        TabText = Color.FromArgb(20, 20, 20),
        TabInactiveText = Color.FromArgb(90, 90, 90),
        Border = Color.FromArgb(204, 204, 204),
        Accent = Color.FromArgb(0, 103, 192),
        Input = Color.White,
        Button = Color.FromArgb(240, 240, 240),
        ButtonHover = Color.FromArgb(225, 225, 225),
        Menu = Color.FromArgb(249, 249, 249),
        MenuHover = Color.FromArgb(220, 230, 242),
        StatusBar = Color.FromArgb(240, 240, 240),
        StatusText = Color.FromArgb(60, 60, 60),
        Warning = Color.FromArgb(157, 93, 0),
    };

    public static Theme Current { get; private set; } = Light;

    public static Theme Resolve(ThemeMode mode) => mode switch
    {
        ThemeMode.Dark => Dark,
        ThemeMode.Light => Light,
        _ => SystemUsesDarkMode() ? Dark : Light,
    };

    public static void SetCurrent(ThemeMode mode)
    {
        Current = Resolve(mode);
        try
        {
            Application.SetColorMode(Current.IsDark ? SystemColorMode.Dark : SystemColorMode.Classic);
        }
        catch (Exception)
        {
            // Some WinForms versions only accept this before the first window is created;
            // our own colouring below still covers everything.
        }
    }

    public static bool SystemUsesDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Colours a form (title bar included) and everything in it.</summary>
    public void Apply(Form form)
    {
        form.BackColor = Window;
        form.ForeColor = Text;
        if (form.IsHandleCreated)
            Native.UseDarkTitleBar(form.Handle, IsDark);
        ApplyChildren(form);
    }

    public void ApplyChildren(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            ApplyControl(c);
            if (c is not IThemeAware)
                ApplyChildren(c);
        }
    }

    public void ApplyControl(Control c)
    {
        switch (c)
        {
            case IThemeAware aware:
                aware.ApplyTheme(this);
                break;
            case TextBoxBase tb:
                tb.BackColor = tb.ReadOnly && tb is TextBox ? Window : Input;
                tb.ForeColor = Text;
                if (tb is TextBox t)
                    t.BorderStyle = BorderStyle.FixedSingle;
                WhenHandle(tb, h => Native.UseDarkControlTheme(h, IsDark));
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Button;
                b.ForeColor = Text;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = ButtonHover;
                b.UseVisualStyleBackColor = false;
                break;
            case CheckBox or RadioButton:
                c.ForeColor = Text;
                c.BackColor = Color.Transparent;
                break;
            case ComboBox cb:
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = Input;
                cb.ForeColor = Text;
                WhenHandle(cb, h => Native.UseDarkControlTheme(h, IsDark, "DarkMode_CFD"));
                break;
            case NumericUpDown n:
                n.BackColor = Input;
                n.ForeColor = Text;
                n.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ListView lv:
                lv.BackColor = Input;
                lv.ForeColor = Text;
                lv.BorderStyle = BorderStyle.FixedSingle;
                WhenHandle(lv, h =>
                {
                    Native.UseDarkControlTheme(h, IsDark);
                    IntPtr header = Native.SendMessageW(h, Native.LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
                    Native.UseDarkControlTheme(header, IsDark, "DarkMode_ItemsView");
                });
                break;
            case DateTimePicker dtp:
                dtp.CalendarMonthBackground = Input;
                dtp.CalendarForeColor = Text;
                break;
            case ToolStrip ts:
                ts.Renderer = new ThemedToolStripRenderer(this);
                ts.BackColor = ts is StatusStrip ? StatusBar : Menu;
                ts.ForeColor = ts is StatusStrip ? StatusText : Text;
                break;
            case LinkLabel ll:
                ll.LinkColor = IsDark ? Color.FromArgb(100, 170, 255) : Accent;
                ll.ForeColor = Text;
                break;
            case Label l:
                l.ForeColor = l.Tag as string == "subtle" ? SubtleText : l.Tag as string == "warning" ? Warning : Text;
                break;
            case GroupBox g:
                g.ForeColor = Text;
                break;
            default:
                if (c is Panel or TableLayoutPanel or FlowLayoutPanel or SplitContainer or UserControl)
                {
                    c.BackColor = c.Tag as string == "editor" ? Editor : Window;
                    c.ForeColor = Text;
                }
                break;
        }
    }

    private static void WhenHandle(Control c, Action<IntPtr> action)
    {
        if (c.IsHandleCreated)
            action(c.Handle);
        else
            c.HandleCreated += Once;

        void Once(object? s, EventArgs e)
        {
            c.HandleCreated -= Once;
            action(c.Handle);
        }
    }
}

/// <summary>Implemented by custom controls that paint themselves.</summary>
internal interface IThemeAware
{
    void ApplyTheme(Theme theme);
}

/// <summary>Menus, context menus and the status bar in the current theme's colours.</summary>
internal sealed class ThemedToolStripRenderer(Theme theme) : ToolStripProfessionalRenderer(new ThemedColorTable(theme))
{
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? (e.ToolStrip is StatusStrip ? theme.StatusText : theme.Text) : theme.SubtleText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = theme.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // Draw a simple tick so it is visible on both backgrounds.
        Rectangle r = e.ImageRectangle;
        r.Inflate(-1, -1);
        using var back = new SolidBrush(theme.MenuHover);
        e.Graphics.FillRectangle(back, r);
        using var pen = new Pen(theme.Text, Math.Max(1.5f, r.Height / 9f));
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen,
        [
            new PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
            new PointF(r.Left + r.Width * 0.78f, r.Top + r.Height * 0.30f),
        ]);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown)
        {
            using var pen = new Pen(theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }
    }
}

internal sealed class ThemedColorTable(Theme t) : ProfessionalColorTable
{
    public override Color MenuStripGradientBegin => t.Menu;
    public override Color MenuStripGradientEnd => t.Menu;
    public override Color ToolStripDropDownBackground => t.Menu;
    public override Color ImageMarginGradientBegin => t.Menu;
    public override Color ImageMarginGradientMiddle => t.Menu;
    public override Color ImageMarginGradientEnd => t.Menu;
    public override Color MenuItemSelected => t.MenuHover;
    public override Color MenuItemSelectedGradientBegin => t.MenuHover;
    public override Color MenuItemSelectedGradientEnd => t.MenuHover;
    public override Color MenuItemPressedGradientBegin => t.Menu;
    public override Color MenuItemPressedGradientMiddle => t.Menu;
    public override Color MenuItemPressedGradientEnd => t.Menu;
    public override Color MenuItemBorder => t.MenuHover;
    public override Color MenuBorder => t.Border;
    public override Color SeparatorDark => t.Border;
    public override Color SeparatorLight => t.Border;
    public override Color StatusStripGradientBegin => t.StatusBar;
    public override Color StatusStripGradientEnd => t.StatusBar;
    public override Color ToolStripBorder => t.Border;
    public override Color CheckBackground => t.MenuHover;
    public override Color CheckSelectedBackground => t.MenuHover;
    public override Color CheckPressedBackground => t.MenuHover;
    public override Color ButtonSelectedHighlight => t.MenuHover;
    public override Color ButtonSelectedBorder => t.MenuHover;
}
