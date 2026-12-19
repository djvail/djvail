using System.Drawing.Drawing2D;

namespace VailITNotes.UI;

internal sealed class TabItem(NoteEditor editor)
{
    public NoteEditor Editor { get; } = editor;
    public string Text => (Editor.IsDirty ? "● " : "") + (Hidden ? "••••••" : Editor.DisplayTitle);
    public bool Hidden { get; set; }
    internal Rectangle Bounds;
    internal Rectangle CloseBounds;
}

internal sealed class TabDragEventArgs(TabItem tab, Point screenPoint) : EventArgs
{
    public TabItem Tab { get; } = tab;
    public Point ScreenPoint { get; } = screenPoint;
}

/// <summary>
/// A light, self-drawn tab bar that themes properly in dark mode.
/// Drag a tab sideways to reorder it; drag it off the bar to move it to another window or a new one.
/// </summary>
internal sealed class TabStrip : Control, IThemeAware
{
    private readonly List<TabItem> _tabs = [];
    private int _selected = -1;
    private int _hover = -1;
    private bool _hoverClose;
    private bool _hoverNew;
    private Rectangle _newBounds;
    private int _scroll;

    private TabItem? _pressed;
    private Point _pressPoint;
    private bool _dragging;
    private DragGhost? _ghost;

    private Theme _theme = Theme.Light;

    public event EventHandler? SelectedChanged;
    public event EventHandler<TabItem>? CloseRequested;
    public event EventHandler<TabItem>? RenameRequested;
    public event EventHandler<TabDragEventArgs>? TabDroppedOutside;
    public event EventHandler<TabItem>? TabContextMenuRequested;
    public event EventHandler? NewTabRequested;

    public TabStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Height = 32;
    }

    public IReadOnlyList<TabItem> Tabs => _tabs;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            value = _tabs.Count == 0 ? -1 : Math.Clamp(value, 0, _tabs.Count - 1);
            if (value == _selected)
                return;
            _selected = value;
            EnsureVisible(value);
            Invalidate();
            SelectedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public TabItem? SelectedTab => _selected >= 0 && _selected < _tabs.Count ? _tabs[_selected] : null;

    public TabItem Add(NoteEditor editor, bool select = true, int index = -1)
    {
        var tab = new TabItem(editor);
        if (index < 0 || index > _tabs.Count)
            index = _tabs.Count;
        _tabs.Insert(index, tab);
        if (_selected >= index && _tabs.Count > 1)
            _selected++;
        Layout_();
        if (select || _selected < 0)
            SelectedIndex = index;
        Invalidate();
        return tab;
    }

    public void Remove(TabItem tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0)
            return;
        _tabs.RemoveAt(i);
        bool wasSelected = i == _selected;
        if (i < _selected || (wasSelected && _selected >= _tabs.Count))
            _selected--;
        if (_tabs.Count == 0)
            _selected = -1;
        Layout_();
        Invalidate();
        if (wasSelected || _tabs.Count == 0)
            SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetHidden(bool hidden)
    {
        foreach (TabItem t in _tabs)
            t.Hidden = hidden;
        Layout_();
        Invalidate();
    }

    public void RefreshTabs()
    {
        Layout_();
        Invalidate();
    }

    public void ApplyTheme(Theme theme)
    {
        _theme = theme;
        BackColor = theme.TabStrip;
        Invalidate();
    }

    // ---------------------------------------------------------------- layout

    private int TabHeight => Height - LogicalToDeviceUnits(4);
    private int MaxTabWidth => LogicalToDeviceUnits(220);
    private int MinTabWidth => LogicalToDeviceUnits(90);
    private int NewButtonWidth => LogicalToDeviceUnits(32);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Layout_();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        FitHeight();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitHeight();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitHeight();
    }

    private void FitHeight()
    {
        Height = TextRenderer.MeasureText("Xg", Font).Height + LogicalToDeviceUnits(16);
        Layout_();
        Invalidate();
    }

    private void Layout_()
    {
        int top = LogicalToDeviceUnits(4);
        int x = LogicalToDeviceUnits(4) - _scroll;
        int closeSize = LogicalToDeviceUnits(16);
        foreach (TabItem t in _tabs)
        {
            int textWidth = TextRenderer.MeasureText(t.Text, Font).Width;
            int w = Math.Clamp(textWidth + LogicalToDeviceUnits(44), MinTabWidth, MaxTabWidth);
            t.Bounds = new Rectangle(x, top, w, TabHeight);
            t.CloseBounds = new Rectangle(t.Bounds.Right - closeSize - LogicalToDeviceUnits(8),
                top + (TabHeight - closeSize) / 2, closeSize, closeSize);
            x += w + LogicalToDeviceUnits(1);
        }
        _newBounds = new Rectangle(x + LogicalToDeviceUnits(2), top, NewButtonWidth, TabHeight);
    }

    private int ContentWidth => _tabs.Count == 0 ? 0 : _tabs[^1].Bounds.Right + _scroll + NewButtonWidth + LogicalToDeviceUnits(8);

    private void EnsureVisible(int index)
    {
        if (index < 0 || index >= _tabs.Count)
            return;
        Rectangle b = _tabs[index].Bounds;
        if (b.Left < 0)
            _scroll += b.Left - LogicalToDeviceUnits(4);
        else if (b.Right > Width - NewButtonWidth)
            _scroll += b.Right - (Width - NewButtonWidth - LogicalToDeviceUnits(8));
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, ContentWidth - Width));
        Layout_();
    }

    private int HitTest(Point p)
    {
        for (int i = 0; i < _tabs.Count; i++)
            if (_tabs[i].Bounds.Contains(p))
                return i;
        return -1;
    }

    // ---------------------------------------------------------------- painting

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(_theme.TabStrip);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        for (int i = 0; i < _tabs.Count; i++)
        {
            TabItem t = _tabs[i];
            if (t.Bounds.Right < 0 || t.Bounds.Left > Width)
                continue;
            bool active = i == _selected;
            Color back = active ? _theme.TabActive : i == _hover ? _theme.TabHover : _theme.TabInactive;
            using (var brush = new SolidBrush(back))
            using (GraphicsPath path = TopRounded(t.Bounds, LogicalToDeviceUnits(6)))
                g.FillPath(brush, path);
            if (active)
            {
                using var accent = new SolidBrush(_theme.Accent);
                g.FillRectangle(accent, t.Bounds.Left + 4, t.Bounds.Top, t.Bounds.Width - 8, LogicalToDeviceUnits(2));
            }

            if (!t.Hidden && t.Editor.TagColor is { } tagColor)
            {
                // The note's tag colour, as a stripe along the bottom of the tab.
                using var stripe = new SolidBrush(tagColor);
                int h = LogicalToDeviceUnits(3);
                g.FillRectangle(stripe, t.Bounds.Left + 4, t.Bounds.Bottom - h - 1, t.Bounds.Width - 8, h);
            }

            var textRect = new Rectangle(t.Bounds.Left + LogicalToDeviceUnits(10), t.Bounds.Top,
                t.CloseBounds.Left - t.Bounds.Left - LogicalToDeviceUnits(14), t.Bounds.Height);
            TextRenderer.DrawText(g, t.Text, Font, textRect, active ? _theme.TabText : _theme.TabInactiveText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (active || i == _hover)
                DrawClose(g, t.CloseBounds, i == _hover && _hoverClose);
        }

        // "+" new note button
        if (_hoverNew)
        {
            using var hb = new SolidBrush(_theme.TabHover);
            using GraphicsPath p = TopRounded(_newBounds, LogicalToDeviceUnits(6));
            g.FillPath(hb, p);
        }
        using (var pen = new Pen(_theme.TabInactiveText, LogicalToDeviceUnits(1)))
        {
            int cx = _newBounds.Left + _newBounds.Width / 2;
            int cy = _newBounds.Top + _newBounds.Height / 2;
            int r = LogicalToDeviceUnits(5);
            g.DrawLine(pen, cx - r, cy, cx + r, cy);
            g.DrawLine(pen, cx, cy - r, cx, cy + r);
        }

        using (var border = new Pen(_theme.Border))
            g.DrawLine(border, 0, Height - 1, Width, Height - 1);
    }

    private void DrawClose(Graphics g, Rectangle r, bool hot)
    {
        if (hot)
        {
            using var b = new SolidBrush(_theme.TabHover);
            g.FillEllipse(b, r);
        }
        using var pen = new Pen(_theme.TabInactiveText, LogicalToDeviceUnits(1));
        int m = r.Width / 3;
        g.DrawLine(pen, r.Left + m, r.Top + m, r.Right - m, r.Bottom - m);
        g.DrawLine(pen, r.Right - m, r.Top + m, r.Left + m, r.Bottom - m);
    }

    private static GraphicsPath TopRounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
        p.CloseFigure();
        return p;
    }

    // ---------------------------------------------------------------- mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = HitTest(e.Location);
        if (e.Button == MouseButtons.Left)
        {
            if (_newBounds.Contains(e.Location))
            {
                NewTabRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (i < 0)
                return;
            if (_tabs[i].CloseBounds.Contains(e.Location))
                return; // close on mouse up
            SelectedIndex = i;
            _pressed = _tabs[i];
            _pressPoint = e.Location;
            _dragging = false;
        }
        else if (e.Button == MouseButtons.Right && i >= 0)
        {
            SelectedIndex = i;
            TabContextMenuRequested?.Invoke(this, _tabs[i]);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed is not null && e.Button == MouseButtons.Left)
        {
            Size drag = SystemInformation.DragSize;
            if (!_dragging && (Math.Abs(e.X - _pressPoint.X) > drag.Width || Math.Abs(e.Y - _pressPoint.Y) > drag.Height))
                _dragging = true;
            if (_dragging)
                DragTo(e.Location);
            return;
        }

        int i = HitTest(e.Location);
        bool overClose = i >= 0 && _tabs[i].CloseBounds.Contains(e.Location);
        bool overNew = _newBounds.Contains(e.Location);
        if (i != _hover || overClose != _hoverClose || overNew != _hoverNew)
        {
            _hover = i;
            _hoverClose = overClose;
            _hoverNew = overNew;
            Invalidate();
        }
    }

    private bool IsOutside(Point p)
    {
        int margin = LogicalToDeviceUnits(30);
        return p.Y < -margin || p.Y > Height + margin;
    }

    private void DragTo(Point p)
    {
        if (_pressed is null)
            return;
        if (IsOutside(p))
        {
            _ghost ??= new DragGhost(_pressed.Text, Font, _theme);
            _ghost.MoveTo(PointToScreen(p));
            Cursor = Cursors.SizeAll;
            return;
        }

        HideGhost();
        Cursor = Cursors.Default;
        // Reorder: swap with the neighbour once the pointer passes its middle.
        int from = _tabs.IndexOf(_pressed);
        int to = from;
        if (from > 0 && p.X < _tabs[from - 1].Bounds.Left + _tabs[from - 1].Bounds.Width / 2)
            to = from - 1;
        else if (from < _tabs.Count - 1 && p.X > _tabs[from + 1].Bounds.Left + _tabs[from + 1].Bounds.Width / 2)
            to = from + 1;
        if (to != from)
        {
            _tabs.RemoveAt(from);
            _tabs.Insert(to, _pressed);
            _selected = to;
            Layout_();
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        TabItem? pressed = _pressed;
        bool dragging = _dragging;
        _pressed = null;
        _dragging = false;
        HideGhost();
        Cursor = Cursors.Default;

        if (e.Button == MouseButtons.Middle)
        {
            int m = HitTest(e.Location);
            if (m >= 0)
                CloseRequested?.Invoke(this, _tabs[m]);
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;

        if (dragging && pressed is not null && IsOutside(e.Location))
        {
            TabDroppedOutside?.Invoke(this, new TabDragEventArgs(pressed, PointToScreen(e.Location)));
            return;
        }
        if (!dragging)
        {
            int i = HitTest(e.Location);
            if (i >= 0 && _tabs[i].CloseBounds.Contains(e.Location))
                CloseRequested?.Invoke(this, _tabs[i]);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        int i = HitTest(e.Location);
        if (i >= 0 && !_tabs[i].CloseBounds.Contains(e.Location))
            RenameRequested?.Invoke(this, _tabs[i]);
        else if (i < 0 && !_newBounds.Contains(e.Location) && e.Button == MouseButtons.Left)
            NewTabRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _scroll = Math.Clamp(_scroll - e.Delta / 2, 0, Math.Max(0, ContentWidth - Width));
        Layout_();
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        _hoverClose = false;
        _hoverNew = false;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _pressed is not null && MouseButtons == MouseButtons.None)
        {
            _pressed = null;
            _dragging = false;
            HideGhost();
        }
    }

    private void HideGhost()
    {
        _ghost?.Dispose();
        _ghost = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            HideGhost();
        base.Dispose(disposing);
    }

    /// <summary>A small see-through copy of the tab that follows the pointer while dragging out.</summary>
    private sealed class DragGhost : Form
    {
        public DragGhost(string text, Font font, Theme theme)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Opacity = 0.85;
            BackColor = theme.TabActive;
            var label = new Label
            {
                Text = text,
                Font = font,
                ForeColor = theme.TabText,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true,
                UseMnemonic = false,
            };
            Controls.Add(label);
            Size sz = TextRenderer.MeasureText(text, font);
            Size = new Size(Math.Clamp(sz.Width + 40, 120, 300), sz.Height + 16);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x80;
                const int WS_EX_NOACTIVATE = 0x08000000;
                const int WS_EX_TRANSPARENT = 0x20;
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        public void MoveTo(Point screen)
        {
            Location = new Point(screen.X - Width / 2, screen.Y - Height / 2);
            if (!Visible)
                Show();
        }
    }
}
