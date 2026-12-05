using VailITNotes.Core;
using VailITNotes.Dialogs;

namespace VailITNotes.UI;

/// <summary>
/// An editor window: menu, tab bar, the open notes and a status bar.
/// The app can have any number of these; tabs can be dragged between them.
/// </summary>
internal sealed class EditorForm : ThemedForm
{
    private readonly NotesApp _app;
    private readonly MenuStrip _menu = new();
    private readonly TabStrip _tabs = new() { Dock = DockStyle.Top };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, Tag = "editor" };
    private readonly Label _emptyHint = new();
    private readonly StatusStrip _status = new() { SizingGrip = true };
    private readonly ToolStripStatusLabel _info = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _saveState = new();
    private readonly ToolStripStatusLabel _position = new();
    private readonly ToolStripStatusLabel _count = new();
    private readonly LockOverlay _overlay;
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly ContextMenuStrip _editMenu = new();
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 1000 };
    private FindReplaceDialog? _find;
    private long _lastEditTick;
    private long _firstDirtyTick;

    private ToolStripMenuItem _miLineNumbers = null!;
    private ToolStripMenuItem _miColumn = null!;
    private ToolStripMenuItem _miStatusBar = null!;
    private ToolStripMenuItem _miWordWrap = null!;
    private ToolStripMenuItem _miThemeSystem = null!;
    private ToolStripMenuItem _miThemeLight = null!;
    private ToolStripMenuItem _miThemeDark = null!;

    public EditorForm(NotesApp app)
    {
        _app = app;
        Text = "VailITNotes";
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.WindowsDefaultLocation;
        Size = new Size(900, 640);
        MinimumSize = new Size(420, 300);
        KeyPreview = false;

        BuildMenu();
        BuildContextMenus();

        _emptyHint.Dock = DockStyle.Fill;
        _emptyHint.TextAlign = ContentAlignment.MiddleCenter;
        _emptyHint.Tag = "subtle";
        _emptyHint.Text = "No note open\n\nCtrl+N   New note\nCtrl+O   Open a note\nCtrl+L   Lock";
        _content.Controls.Add(_emptyHint);

        _status.Items.AddRange([_info, _saveState, _position, _count]);
        foreach (ToolStripStatusLabel l in new[] { _saveState, _position, _count })
        {
            l.BorderSides = ToolStripStatusLabelBorderSides.Left;
            l.Padding = new Padding(6, 0, 6, 0);
        }

        _overlay = new LockOverlay(app) { Visible = false };

        Controls.Add(_content);
        Controls.Add(_tabs);
        Controls.Add(_status);
        Controls.Add(_menu);
        Controls.Add(_overlay);
        MainMenuStrip = _menu;

        _tabs.SelectedChanged += (_, _) => ShowSelected();
        _tabs.CloseRequested += (_, t) => CloseEditor(t.Editor, save: true);
        _tabs.RenameRequested += (_, t) => _app.RenameNote(t.Editor, this);
        _tabs.NewTabRequested += (_, _) => _app.NewNote(this);
        // Run after the mouse event finishes: the move may close this window.
        _tabs.TabDroppedOutside += (_, e) => BeginInvoke(() => _app.MoveTab(this, e.Tab.Editor, e.ScreenPoint));
        _tabs.TabContextMenuRequested += (_, t) => _tabMenu.Show(Cursor.Position);

        _saveTimer.Tick += (_, _) => AutoSave();
        _saveTimer.Start();

        ApplySettings();
        UpdateTitle();
        UpdateStatus();
    }

    // ---------------------------------------------------------------- tabs and editors

    public IReadOnlyList<NoteEditor> Editors => _tabs.Tabs.Select(t => t.Editor).ToList();
    public NoteEditor? ActiveEditor => _tabs.SelectedTab?.Editor;
    public int SelectedTabIndex => _tabs.SelectedIndex;

    public NoteEditor? FindEditor(Guid noteId) => _tabs.Tabs.FirstOrDefault(t => t.Editor.NoteId == noteId)?.Editor;

    public void AddEditor(NoteEditor ed, bool select)
    {
        ed.Dock = DockStyle.Fill;
        ed.Visible = false;
        ed.Box.ContextMenuStrip = _editMenu;
        ed.DirtyChanged += Editor_DirtyChanged;
        ed.CaretMoved += Editor_CaretMoved;
        ed.TextEdited += Editor_TextEdited;
        ed.ApplySettings(_app.Settings);
        ed.ApplyTheme(Theme.Current);
        _content.Controls.Add(ed);
        _tabs.Add(ed, select);
        if (_app.IsLocked)
        {
            ed.Unload();
            _tabs.SetHidden(true);
        }
        ShowSelected();
    }

    /// <summary>Removes an editor from this window without closing it (to move it elsewhere).</summary>
    public void DetachEditor(NoteEditor ed)
    {
        TabItem? tab = _tabs.Tabs.FirstOrDefault(t => t.Editor == ed);
        if (tab is null)
            return;
        ed.DirtyChanged -= Editor_DirtyChanged;
        ed.CaretMoved -= Editor_CaretMoved;
        ed.TextEdited -= Editor_TextEdited;
        ed.Box.ContextMenuStrip = null;
        _content.Controls.Remove(ed);
        _tabs.Remove(tab);
        ShowSelected();
    }

    public void CloseEditor(NoteEditor ed, bool save)
    {
        if (save)
        {
            try
            {
                _app.SaveEditor(ed, forceVersion: true);
            }
            catch (Exception ex)
            {
                if (MessageBox.Show(this, "The note could not be saved:\n\n" + ex.Message + "\n\nClose it anyway and lose the changes?",
                        "VailITNotes", MessageBoxButtons.YesNo, MessageBoxIcon.Error) != DialogResult.Yes)
                    return;
            }
        }
        DetachEditor(ed);
        ed.Dispose();
    }

    public void SelectTab(int index) => _tabs.SelectedIndex = index;

    public void SelectEditor(NoteEditor ed)
    {
        int i = _tabs.Tabs.ToList().FindIndex(t => t.Editor == ed);
        if (i >= 0)
            _tabs.SelectedIndex = i;
    }

    public void RefreshTabs()
    {
        _tabs.RefreshTabs();
        UpdateTitle();
        UpdateStatus();
    }

    private void ShowSelected()
    {
        NoteEditor? active = ActiveEditor;
        _content.SuspendLayout();
        foreach (Control c in _content.Controls)
            if (c is NoteEditor ed)
                ed.Visible = ed == active;
        _emptyHint.Visible = active is null;
        _content.ResumeLayout();
        if (active is not null && !_app.IsLocked && ContainsFocus)
            active.Box.Focus();
        UpdateTitle();
        UpdateStatus();
    }

    private void Editor_DirtyChanged(object? sender, EventArgs e)
    {
        _tabs.RefreshTabs();
        if (sender == ActiveEditor)
        {
            UpdateTitle();
            UpdateStatus();
        }
    }

    private void Editor_CaretMoved(object? sender, EventArgs e)
    {
        if (sender == ActiveEditor)
            UpdatePosition();
    }

    private void Editor_TextEdited(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        if (_firstDirtyTick == 0)
            _firstDirtyTick = now;
        _lastEditTick = now;
        if (sender == ActiveEditor)
        {
            UpdatePosition();
            _count.Text = CountText(ActiveEditor!);
        }
    }

    /// <summary>Saves a second after typing stops, or every 10 seconds while typing.</summary>
    private void AutoSave()
    {
        if (_app.IsLocked)
            return;
        long now = Environment.TickCount64;
        bool anyDirty = _tabs.Tabs.Any(t => t.Editor.IsDirty);
        bool due = anyDirty && (now - _lastEditTick >= 1000 || now - _firstDirtyTick >= 10_000);
        if (due)
            _firstDirtyTick = 0;
        foreach (TabItem t in _tabs.Tabs)
        {
            if (!due && t.Editor.IsDirty)
                continue;
            try
            {
                // Also gives clean editors the chance to save a periodic history version.
                _app.SaveEditor(t.Editor);
            }
            catch (Exception ex)
            {
                _saveState.Text = "Save failed!";
                _saveState.ToolTipText = ex.Message;
            }
        }
    }

    // ---------------------------------------------------------------- title and status bar

    private void UpdateTitle()
    {
        if (_app.IsLocked)
        {
            Text = "VailITNotes (locked)";
            return;
        }
        NoteEditor? ed = ActiveEditor;
        Text = ed is null ? "VailITNotes" : $"{(ed.IsDirty ? "● " : "")}{ed.Title} - VailITNotes";
    }

    private void UpdateStatus()
    {
        NoteEditor? ed = ActiveEditor;
        if (ed is null || _app.IsLocked)
        {
            _info.Text = _app.IsLocked ? "Locked" : "";
            _saveState.Text = "";
            _position.Text = "";
            _count.Text = "";
            return;
        }
        _info.Text = $"Created {ed.CreatedUtc.ToLocalTime():g}   ·   Modified {ed.ModifiedUtc.ToLocalTime():g}";
        _saveState.Text = ed.IsDirty ? "Editing" : "Saved";
        _saveState.ToolTipText = "Notes are saved and encrypted automatically.";
        _count.Text = CountText(ed);
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        NoteEditor? ed = ActiveEditor;
        if (ed is null || _app.IsLocked)
            return;
        (int line, int col) = ed.CaretPosition;
        _position.Text = _app.Settings.ShowColumnPosition ? $"Ln {line}, Col {col}" : $"Ln {line}";
        int sel = ed.Box.SelectionLength;
        if (sel > 0)
            _position.Text += $"  ({sel} selected)";
    }

    private static string CountText(NoteEditor ed)
    {
        int chars = ed.CurrentText.Length;
        return $"{TextSearch.CountLines(ed.CurrentText):N0} lines, {chars:N0} chars";
    }

    // ---------------------------------------------------------------- settings and theme

    public void ApplySettings()
    {
        AppSettings s = _app.Settings;
        foreach (TabItem t in _tabs.Tabs)
            t.Editor.ApplySettings(s);
        _status.Visible = s.ShowStatusBar;
        _miLineNumbers.Checked = s.ShowLineNumbers;
        _miColumn.Checked = s.ShowColumnPosition;
        _miStatusBar.Checked = s.ShowStatusBar;
        _miWordWrap.Checked = s.WordWrap;
        _miThemeSystem.Checked = s.Theme == ThemeMode.System;
        _miThemeLight.Checked = s.Theme == ThemeMode.Light;
        _miThemeDark.Checked = s.Theme == ThemeMode.Dark;
        UpdateStatus();
    }

    public override void ApplyTheme()
    {
        Theme t = Theme.Current;
        base.ApplyTheme();
        _content.BackColor = t.Editor;
        _emptyHint.BackColor = t.Editor;
        _emptyHint.ForeColor = t.SubtleText;
        _tabs.ApplyTheme(t);
        foreach (TabItem tab in _tabs.Tabs)
            tab.Editor.ApplyTheme(t);
        var renderer = new ThemedToolStripRenderer(t);
        _menu.Renderer = renderer;
        _status.Renderer = renderer;
        _tabMenu.Renderer = renderer;
        _editMenu.Renderer = renderer;
        _overlay.ApplyTheme(t);
        _find?.ApplyTheme();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ShowSelected();
    }

    // ---------------------------------------------------------------- locking

    public void EnterLocked()
    {
        _find?.Hide();
        foreach (TabItem t in _tabs.Tabs)
            t.Editor.Unload();
        _tabs.SetHidden(true);
        _menu.Enabled = false;
        _overlay.Bounds = ClientRectangle;
        _overlay.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _overlay.Visible = true;
        _overlay.BringToFront();
        _overlay.Reset();
        UpdateTitle();
        UpdateStatus();
    }

    public void ExitLocked()
    {
        foreach (TabItem t in _tabs.Tabs.ToList())
        {
            var note = _app.Vault.GetNote(t.Editor.NoteId);
            if (note is null)
            {
                DetachEditor(t.Editor);
                t.Editor.Dispose();
            }
            else
            {
                t.Editor.Reload(note);
            }
        }
        _tabs.SetHidden(false);
        _menu.Enabled = true;
        _overlay.Visible = false;
        ShowSelected();
        ActiveEditor?.Box.Focus();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && _app.Settings.LockOnMinimize && !_app.IsLocked)
            _app.Lock();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_app.IsLocked)
            _overlay.FocusPassword();
    }

    // ---------------------------------------------------------------- closing

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _saveTimer.Stop();
        foreach (TabItem t in _tabs.Tabs.ToList())
        {
            try
            {
                _app.SaveEditor(t.Editor, forceVersion: true);
            }
            catch
            {
                // Nothing more can be done while closing.
            }
            t.Editor.Dispose();
        }
        _find?.Dispose();
        _saveTimer.Dispose();
        base.OnFormClosed(e);
    }

    // ---------------------------------------------------------------- keyboard

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_app.IsLocked)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.Tab:
                case Keys.Control | Keys.PageDown:
                    CycleTab(1);
                    return true;
                case Keys.Control | Keys.Shift | Keys.Tab:
                case Keys.Control | Keys.PageUp:
                    CycleTab(-1);
                    return true;
                case Keys.Escape when _find is { Visible: true }:
                    _find.Hide();
                    return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void CycleTab(int delta)
    {
        int n = _tabs.Tabs.Count;
        if (n > 1)
            _tabs.SelectedIndex = ((_tabs.SelectedIndex + delta) % n + n) % n;
    }

    // ---------------------------------------------------------------- menus

    private ToolStripMenuItem Item(string text, Action action, Keys keys = Keys.None, string? keyText = null)
    {
        var mi = new ToolStripMenuItem(text);
        mi.Click += (_, _) =>
        {
            if (_app.IsLocked && !text.StartsWith("E&xit"))
                return;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        if (keys != Keys.None)
            mi.ShortcutKeys = keys;
        if (keyText is not null)
            mi.ShortcutKeyDisplayString = keyText;
        return mi;
    }

    private void WithEditor(Action<NoteEditor> action)
    {
        if (ActiveEditor is { } ed)
            action(ed);
    }

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.AddRange(
        [
            Item("&New Note…", () => _app.NewNote(this), Keys.Control | Keys.N),
            Item("&Open Note…", () => _app.ShowOpenDialog(this), Keys.Control | Keys.O),
            Item("New &Window", () => { var w = _app.CreateWindow(); w.Show(); }, Keys.Control | Keys.Shift | Keys.N),
            new ToolStripSeparator(),
            Item("&Save Version", SaveVersion, Keys.Control | Keys.S),
            Item("&Rename Note…", () => WithEditor(ed => _app.RenameNote(ed, this)), Keys.F2),
            Item("Note &History…", () => WithEditor(ed => _app.ShowHistory(this, ed)), Keys.Control | Keys.Shift | Keys.H),
            Item("&Delete Note…", DeleteActiveNote),
            Item("&Export as Text…", () => WithEditor(ed => _app.ExportNote(this, ed))),
            new ToolStripSeparator(),
            Item("&Close Tab", () => WithEditor(ed => CloseEditor(ed, save: true)), Keys.Control | Keys.W),
            Item("Move Tab to New Wi&ndow", () => WithEditor(ed => _app.MoveTabToNewWindow(this, ed))),
            new ToolStripSeparator(),
            Item("&Lock Now", _app.Lock, Keys.Control | Keys.L),
            Item("Change &Password…", () => _app.ChangePassword(this)),
            Item("&Back Up Vault…", () => _app.BackupVault(this)),
            new ToolStripSeparator(),
            Item("E&xit (all windows)", _app.ExitApp),
        ]);

        var edit = new ToolStripMenuItem("&Edit");
        edit.DropDownItems.AddRange(
        [
            Item("&Undo", () => WithEditor(ed => ed.Box.Undo()), keyText: "Ctrl+Z"),
            Item("&Redo", () => WithEditor(ed => ed.Box.Redo()), keyText: "Ctrl+Y"),
            new ToolStripSeparator(),
            Item("Cu&t", () => WithEditor(ed => ed.Box.Cut()), keyText: "Ctrl+X"),
            Item("&Copy", () => WithEditor(ed => ed.Box.Copy()), keyText: "Ctrl+C"),
            Item("&Paste", () => WithEditor(ed => ed.Box.PastePlain()), keyText: "Ctrl+V"),
            Item("Select &All", () => WithEditor(ed => ed.Box.SelectAll()), keyText: "Ctrl+A"),
            new ToolStripSeparator(),
            Item("&Find…", () => ShowFind(replace: false), Keys.Control | Keys.F),
            Item("Find &Next", () => FindAgain(backward: false), Keys.F3),
            Item("Find Pre&vious", () => FindAgain(backward: true), Keys.Shift | Keys.F3),
            Item("R&eplace…", () => ShowFind(replace: true), Keys.Control | Keys.H),
            Item("&Go To Line…", GoToLine, Keys.Control | Keys.G),
            new ToolStripSeparator(),
            Item("Insert &Date/Time", () => WithEditor(ed => ed.InsertText(_app.TimestampText())), Keys.F5),
        ]);

        _miLineNumbers = Item("&Line Numbers", () => _app.UpdateSetting(s => s.ShowLineNumbers = !s.ShowLineNumbers));
        _miColumn = Item("&Column Position", () => _app.UpdateSetting(s => s.ShowColumnPosition = !s.ShowColumnPosition));
        _miStatusBar = Item("&Status Bar", () => _app.UpdateSetting(s => s.ShowStatusBar = !s.ShowStatusBar));
        _miWordWrap = Item("&Word Wrap", () => _app.UpdateSetting(s => s.WordWrap = !s.WordWrap), Keys.Alt | Keys.Z);
        _miThemeSystem = Item("Match &Windows", () => _app.UpdateSetting(s => s.Theme = ThemeMode.System));
        _miThemeLight = Item("&Light", () => _app.UpdateSetting(s => s.Theme = ThemeMode.Light));
        _miThemeDark = Item("&Dark", () => _app.UpdateSetting(s => s.Theme = ThemeMode.Dark));
        var theme = new ToolStripMenuItem("&Theme");
        theme.DropDownItems.AddRange([_miThemeSystem, _miThemeLight, _miThemeDark]);

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.AddRange(
        [
            _miLineNumbers, _miColumn, _miStatusBar, _miWordWrap,
            new ToolStripSeparator(),
            theme,
            new ToolStripSeparator(),
            Item("&Bigger Text", () => _app.UpdateSetting(s => s.FontSize = Math.Min(72, s.FontSize + 1)), Keys.Control | Keys.Oemplus, "Ctrl++"),
            Item("&Smaller Text", () => _app.UpdateSetting(s => s.FontSize = Math.Max(6, s.FontSize - 1)), Keys.Control | Keys.OemMinus, "Ctrl+-"),
            Item("&Next Tab", () => CycleTab(1), keyText: "Ctrl+Tab"),
            Item("&Previous Tab", () => CycleTab(-1), keyText: "Ctrl+Shift+Tab"),
        ]);

        var tools = new ToolStripMenuItem("&Tools");
        tools.DropDownItems.Add(Item("&Settings…", () => _app.ShowSettings(this), Keys.Control | Keys.Oemcomma, "Ctrl+,"));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(Item("&Keyboard Shortcuts", ShowShortcuts, Keys.F1));
        help.DropDownItems.Add(Item("&About VailITNotes", ShowAbout));

        _menu.Items.AddRange([file, edit, view, tools, help]);
    }

    private void BuildContextMenus()
    {
        _tabMenu.Items.AddRange(
        [
            Item("Rename…", () => WithEditor(ed => _app.RenameNote(ed, this))),
            Item("History…", () => WithEditor(ed => _app.ShowHistory(this, ed))),
            Item("Move to New Window", () => WithEditor(ed => _app.MoveTabToNewWindow(this, ed))),
            new ToolStripSeparator(),
            Item("Close", () => WithEditor(ed => CloseEditor(ed, save: true))),
            Item("Close Others", () =>
            {
                NoteEditor? keep = ActiveEditor;
                foreach (NoteEditor ed in Editors.Where(x => x != keep).ToList())
                    CloseEditor(ed, save: true);
            }),
        ]);

        _editMenu.Items.AddRange(
        [
            Item("Undo", () => WithEditor(ed => ed.Box.Undo())),
            new ToolStripSeparator(),
            Item("Cut", () => WithEditor(ed => ed.Box.Cut())),
            Item("Copy", () => WithEditor(ed => ed.Box.Copy())),
            Item("Paste", () => WithEditor(ed => ed.Box.PastePlain())),
            new ToolStripSeparator(),
            Item("Select All", () => WithEditor(ed => ed.Box.SelectAll())),
            Item("Insert Date/Time", () => WithEditor(ed => ed.InsertText(_app.TimestampText()))),
        ]);
    }

    private void SaveVersion()
    {
        WithEditor(ed =>
        {
            _app.SaveEditor(ed, forceVersion: true);
            _saveState.Text = "Version saved";
        });
    }

    private void DeleteActiveNote()
    {
        WithEditor(ed =>
        {
            if (MessageBox.Show(this, $"Delete \"{ed.Title}\" and all of its history?\n\nThis cannot be undone.",
                    "Delete note", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                _app.DeleteNote(ed.NoteId);
        });
    }

    private void ShowFind(bool replace)
    {
        if (ActiveEditor is null)
            return;
        _find ??= new FindReplaceDialog(this);
        _find.ShowFor(replace, ActiveEditor.Box.SelectedText);
    }

    private void FindAgain(bool backward)
    {
        if (ActiveEditor is null)
            return;
        if (_find is null || string.IsNullOrEmpty(_find.SearchText))
            ShowFind(replace: false);
        else
            _find.FindNext(backward);
    }

    private void GoToLine()
    {
        WithEditor(ed =>
        {
            int lines = TextSearch.CountLines(ed.CurrentText);
            using var dlg = new InputDialog("Go to line", $"Line number (1 - {lines}):", ed.CaretPosition.Line.ToString())
            {
                Validator = v => int.TryParse(v, out int n) && n >= 1 ? null : "Enter a line number.",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK && !_app.IsLocked)
                ed.GoToLine(Math.Min(int.Parse(dlg.Value), lines));
        });
    }

    private void ShowShortcuts()
    {
        MessageBox.Show(this,
            "Ctrl+N\tNew note\n" +
            "Ctrl+O\tOpen / search notes\n" +
            "Ctrl+Shift+N\tNew window\n" +
            "Ctrl+S\tSave a history version now\n" +
            "Ctrl+Shift+H\tNote history\n" +
            "F2\tRename note\n" +
            "Ctrl+W\tClose tab\n" +
            "Ctrl+Tab\tNext tab\n" +
            "Ctrl+F / Ctrl+H\tFind / Replace\n" +
            "F3 / Shift+F3\tFind next / previous\n" +
            "Ctrl+G\tGo to line\n" +
            "F5\tInsert date and time\n" +
            "Alt+Z\tWord wrap\n" +
            "Ctrl+L\tLock now\n" +
            $"{_app.HotkeyText}\tFrom anywhere in Windows: new note\n\n" +
            "Drag a tab off the tab bar to open it in a new window,\nor onto another VailITNotes window to move it there.\n" +
            "Notes save automatically.",
            "Keyboard shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowAbout()
    {
        string version = typeof(EditorForm).Assembly.GetName().Version?.ToString(3) ?? "1.0";
        MessageBox.Show(this,
            $"VailITNotes {version}\n\n" +
            "Lightweight encrypted notes.\n" +
            "Notes are encrypted with AES-256-GCM. The key is protected by your password (PBKDF2-SHA256).\n\n" +
            "Vault: " + _app.Vault.FilePath,
            "About VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
