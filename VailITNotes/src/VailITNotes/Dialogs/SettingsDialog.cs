using VailITNotes.Core;

namespace VailITNotes.Dialogs;

/// <summary>All preferences on one page.</summary>
internal sealed class SettingsDialog : DialogBase
{
    private readonly AppSettings _s;
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly CheckBox _lineNumbers = Check("Show line numbers");
    private readonly CheckBox _column = Check("Show column position (Ln, Col) in the status bar");
    private readonly CheckBox _statusBar = Check("Show status bar");
    private readonly CheckBox _wrap = Check("Word wrap");
    private readonly Button _font = new() { AutoSize = true, MinimumSize = new Size(160, 26) };
    private readonly NumericUpDown _tabWidth = Num(1, 16);
    private readonly CheckBox _timestamp = Check("Put the date and time at the top of new notes");
    private readonly TextBox _timestampFormat = new() { Width = 160 };
    private readonly Label _timestampPreview = new() { AutoSize = true, Tag = "subtle", Margin = new Padding(8, 7, 3, 3) };
    private readonly NumericUpDown _autoLock = Num(0, 1440);
    private readonly CheckBox _lockMinimize = Check("Lock when a window is minimized");
    private readonly CheckBox _lockWindows = Check("Lock when Windows is locked or you switch user");
    private readonly NumericUpDown _maxVersions = Num(0, 100_000);
    private readonly NumericUpDown _versionMinutes = Num(0, 1440);
    private readonly CheckBox _hotkey = Check("Ctrl+Alt+N anywhere in Windows creates a new note");
    private readonly CheckBox _restore = Check("Reopen my notes and windows when VailITNotes starts");
    private readonly CheckBox _syncNew = Check("Sync new notes (otherwise they start as local only)");
    private readonly CheckBox _autoAdd = Check("Add notes created on my other PCs automatically");
    private readonly NumericUpDown _scrollLines = Num(0, 100);
    private readonly CheckBox _scrollAccel = Check("Scroll further when the wheel is turned quickly");
    private readonly CheckBox _middleScroll = Check("Middle-click to auto-scroll");
    private readonly CheckBox _askTitle = Check("Ask for a title when creating a note (Ctrl+N)");
    private readonly CheckBox _searchLines = Check("Show the matching lines in results");
    private readonly CheckBox _searchHistory = Check("Offer searching old versions (history)");
    private readonly CheckBox _searchSaved = Check("Offer saved searches");
    private readonly CheckBox _searchReplace = Check("Offer replace across notes");
    private readonly TableLayoutPanel _left = Column();
    private readonly TableLayoutPanel _right = Column();
    private TableLayoutPanel _current;
    private string _fontName;
    private float _fontSize;

    public SettingsDialog(AppSettings settings, string vaultPath) : base("Settings")
    {
        _s = settings;
        _fontName = settings.FontName;
        _fontSize = settings.FontSize;

        _theme.Items.AddRange(["Match Windows", "Light", "Dark"]);
        _theme.SelectedIndex = (int)settings.Theme;
        _lineNumbers.Checked = settings.ShowLineNumbers;
        _column.Checked = settings.ShowColumnPosition;
        _statusBar.Checked = settings.ShowStatusBar;
        _wrap.Checked = settings.WordWrap;
        _tabWidth.Value = settings.TabWidth;
        _timestamp.Checked = settings.InsertTimestampInNewNotes;
        _timestampFormat.Text = settings.TimestampFormat;
        _autoLock.Value = settings.AutoLockMinutes;
        _lockMinimize.Checked = settings.LockOnMinimize;
        _lockWindows.Checked = settings.LockOnWindowsLock;
        _maxVersions.Value = settings.MaxVersionsPerNote;
        _versionMinutes.Value = settings.AutoVersionMinutes;
        _hotkey.Checked = settings.GlobalHotkeyEnabled;
        _restore.Checked = settings.RestoreOpenNotes;
        _syncNew.Checked = settings.SyncNewNotesByDefault;
        _autoAdd.Checked = settings.AutoAddRemoteNotes;
        _scrollLines.Value = Math.Clamp(settings.ScrollLinesPerNotch, 0, 100);
        _scrollAccel.Checked = settings.ScrollAcceleration;
        _middleScroll.Checked = settings.MiddleClickScroll;
        _askTitle.Checked = settings.AskTitleForNewNotes;
        _searchLines.Checked = settings.SearchShowMatchingLines;
        _searchHistory.Checked = settings.SearchHistoryEnabled;
        _searchSaved.Checked = settings.SearchSavedEnabled;
        _searchReplace.Checked = settings.SearchReplaceEnabled;
        UpdateFontButton();

        // Two columns, so the dialog fits on small screens.
        Body.ColumnCount = 2;
        Body.Controls.Add(_left, 0, 0);
        Body.Controls.Add(_right, 1, 0);
        _current = _left;

        Section("Appearance");
        Row("Theme:", _theme);
        Add(_lineNumbers);
        Add(_column);
        Add(_statusBar);
        Add(_wrap);
        Row("Editor font:", _font);
        Row("Tab width (spaces):", _tabWidth);

        Section("Scrolling");
        Row("Mouse wheel scrolls", _scrollLines, new Label { Text = "lines a notch (0 = Windows setting)", AutoSize = true, Margin = new Padding(6, 7, 3, 3) });
        Add(_scrollAccel);
        Add(_middleScroll);
        Add(Hint("Shift+wheel scrolls a page at a time."));

        Section("New notes");
        Add(_askTitle);
        Add(Hint("Notes with no title are named by their first line. F2 gives one a title."));
        Add(_timestamp);
        Row("Date/time format:", _timestampFormat, _timestampPreview);
        Add(Hint("Used for new notes and F5. Example: yyyy-MM-dd HH:mm, or dddd d MMMM yyyy h:mm tt"));

        Section("Sync");
        Add(_syncNew);
        Add(_autoAdd);
        Add(Hint("Connect to a sync service in Tools > Sync."));

        _current = _right;
        Section("Security");
        Row("Lock after", _autoLock, new Label { Text = "minutes of not using the app (0 = never)", AutoSize = true, Margin = new Padding(6, 7, 3, 3) });
        Add(_lockMinimize);
        Add(_lockWindows);

        Section("History");
        Row("Keep", _maxVersions, new Label { Text = "versions per note (0 = keep all)", AutoSize = true, Margin = new Padding(6, 7, 3, 3) });
        Row("While editing, save a version every", _versionMinutes, new Label { Text = "minutes (0 = only on Ctrl+S and close)", AutoSize = true, Margin = new Padding(6, 7, 3, 3) });

        Section("Advanced search (Ctrl+Shift+F)");
        Add(_searchLines);
        Add(_searchHistory);
        Add(_searchSaved);
        Add(_searchReplace);

        Section("General");
        Add(_hotkey);
        Add(_restore);

        Add(Hint("Notes are stored, encrypted, in:\n" + vaultPath));

        _font.Click += (_, _) => PickFont();
        _timestampFormat.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    public AppSettings Result => _s;

    private static TableLayoutPanel Column() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        Margin = new Padding(0, 0, 18, 0),
        Anchor = AnchorStyles.Top | AnchorStyles.Left,
    };

    private void Add(Control c) => _current.Controls.Add(c);

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 3, 3, 3) };

    private static NumericUpDown Num(int min, int max) => new() { Minimum = min, Maximum = max, Width = 70 };

    private void Section(string title)
    {
        Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(3, _current.Controls.Count == 0 ? 0 : 14, 3, 4),
        });
    }

    private void Row(string caption, params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 1, 0, 1) };
        row.Controls.Add(new Label { Text = caption, AutoSize = true, Margin = new Padding(3, 7, 6, 3) });
        row.Controls.AddRange(controls);
        Add(row);
    }

    private void UpdateFontButton() => _font.Text = $"{_fontName}, {_fontSize:0.#} pt…";

    private void UpdatePreview()
    {
        try
        {
            _timestampPreview.Text = _timestampFormat.TextLength == 0 ? "" : DateTime.Now.ToString(_timestampFormat.Text);
        }
        catch (FormatException)
        {
            _timestampPreview.Text = "(not a valid format)";
        }
    }

    private void PickFont()
    {
        using var fd = new FontDialog
        {
            ShowEffects = false,
            AllowVerticalFonts = false,
            FontMustExist = true,
        };
        try
        {
            fd.Font = new Font(_fontName, _fontSize);
        }
        catch (ArgumentException)
        {
        }
        if (fd.ShowDialog(this) == DialogResult.OK)
        {
            _fontName = fd.Font.Name;
            _fontSize = fd.Font.SizeInPoints;
            UpdateFontButton();
        }
    }

    protected override void OnOk()
    {
        _s.Theme = (ThemeMode)_theme.SelectedIndex;
        _s.ShowLineNumbers = _lineNumbers.Checked;
        _s.ShowColumnPosition = _column.Checked;
        _s.ShowStatusBar = _statusBar.Checked;
        _s.WordWrap = _wrap.Checked;
        _s.FontName = _fontName;
        _s.FontSize = _fontSize;
        _s.TabWidth = (int)_tabWidth.Value;
        _s.InsertTimestampInNewNotes = _timestamp.Checked;
        _s.TimestampFormat = _timestampFormat.Text.Trim();
        _s.AutoLockMinutes = (int)_autoLock.Value;
        _s.LockOnMinimize = _lockMinimize.Checked;
        _s.LockOnWindowsLock = _lockWindows.Checked;
        _s.MaxVersionsPerNote = (int)_maxVersions.Value;
        _s.AutoVersionMinutes = (int)_versionMinutes.Value;
        _s.GlobalHotkeyEnabled = _hotkey.Checked;
        _s.RestoreOpenNotes = _restore.Checked;
        _s.SyncNewNotesByDefault = _syncNew.Checked;
        _s.AutoAddRemoteNotes = _autoAdd.Checked;
        _s.ScrollLinesPerNotch = (int)_scrollLines.Value;
        _s.ScrollAcceleration = _scrollAccel.Checked;
        _s.MiddleClickScroll = _middleScroll.Checked;
        _s.AskTitleForNewNotes = _askTitle.Checked;
        _s.SearchShowMatchingLines = _searchLines.Checked;
        _s.SearchHistoryEnabled = _searchHistory.Checked;
        _s.SearchSavedEnabled = _searchSaved.Checked;
        _s.SearchReplaceEnabled = _searchReplace.Checked;
        base.OnOk();
    }
}
