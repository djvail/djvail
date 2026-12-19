using System.Security.Cryptography;
using System.Text;
using VailITNotes.Core;
using VailITNotes.Core.Data;

namespace VailITNotes.UI;

/// <summary>
/// One open note: a plain-text box with an optional line-number gutter.
/// Holds the note's details and whether it has unsaved changes.
/// </summary>
internal sealed class NoteEditor : UserControl, IThemeAware
{
    private readonly LineNumberGutter _gutter;
    private bool _loading;
    private string? _text = ""; // null = changed since last read from the text box
    private int[]? _lineStarts; // where each line starts in the text (built when needed)
    private int _savedSelStart;
    private int _savedSelLength;
    private int _savedFirstChar;
    private Font? _ownedFont;

    public PlainTextBox Box { get; }

    public Guid NoteId { get; private set; }
    /// <summary>The title as stored: empty for a note named by its first line.</summary>
    public string Title { get; set; } = "";

    /// <summary>Tags, pinned and archived, as stored in the vault.</summary>
    public NoteProps Props { get; set; } = NoteProps.Empty;

    /// <summary>The colour of the note's first coloured tag (shown on its tab), if any.</summary>
    public Color? TagColor { get; set; }

    /// <summary>The name to show: the title, or the first line of the text while it has no title.</summary>
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? (IsUnloaded ? NoteTitles.Untitled : NoteTitles.FromBody(FirstLines()))
        : Title;
    public DateTime CreatedUtc { get; private set; }
    public DateTime ModifiedUtc { get; set; }

    /// <summary>The text has changed since it was last written to the vault.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>When the last history version was saved, and a hash of its text.</summary>
    public DateTime LastVersionUtc { get; set; }
    public byte[]? LastVersionHash { get; set; }

    /// <summary>The text was cleared because the app is locked.</summary>
    public bool IsUnloaded { get; private set; }

    /// <summary>The text as of the last change (lines end with '\n').</summary>
    public string CurrentText => _text ??= Box.Text;

    /// <summary>Enough of the start of the text to name an untitled note (cheap for huge notes).</summary>
    private string FirstLines()
    {
        string t = CurrentText;
        return t.Length > 4000 ? t[..4000] : t;
    }

    /// <summary>Number of lines (logical lines: a wrapped line counts once).</summary>
    public int LineCount => Box.WordWrap ? LineStarts.Length : Math.Max(1, Box.GetLineFromCharIndex(Box.TextLength) + 1);

    /// <summary>The 1-based logical line holding the character at <paramref name="index"/>.</summary>
    public int LogicalLineAt(int index)
    {
        if (!Box.WordWrap)
            return Box.GetLineFromCharIndex(index) + 1;
        int i = Array.BinarySearch(LineStarts, index);
        return (i >= 0 ? i : ~i - 1) + 1;
    }

    /// <summary>True if a logical line starts at <paramref name="index"/> (not a wrapped continuation).</summary>
    public bool StartsLogicalLine(int index) =>
        !Box.WordWrap || index == 0 || Array.BinarySearch(LineStarts, index) >= 0;

    private int[] LineStarts
    {
        get
        {
            if (_lineStarts is null)
            {
                string t = CurrentText;
                var starts = new List<int>(Math.Max(16, t.Length / 40)) { 0 };
                for (int i = t.IndexOf('\n'); i >= 0; i = t.IndexOf('\n', i + 1))
                    starts.Add(i + 1);
                _lineStarts = starts.ToArray();
            }
            return _lineStarts;
        }
    }

    public event EventHandler? DirtyChanged;
    public event EventHandler? CaretMoved;
    public event EventHandler? TextEdited;

    public NoteEditor()
    {
        Box = new PlainTextBox { Dock = DockStyle.Fill };
        _gutter = new LineNumberGutter(this) { Dock = DockStyle.Left };
        Controls.Add(Box);
        Controls.Add(_gutter);

        Box.TextChanged += (_, _) =>
        {
            if (Box.IsFormatting)
                return; // a formatting-only change (tab stops), not an edit
            // Reading all the text on every key press is slow for big notes: read it when needed.
            _text = null;
            _lineStarts = null;
            _gutter.UpdateWidth();
            _gutter.Invalidate();
            if (_loading)
                return;
            if (!IsDirty)
            {
                IsDirty = true;
                DirtyChanged?.Invoke(this, EventArgs.Empty);
            }
            TextEdited?.Invoke(this, EventArgs.Empty);
        };
        Box.SelectionChanged += (_, _) =>
        {
            _gutter.Invalidate();
            CaretMoved?.Invoke(this, EventArgs.Empty);
        };
        Box.VScroll += (_, _) => _gutter.Invalidate();
        Box.Scrolled += (_, _) => _gutter.Invalidate();
        Box.Resize += (_, _) => _gutter.Invalidate();
        Box.FontChanged += (_, _) =>
        {
            _gutter.UpdateWidth();
            _gutter.Invalidate();
        };
    }

    public void LoadNote(Note note)
    {
        NoteId = note.Id;
        Title = note.Title;
        Props = note.Props;
        CreatedUtc = note.CreatedUtc;
        ModifiedUtc = note.ModifiedUtc;
        SetTextSilently(note.Body);
        Box.Select(0, 0);
        Box.ClearUndo();
        IsUnloaded = false;
        SetSaved();
    }

    /// <summary>Marks the current text as written to the vault.</summary>
    public void SetSaved()
    {
        if (IsDirty)
        {
            IsDirty = false;
            DirtyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Clears the text from the screen and from memory (for locking).</summary>
    public void Unload()
    {
        if (IsUnloaded)
            return;
        _savedSelStart = Box.SelectionStart;
        _savedSelLength = Box.SelectionLength;
        _savedFirstChar = Box.IsHandleCreated ? Box.GetCharIndexFromPosition(new Point(2, 2)) : 0;
        SetTextSilently("");
        Box.ClearUndo();
        IsUnloaded = true;
    }

    /// <summary>Puts the text back after unlocking, at the same place.</summary>
    public void Reload(Note note)
    {
        Title = note.Title;
        Props = note.Props;
        ModifiedUtc = note.ModifiedUtc;
        SetTextSilently(note.Body);
        Box.ClearUndo();
        IsUnloaded = false;
        int len = Box.TextLength;
        Box.Select(Math.Min(len, _savedFirstChar), 0);
        Box.ScrollToCaret();
        Box.Select(Math.Min(len, _savedSelStart), Math.Min(_savedSelLength, Math.Max(0, len - _savedSelStart)));
        SetSaved();
    }

    /// <summary>
    /// Shows a version of the note that changed elsewhere (another PC, a conflict decision),
    /// keeping the cursor and scroll position as close as possible.
    /// </summary>
    public void ApplyExternalChange(Note note)
    {
        Title = note.Title;
        Props = note.Props;
        ModifiedUtc = note.ModifiedUtc;
        if (IsUnloaded || note.Body == CurrentText)
        {
            SetSaved();
            return;
        }
        int selStart = Box.SelectionStart;
        int selLength = Box.SelectionLength;
        int firstChar = Box.IsHandleCreated ? Box.GetCharIndexFromPosition(new Point(2, 2)) : 0;
        SetTextSilently(note.Body);
        Box.ClearUndo(); // undo would otherwise bring back the old text as a new edit
        int len = Box.TextLength;
        Box.Select(Math.Min(len, firstChar), 0);
        Box.ScrollToCaret();
        Box.Select(Math.Min(len, selStart), Math.Min(selLength, Math.Max(0, len - selStart)));
        SetSaved();
    }

    private void SetTextSilently(string text)
    {
        _loading = true;
        try
        {
            Box.Text = text;
            _text = null;
            _lineStarts = null;
            Box.ApplyTabWidth();
        }
        finally
        {
            _loading = false;
        }
        _gutter.UpdateWidth();
        _gutter.Invalidate();
    }

    /// <summary>Replaces all text as one undoable step.</summary>
    public void ReplaceAllText(string text)
    {
        Box.SelectAll();
        Box.SelectedText = text;
        Box.Select(0, 0);
        Box.ScrollToCaret();
    }

    public (int Line, int Column) CaretPosition
    {
        get
        {
            int sel = Box.SelectionStart;
            if (!Box.WordWrap)
            {
                int line = Box.GetLineFromCharIndex(sel);
                return (line + 1, sel - Box.GetFirstCharIndexFromLine(line) + 1);
            }
            int logical = LogicalLineAt(sel);
            return (logical, sel - LineStarts[logical - 1] + 1);
        }
    }

    /// <summary>Selects <paramref name="length"/> characters at <paramref name="index"/> and scrolls them into view, a few lines from the top.</summary>
    public void SelectAndReveal(int index, int length)
    {
        int len = Box.TextLength;
        index = Math.Clamp(index, 0, len);
        int line = Box.GetLineFromCharIndex(index);
        Box.Select(Box.GetFirstCharIndexFromLine(Math.Max(0, line - 3)), 0);
        Box.ScrollToCaret();
        Box.Select(index, Math.Clamp(length, 0, len - index));
        Box.ScrollToCaret();
        Box.Focus();
    }

    public void GoToLine(int line)
    {
        int index = TextSearch.IndexOfLine(CurrentText, line);
        Box.Select(index, 0);
        Box.ScrollToCaret();
        Box.Focus();
    }

    public void InsertText(string text)
    {
        Box.SelectedText = text;
        Box.Focus();
    }

    public void ApplySettings(AppSettings s)
    {
        Box.LinesPerNotch = s.ScrollLinesPerNotch;
        Box.AccelerateWheel = s.ScrollAcceleration;
        Box.MiddleClickScroll = s.MiddleClickScroll;
        Font font;
        try
        {
            font = new Font(s.FontName, s.FontSize, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch (ArgumentException)
        {
            font = new Font(FontFamily.GenericMonospace, s.FontSize);
        }
        if (_ownedFont is null || !font.Equals(_ownedFont))
        {
            // Only dispose fonts this editor created (never the window's own font).
            Font? old = _ownedFont;
            _ownedFont = font;
            Box.Font = font;
            _gutter.Font = font;
            old?.Dispose();
        }
        else
        {
            font.Dispose();
        }

        if (Box.WordWrap != s.WordWrap)
        {
            Box.WordWrap = s.WordWrap;
            Box.ScrollBars = s.WordWrap ? RichTextBoxScrollBars.ForcedVertical : RichTextBoxScrollBars.ForcedBoth;
        }
        Box.TabWidthChars = s.TabWidth;
        _gutter.Visible = s.ShowLineNumbers;
        _gutter.UpdateWidth();
        _gutter.Invalidate();
    }

    public void ApplyTheme(Theme theme)
    {
        BackColor = theme.Editor;
        Box.BackColor = theme.Editor;
        Box.ForeColor = theme.EditorText;
        _gutter.ApplyTheme(theme);
        if (Box.IsHandleCreated)
            Native.UseDarkControlTheme(Box.Handle, theme.IsDark);
        else
            Box.HandleCreated += (_, _) => Native.UseDarkControlTheme(Box.Handle, Theme.Current.IsDark);
    }

    public static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Unload();
        base.Dispose(disposing);
        if (disposing)
        {
            _ownedFont?.Dispose();
            _ownedFont = null;
        }
    }
}

/// <summary>
/// A RichTextBox that only ever holds plain text: pasting drops formatting and the
/// rich-text formatting shortcuts (Ctrl+E centre, Ctrl+1 line spacing, ...) are ignored.
/// RichTextBox is used rather than TextBox because it raises scroll events, which the
/// line-number gutter needs.
/// </summary>
internal sealed class PlainTextBox : RichTextBox
{
    private const int WM_PASTE = 0x0302;
    private const int WM_VSCROLL = 0x0115;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_KILLFOCUS = 0x0008;
    private const int EM_LINESCROLL = 0x00B6;
    private const int SB_PAGEUP = 2;
    private const int SB_PAGEDOWN = 3;
    private int _tabWidthChars = 4;

    // Mouse wheel
    private long _lastWheelTick;
    private int _lastWheelDirection;
    private int _wheelStreak;
    private int _wheelRemainder;

    // Middle-click scrolling
    private readonly System.Windows.Forms.Timer _autoScroll = new() { Interval = 16 };
    private Point _autoOrigin;
    private bool _autoMoved;
    private double _autoCarry;

    /// <summary>Raised after this control scrolls itself (wheel, middle-click), so the gutter can follow.</summary>
    public event EventHandler? Scrolled;

    /// <summary>True while tab stops are being applied (the text does not change).</summary>
    public bool IsFormatting { get; private set; }

    /// <summary>Lines one wheel click scrolls. 0 = the Windows setting.</summary>
    public int LinesPerNotch { get; set; }

    /// <summary>Spinning the wheel quickly scrolls further each click.</summary>
    public bool AccelerateWheel { get; set; } = true;

    /// <summary>Middle-click (or press and hold the wheel) and move the mouse to scroll continuously.</summary>
    public bool MiddleClickScroll { get; set; } = true;

    public bool IsAutoScrolling => _autoScroll.Enabled;

    public PlainTextBox()
    {
        BorderStyle = BorderStyle.None;
        DetectUrls = false;
        AcceptsTab = true;
        HideSelection = false;
        Multiline = true;
        WordWrap = false;
        ScrollBars = RichTextBoxScrollBars.ForcedBoth;
        EnableAutoDragDrop = false;
        AllowDrop = false;
        ShortcutsEnabled = true;
        MaxLength = int.MaxValue;
        _autoScroll.Tick += (_, _) => AutoScrollStep();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _autoScroll.Dispose();
        base.Dispose(disposing);
    }

    public int TabWidthChars
    {
        get => _tabWidthChars;
        set
        {
            if (_tabWidthChars == value)
                return;
            _tabWidthChars = value;
            ApplyTabWidth();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Stop RichEdit swapping fonts when typing other scripts; keep it a plain editor.
        LanguageOption = 0;
        ApplyTabWidth();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplyTabWidth();
    }

    /// <summary>Sets tab stops for all paragraphs (new paragraphs inherit them).</summary>
    public void ApplyTabWidth()
    {
        if (!IsHandleCreated)
            return;
        int charWidth = TextRenderer.MeasureText("0000000000", Font, Size.Empty, TextFormatFlags.NoPadding).Width / 10;
        int step = Math.Max(1, charWidth * _tabWidthChars);
        int[] stops = new int[32];
        for (int i = 0; i < stops.Length; i++)
            stops[i] = step * (i + 1);

        int start = SelectionStart;
        int length = SelectionLength;
        Native.SetRedraw(this, false);
        IsFormatting = true;
        try
        {
            SelectAll();
            SelectionTabs = stops;
            Select(start, length);
        }
        finally
        {
            IsFormatting = false;
            Native.SetRedraw(this, true);
            Invalidate();
        }
    }

    public void PastePlain()
    {
        if (ReadOnly || !Clipboard.ContainsText())
            return;
        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
        SelectedText = text.Replace("\r\n", "\n");
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert))
        {
            PastePlain();
            return true;
        }
        if (base.ProcessCmdKey(ref msg, keyData))
            return true;

        // Swallow RichEdit's built-in formatting shortcuts.
        Keys key = keyData & Keys.KeyCode;
        if ((keyData & Keys.Control) != 0 && (keyData & Keys.Alt) == 0)
        {
            if (key is Keys.E or Keys.R or Keys.J or Keys.L or Keys.D1 or Keys.D2 or Keys.D5
                or Keys.Oemplus or Keys.OemPeriod or Keys.Oemcomma)
                return true;
            if ((keyData & Keys.Shift) != 0 && key is Keys.A or Keys.L or Keys.F7)
                return true;
        }
        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_PASTE)
        {
            PastePlain();
            return;
        }
        switch (m.Msg)
        {
            case Native.WM_MOUSEWHEEL:
                // Ctrl + wheel zooms a RichTextBox; the gutter would no longer line up.
                if ((ModifierKeys & Keys.Control) == 0)
                    Wheel((short)((long)m.WParam >> 16 & 0xFFFF));
                return;
            case Native.WM_MBUTTONDOWN when MiddleClickScroll:
                if (IsAutoScrolling)
                    StopAutoScroll();
                else
                    StartAutoScroll();
                return;
            case WM_MBUTTONUP when IsAutoScrolling:
                // Held and moved: let go to stop. Just clicked: keep scrolling until the next click.
                if (_autoMoved)
                    StopAutoScroll();
                return;
            case Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN when IsAutoScrolling:
                StopAutoScroll();
                return;
            case Native.WM_KEYDOWN or WM_KILLFOCUS when IsAutoScrolling:
                StopAutoScroll();
                break;
        }
        base.WndProc(ref m);
    }

    // ---------------------------------------------------------------- faster scrolling

    private void Wheel(int delta)
    {
        if (delta == 0)
            return;
        int direction = Math.Sign(delta);
        if ((ModifierKeys & Keys.Shift) != 0)
        {
            // Shift + wheel: a page per click.
            int pages = Math.Max(1, Math.Abs(delta) / 120);
            for (int i = 0; i < pages; i++)
                Native.SendMessageW(Handle, WM_VSCROLL, direction > 0 ? SB_PAGEUP : SB_PAGEDOWN, IntPtr.Zero);
            Scrolled?.Invoke(this, EventArgs.Empty);
            return;
        }

        int perNotch = LinesPerNotch > 0 ? LinesPerNotch : SystemInformation.MouseWheelScrollLines;
        if (perNotch <= 0 || perNotch > 1000)
        {
            // Windows is set to "one screen at a time".
            Native.SendMessageW(Handle, WM_VSCROLL, direction > 0 ? SB_PAGEUP : SB_PAGEDOWN, IntPtr.Zero);
            Scrolled?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Quick clicks in the same direction scroll further and further (up to 6 times as far).
        long now = Environment.TickCount64;
        if (AccelerateWheel && direction == _lastWheelDirection && now - _lastWheelTick < 120)
            _wheelStreak = Math.Min(_wheelStreak + 1, 20);
        else
            _wheelStreak = 0;
        _lastWheelTick = now;
        if (direction != _lastWheelDirection)
            _wheelRemainder = 0;
        _lastWheelDirection = direction;
        double factor = AccelerateWheel ? 1 + Math.Min(5, _wheelStreak * 0.5) : 1;

        // Fine-grained wheels and touchpads send small deltas: add them up.
        _wheelRemainder += delta;
        double step = perNotch * factor;
        int lines = (int)(_wheelRemainder * step / 120.0);
        if (lines == 0)
            return;
        _wheelRemainder -= (int)Math.Round(lines * 120.0 / step);
        ScrollLines(-lines);
    }

    private void ScrollLines(int lines)
    {
        if (lines == 0)
            return;
        Native.SendMessageW(Handle, EM_LINESCROLL, IntPtr.Zero, lines);
        Scrolled?.Invoke(this, EventArgs.Empty);
    }

    private void StartAutoScroll()
    {
        Focus();
        _autoOrigin = Cursor.Position;
        _autoMoved = false;
        _autoCarry = 0;
        Capture = true;
        Cursor = Cursors.NoMoveVert;
        _autoScroll.Start();
    }

    private void StopAutoScroll()
    {
        _autoScroll.Stop();
        Capture = false;
        Cursor = Cursors.IBeam;
    }

    private void AutoScrollStep()
    {
        if (!Focused && !Capture)
        {
            StopAutoScroll();
            return;
        }
        int dy = Cursor.Position.Y - _autoOrigin.Y;
        int dead = LogicalToDeviceUnits(10);
        if (Math.Abs(dy) <= dead)
        {
            Cursor = Cursors.NoMoveVert;
            return;
        }
        _autoMoved = true;
        Cursor = dy > 0 ? Cursors.PanSouth : Cursors.PanNorth;
        // Further from where you clicked = faster, up to a few hundred lines a second.
        double distance = Math.Abs(dy) - dead;
        double linesPerTick = Math.Min(12, Math.Pow(distance / LogicalToDeviceUnits(40), 1.6) * 0.5);
        _autoCarry += Math.Sign(dy) * linesPerTick;
        int whole = (int)_autoCarry;
        if (whole != 0)
        {
            _autoCarry -= whole;
            ScrollLines(whole);
        }
    }
}

/// <summary>Draws line numbers beside the text box. Wrapped lines get no number.</summary>
internal sealed class LineNumberGutter : Control
{
    private readonly NoteEditor _editor;
    private Color _back = Color.White;
    private Color _fore = Color.Gray;
    private Color _current = Color.Black;
    private Color _border = Color.LightGray;

    public LineNumberGutter(NoteEditor editor)
    {
        _editor = editor;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Cursor = Cursors.Arrow;
    }

    public void ApplyTheme(Theme theme)
    {
        _back = theme.Gutter;
        _fore = theme.GutterText;
        _current = theme.GutterCurrentText;
        _border = theme.Border;
        Invalidate();
    }

    public void UpdateWidth()
    {
        int lines = _editor.Box.IsHandleCreated ? _editor.Box.GetLineFromCharIndex(_editor.Box.TextLength) + 1 : 1;
        int digits = Math.Max(3, lines.ToString().Length);
        int w = TextRenderer.MeasureText(new string('9', digits), Font, Size.Empty, TextFormatFlags.NoPadding).Width
            + LogicalToDeviceUnits(18);
        if (Width != w)
            Width = w;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // Clicking a number selects that line, like most code editors.
        base.OnMouseDown(e);
        RichTextBox box = _editor.Box;
        int index = box.GetCharIndexFromPosition(new Point(1, e.Y));
        int line = box.GetLineFromCharIndex(index);
        int start = box.GetFirstCharIndexFromLine(line);
        int next = box.GetFirstCharIndexFromLine(line + 1);
        box.Select(start, (next < 0 ? box.TextLength : next) - start);
        box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(_back);
        using (var pen = new Pen(_border))
            g.DrawLine(pen, Width - 1, 0, Width - 1, Height);

        RichTextBox box = _editor.Box;
        if (!box.IsHandleCreated || _editor.IsUnloaded)
            return;

        // Only the visible lines are measured, using the text box's own line index (fast for huge notes).
        int textLength = box.TextLength;
        int firstChar = box.GetCharIndexFromPosition(new Point(2, 2));
        int firstLine = box.GetLineFromCharIndex(firstChar);
        int caretLogical = _editor.LogicalLineAt(box.SelectionStart);
        int rightPad = LogicalToDeviceUnits(8);
        int lineHeight = TextRenderer.MeasureText("Xg", Font).Height;

        int logical = 0;
        int lastY = int.MinValue;
        for (int line = firstLine; ; line++)
        {
            int start = box.GetFirstCharIndexFromLine(line);
            if (start < 0)
                break;

            int y;
            if (start >= textLength && line > firstLine)
                y = lastY + lineHeight; // RichEdit has no position for the empty last line
            else
                y = box.GetPositionFromCharIndex(start).Y;
            if (y > Height)
                break;
            if (lastY != int.MinValue && y <= lastY)
                y = lastY + lineHeight;

            bool startsLogicalLine = _editor.StartsLogicalLine(start);
            if (line == firstLine)
                logical = _editor.LogicalLineAt(start);
            else if (startsLogicalLine)
                logical++;

            if (startsLogicalLine)
            {
                var r = new Rectangle(0, y, Width - rightPad, lineHeight);
                TextRenderer.DrawText(g, logical.ToString(), Font, r,
                    logical == caretLogical ? _current : _fore,
                    TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding);
            }
            lastY = y;
            if (start >= textLength)
                break;
        }
    }
}
