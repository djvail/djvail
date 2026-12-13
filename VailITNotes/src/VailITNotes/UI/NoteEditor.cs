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
    private string _text = "";
    private int _savedSelStart;
    private int _savedSelLength;
    private int _savedFirstChar;
    private Font? _ownedFont;

    public PlainTextBox Box { get; }

    public Guid NoteId { get; private set; }
    public string Title { get; set; } = "";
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
    public string CurrentText => _text;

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
            string now = Box.Text;
            if (!_loading && now == _text)
                return; // a formatting-only change (tab stops), not an edit
            _text = now;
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
        ModifiedUtc = note.ModifiedUtc;
        if (IsUnloaded || note.Body == _text)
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
            _text = Box.Text;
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

    public (int Line, int Column) CaretPosition => TextSearch.LineAndColumn(_text, Box.SelectionStart);

    public void GoToLine(int line)
    {
        int index = TextSearch.IndexOfLine(_text, line);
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
    private int _tabWidthChars = 4;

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
        try
        {
            SelectAll();
            SelectionTabs = stops;
            Select(start, length);
        }
        finally
        {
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
        // Ctrl + mouse wheel zooms a RichTextBox; the gutter would no longer line up.
        if (m.Msg == Native.WM_MOUSEWHEEL && (ModifierKeys & Keys.Control) != 0)
            return;
        base.WndProc(ref m);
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
        int lines = TextSearch.CountLines(_editor.CurrentText);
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
        string text = _editor.CurrentText;
        if (!box.IsHandleCreated || _editor.IsUnloaded)
            return;

        int firstChar = box.GetCharIndexFromPosition(new Point(2, 2));
        int firstLine = box.GetLineFromCharIndex(firstChar);
        int caretLogical = TextSearch.LineAndColumn(text, box.SelectionStart).Line;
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
            if (start >= text.Length && line > firstLine)
                y = lastY + lineHeight; // RichEdit has no position for the empty last line
            else
                y = box.GetPositionFromCharIndex(start).Y;
            if (y > Height)
                break;
            if (lastY != int.MinValue && y <= lastY)
                y = lastY + lineHeight;

            bool startsLogicalLine = start == 0 || (start <= text.Length && text[start - 1] == '\n');
            if (line == firstLine)
                logical = TextSearch.LineAndColumn(text, start).Line;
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
            if (start >= text.Length)
                break;
        }
    }
}
