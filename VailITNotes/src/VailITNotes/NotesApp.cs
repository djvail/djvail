using System.Text;
using Microsoft.Win32;
using VailITNotes.Core;
using VailITNotes.Core.Data;
using VailITNotes.Dialogs;
using VailITNotes.UI;

namespace VailITNotes;

/// <summary>
/// The running app: owns the vault, the settings and every editor window, and handles
/// locking, saving, history versions, the global hotkey and session restore.
/// The app ends when its last window closes.
/// </summary>
internal sealed partial class NotesApp : ApplicationContext, IMessageFilter
{
    private const int HotkeyId = 0x5649; // "VI"

    private readonly List<EditorForm> _windows = [];
    private readonly Control _invoker;
    private readonly System.Windows.Forms.Timer _lockTimer;
    private readonly HotkeyWindow _hotkey;
    private readonly RegisteredWaitHandle? _activateWait;
    private EditorForm? _lastActive;
    private long _lastActivity = Environment.TickCount64;
    private bool _exiting;
    private bool _sessionCaptured;

    public static NotesApp Current { get; private set; } = null!;

    public AppSettings Settings { get; private set; }
    public NoteVault Vault { get; }
    public bool IsLocked { get; private set; }
    public IReadOnlyList<EditorForm> Windows => _windows;

    public NotesApp(AppSettings settings, NoteVault vault, EventWaitHandle? activateSignal)
    {
        Current = this;
        Settings = settings;
        Vault = vault;

        _invoker = new Control();
        _ = _invoker.Handle; // a window to marshal calls from other threads onto the UI thread

        Application.AddMessageFilter(this);
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _lockTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _lockTimer.Tick += (_, _) => CheckIdle();
        _lockTimer.Start();

        _hotkey = new HotkeyWindow(OnHotkey);
        UpdateHotkey();

        Sync = CreateSyncEngine();

        if (activateSignal is not null)
        {
            _activateWait = ThreadPool.RegisterWaitForSingleObject(activateSignal,
                (_, _) => Post(() => BringToFront(newNote: false)), null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    // ---------------------------------------------------------------- startup and windows

    public void Start()
    {
        if (Settings.RestoreOpenNotes && Settings.LastSession.Count > 0)
        {
            foreach (WindowSession ws in Settings.LastSession)
            {
                var notes = ws.NoteIds.Select(id => Vault.GetNote(id)).OfType<Note>().ToList();
                if (notes.Count == 0)
                    continue;
                EditorForm w = CreateWindow(BoundsFrom(ws), ws.Maximized);
                foreach (Note n in notes)
                    w.AddEditor(CreateEditor(n), select: false);
                w.SelectTab(Math.Clamp(ws.SelectedIndex, 0, notes.Count - 1));
                w.Show();
            }
        }

        if (_windows.Count == 0)
        {
            WindowSession? first = Settings.LastSession.FirstOrDefault();
            CreateWindow(first is null ? null : BoundsFrom(first), first?.Maximized ?? false).Show();
        }
        _windows[0].Activate();
        Sync.Start();
    }

    private static Rectangle? BoundsFrom(WindowSession ws)
    {
        if (ws.Bounds is not { Length: 4 } b)
            return null;
        var r = new Rectangle(b[0], b[1], b[2], b[3]);
        // Ignore positions on a monitor that is no longer connected.
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)) ? r : null;
    }

    public EditorForm CreateWindow(Rectangle? bounds = null, bool maximized = false)
    {
        var w = new EditorForm(this);
        if (bounds is { } b)
        {
            w.StartPosition = FormStartPosition.Manual;
            w.Bounds = b;
        }
        else if (_lastActive is { IsDisposed: false } prev && prev.WindowState == FormWindowState.Normal)
        {
            w.StartPosition = FormStartPosition.Manual;
            w.Bounds = new Rectangle(prev.Left + 30, prev.Top + 30, prev.Width, prev.Height);
        }
        if (maximized)
            w.WindowState = FormWindowState.Maximized;

        _windows.Add(w);
        w.Activated += (_, _) => _lastActive = w;
        w.FormClosing += OnWindowClosing;
        w.FormClosed += (_, _) =>
        {
            _windows.Remove(w);
            if (_lastActive == w)
                _lastActive = _windows.LastOrDefault();
            if (_windows.Count == 0)
                Shutdown();
        };
        if (IsLocked)
            w.EnterLocked();
        return w;
    }

    private void OnWindowClosing(object? sender, FormClosingEventArgs e)
    {
        bool systemClosing = e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing;
        if (!_sessionCaptured && (systemClosing || _windows.Count == 1))
            CaptureSession();
        if (systemClosing)
            _exiting = true;
    }

    /// <summary>Closes every window and ends the app.</summary>
    public void ExitApp()
    {
        CaptureSession();
        _exiting = true;
        foreach (EditorForm w in _windows.ToList())
            w.Close();
    }

    private void CaptureSession()
    {
        _sessionCaptured = true;
        Settings.LastSession = _windows
            .Where(w => !w.IsDisposed)
            .Select(w =>
            {
                Rectangle b = w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds;
                return new WindowSession
                {
                    NoteIds = w.Editors.Select(ed => ed.NoteId).ToList(),
                    SelectedIndex = Math.Max(0, w.SelectedTabIndex),
                    Bounds = [b.X, b.Y, b.Width, b.Height],
                    Maximized = w.WindowState == FormWindowState.Maximized,
                };
            })
            .ToList();
        TrySaveSettings();
    }

    private void Shutdown()
    {
        if (!_sessionCaptured)
            CaptureSession();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _activateWait?.Unregister(null);
            _lockTimer.Dispose();
            _hotkey.Dispose();
            Sync.Dispose();
            _invoker.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Post(Action action)
    {
        if (!_invoker.IsDisposed && _invoker.IsHandleCreated)
            _invoker.BeginInvoke(action);
    }

    private void BringToFront(bool newNote)
    {
        if (_exiting)
            return;
        EditorForm w = _lastActive is { IsDisposed: false } a ? a : _windows.FirstOrDefault() ?? CreateWindow();
        if (!w.Visible)
            w.Show();
        if (w.WindowState == FormWindowState.Minimized)
            w.WindowState = FormWindowState.Normal;
        w.Activate();
        Native.SetForegroundWindow(w.Handle);
        if (newNote && !IsLocked)
            NewNote(w);
    }

    // ---------------------------------------------------------------- notes

    public NoteEditor CreateEditor(Note note)
    {
        var ed = new NoteEditor { Dock = DockStyle.Fill };
        ed.LoadNote(note);
        ed.TagColor = TagColorFor(note.Props);
        ed.ApplySettings(Settings);
        ed.ApplyTheme(Theme.Current);

        // Keep a history version of the note as it was when opened, so the first edits can be undone later.
        string? latest = Vault.GetLatestVersionBody(note.Id);
        byte[] hash = NoteEditor.Hash(note.Body);
        if (latest is null || !hash.AsSpan().SequenceEqual(NoteEditor.Hash(latest)))
            Vault.AddVersion(note.Id, note.Title, note.Body, Settings.MaxVersionsPerNote);
        ed.LastVersionHash = hash;
        ed.LastVersionUtc = DateTime.UtcNow;
        return ed;
    }

    public void NewNote(EditorForm target)
    {
        if (IsLocked)
            return;
        string title = "";
        if (Settings.AskTitleForNewNotes)
        {
            using var dlg = new InputDialog("New note", "Title:", "",
                "Leave it blank to name the note by its first line (you can give it a title later with F2).");
            if (dlg.ShowDialog(target) != DialogResult.OK || IsLocked)
                return;
            title = dlg.Value.Trim();
        }
        string body = Settings.InsertTimestampInNewNotes ? TimestampText() + "\n\n" : "";

        Note note = Vault.CreateNote(title, body, synced: NewNotesSynced);
        Sync.RequestSync();
        NoteEditor ed = CreateEditor(note);
        target.AddEditor(ed, select: true);
        ed.Box.Select(ed.Box.TextLength, 0);
        ed.Box.Focus();
    }

    public string TimestampText() => DateTime.Now.ToString(SafeFormat(Settings.TimestampFormat));

    private static string SafeFormat(string format)
    {
        try
        {
            _ = DateTime.Now.ToString(format);
            return format;
        }
        catch (FormatException)
        {
            return "yyyy-MM-dd HH:mm";
        }
    }

    /// <summary>Opens a note in <paramref name="target"/>, or switches to it if it is already open.</summary>
    /// <param name="select">Characters to select (index, length), for example a search result.</param>
    public void OpenNote(Guid id, EditorForm target, string? highlight = null, (int Index, int Length)? select = null)
    {
        if (IsLocked)
            return;
        NoteEditor? ed = null;
        foreach (EditorForm w in _windows)
        {
            if (w.FindEditor(id) is { } existing)
            {
                w.SelectEditor(existing);
                if (w.WindowState == FormWindowState.Minimized)
                    w.WindowState = FormWindowState.Normal;
                w.Activate();
                ed = existing;
                break;
            }
        }

        if (ed is null)
        {
            Note? note = Vault.GetNote(id);
            if (note is null)
                return;
            ed = CreateEditor(note);
            target.AddEditor(ed, select: true);
            if (!target.Visible)
                target.Show();
            target.Activate();
        }

        if (select is { } sel)
        {
            ed.SelectAndReveal(sel.Index, sel.Length);
        }
        else if (!string.IsNullOrEmpty(highlight)
            && TextSearch.Find(ed.CurrentText, highlight, 0, new SearchOptions()) is { } m)
        {
            ed.SelectAndReveal(m.Index, m.Length);
        }
        ed.Box.Focus();
    }

    /// <summary>
    /// Writes an editor's text to the vault if it changed, and saves a history version when one is due
    /// (or always, when <paramref name="forceVersion"/> is true and the text differs from the last version).
    /// </summary>
    public void SaveEditor(NoteEditor ed, bool forceVersion = false)
    {
        if (IsLocked || ed.IsUnloaded || ed.NoteId == Guid.Empty)
            return;
        string text = ed.CurrentText;
        if (ed.IsDirty)
        {
            ed.ModifiedUtc = Vault.UpdateNote(ed.NoteId, ed.Title, text);
            Sync.RequestSync();
            ed.SetSaved();
        }

        bool due = forceVersion
            || (Settings.AutoVersionMinutes > 0
                && DateTime.UtcNow - ed.LastVersionUtc >= TimeSpan.FromMinutes(Settings.AutoVersionMinutes));
        if (!due)
            return;
        byte[] hash = NoteEditor.Hash(text);
        if (ed.LastVersionHash is not null && hash.AsSpan().SequenceEqual(ed.LastVersionHash))
            return;
        Vault.AddVersion(ed.NoteId, ed.Title, text, Settings.MaxVersionsPerNote);
        ed.LastVersionHash = hash;
        ed.LastVersionUtc = DateTime.UtcNow;
    }

    public void SaveAll(bool forceVersions)
    {
        foreach (EditorForm w in _windows)
            foreach (NoteEditor ed in w.Editors)
                SaveEditor(ed, forceVersions);
    }

    public void RenameNote(NoteEditor ed, IWin32Window owner)
    {
        if (IsLocked)
            return;
        using var dlg = new InputDialog("Rename note", "Title:", ed.Title,
            "Leave it blank to name the note by its first line.");
        if (dlg.ShowDialog(owner) != DialogResult.OK || IsLocked)
            return;
        if (dlg.Value.Trim() == ed.Title)
            return;
        ed.Title = dlg.Value.Trim();
        ed.ModifiedUtc = Vault.RenameNote(ed.NoteId, ed.Title);
        Sync.RequestSync();
        foreach (EditorForm w in _windows)
            w.RefreshTabs();
    }

    public void DeleteNote(Guid id)
    {
        foreach (EditorForm w in _windows.ToList())
            if (w.FindEditor(id) is { } ed)
                w.CloseEditor(ed, save: false);
        Vault.DeleteNote(id);
        Sync.RequestSync();
    }

    public void ShowOpenDialog(EditorForm owner)
    {
        if (IsLocked)
            return;
        SaveAll(forceVersions: false);
        using var dlg = new OpenNoteDialog(this);
        DialogResult result = dlg.ShowDialog(owner);
        if (IsLocked)
            return;
        if (dlg.AdvancedRequested)
        {
            ShowAdvancedSearch(owner, dlg.SearchText.Length > 0 ? dlg.SearchText : null);
            return;
        }
        if (result != DialogResult.OK)
            return;
        EditorForm target = owner;
        if (dlg.OpenInNewWindow)
        {
            target = CreateWindow();
            target.Show();
        }
        foreach (Guid id in dlg.SelectedIds)
            OpenNote(id, target, dlg.HighlightText);
        if (target.Editors.Count == 0 && target != owner)
            target.Close();
    }

    public void ShowHistory(EditorForm owner, NoteEditor ed)
    {
        if (IsLocked)
            return;
        SaveEditor(ed);
        using var dlg = new HistoryDialog(this, ed);
        dlg.ShowDialog(owner);
    }

    public void ExportNote(EditorForm owner, NoteEditor ed)
    {
        if (IsLocked)
            return;
        if (MessageBox.Show(owner,
                "The exported file will NOT be encrypted. Anyone who can open the file can read it.\n\nExport anyway?",
                "Export as text", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export note as text",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = MakeFileName(ed.DisplayTitle) + ".txt",
        };
        if (sfd.ShowDialog(owner) != DialogResult.OK || IsLocked)
            return;
        File.WriteAllText(sfd.FileName, ed.CurrentText.Replace("\n", "\r\n"), new UTF8Encoding(true));
    }

    private static string MakeFileName(string title)
    {
        var sb = new StringBuilder(title.Length);
        foreach (char c in title)
            sb.Append(Path.GetInvalidFileNameChars().Contains(c) ? '_' : c);
        string s = sb.ToString().Trim();
        return s.Length == 0 ? "note" : s;
    }

    public void BackupVault(IWin32Window owner)
    {
        if (IsLocked)
            return;
        SaveAll(forceVersions: false);
        using var sfd = new SaveFileDialog
        {
            Title = "Back up the note vault",
            Filter = "VailITNotes vault (*.vault)|*.vault|All files (*.*)|*.*",
            FileName = $"VailITNotes-backup-{DateTime.Now:yyyyMMdd-HHmm}.vault",
        };
        if (sfd.ShowDialog(owner) != DialogResult.OK)
            return;
        if (string.Equals(Path.GetFullPath(sfd.FileName), Vault.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(owner, "Choose a different file from the vault itself.", "Back up", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Vault.BackupTo(sfd.FileName);
        MessageBox.Show(owner,
            "Backup saved. It is encrypted with your current password.\n\n" +
            "To restore it, close VailITNotes and copy it over:\n" + Vault.FilePath,
            "Back up", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void ChangePassword(IWin32Window owner)
    {
        if (IsLocked)
            return;
        using var dlg = PasswordDialog.ForChange(Vault);
        if (dlg.ShowDialog(owner) == DialogResult.OK)
            MessageBox.Show(owner, "Your password has been changed.", "VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void ShowSettings(IWin32Window owner)
    {
        if (IsLocked)
            return;
        using var dlg = new SettingsDialog(Settings.Clone(), Vault.FilePath);
        if (dlg.ShowDialog(owner) == DialogResult.OK)
            ApplySettings(dlg.Result);
    }

    /// <summary>Applies new settings to every window and saves them.</summary>
    public void ApplySettings(AppSettings s)
    {
        AppSettings old = Settings;
        s.Normalize();
        s.LastSession = old.LastSession;
        Settings = s;

        if (s.Theme != old.Theme || Theme.Resolve(s.Theme) != Theme.Current)
            ApplyThemeEverywhere();
        foreach (EditorForm w in _windows)
            w.ApplySettings();
        if (s.GlobalHotkeyEnabled != old.GlobalHotkeyEnabled)
            UpdateHotkey();
        if (s.MaxVersionsPerNote > 0 && (old.MaxVersionsPerNote == 0 || s.MaxVersionsPerNote < old.MaxVersionsPerNote) && !IsLocked)
            Vault.PruneAllVersions(s.MaxVersionsPerNote);
        _lastActivity = Environment.TickCount64;
        TrySaveSettings();
    }

    /// <summary>Changes one setting from a menu (for example View > Line numbers).</summary>
    public void UpdateSetting(Action<AppSettings> change)
    {
        AppSettings s = Settings.Clone();
        change(s);
        ApplySettings(s);
    }

    private void ApplyThemeEverywhere()
    {
        Theme.SetCurrent(Settings.Theme);
        foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
        {
            if (f is ThemedForm tf)
                tf.ApplyTheme();
            if (f.IsHandleCreated)
                Native.UseDarkTitleBar(f.Handle, Theme.Current.IsDark);
            f.Invalidate(true);
        }
    }

    private void TrySaveSettings()
    {
        try
        {
            Settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not worth interrupting the user for; settings are saved again later.
        }
    }

    // ---------------------------------------------------------------- locking

    public void Lock()
    {
        if (IsLocked)
            return;
        string? saveError = null;
        try
        {
            SaveAll(forceVersions: false);
        }
        catch (Exception ex)
        {
            saveError = ex.Message;
        }

        IsLocked = true;
        foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
            if (f is ThemedForm { ShowsNoteContent: true } and not EditorForm)
                f.Close();
        foreach (EditorForm w in _windows)
            w.EnterLocked();
        Sync.Stop();
        _tagColors = null;
        Vault.Lock();
        GC.Collect();

        if (saveError is not null)
            MessageBox.Show("Some changes could not be saved before locking:\n\n" + saveError,
                "VailITNotes", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public async Task<bool> UnlockAsync(string password)
    {
        if (!IsLocked)
            return true;
        bool ok = await Task.Run(() => Vault.TryUnlock(password));
        if (!ok)
            return false;
        IsLocked = false;
        _lastActivity = Environment.TickCount64;
        foreach (EditorForm w in _windows.ToList())
            w.ExitLocked();
        Sync.Start();
        return true;
    }

    private void CheckIdle()
    {
        if (IsLocked || Settings.AutoLockMinutes <= 0)
            return;
        if (Environment.TickCount64 - _lastActivity >= Settings.AutoLockMinutes * 60_000L)
            Lock();
    }

    /// <summary>Notes any keyboard or mouse use in the app's windows (for auto-lock).</summary>
    public bool PreFilterMessage(ref Message m)
    {
        switch (m.Msg)
        {
            case Native.WM_KEYDOWN:
            case Native.WM_SYSKEYDOWN:
            case Native.WM_LBUTTONDOWN:
            case Native.WM_RBUTTONDOWN:
            case Native.WM_MBUTTONDOWN:
            case Native.WM_MOUSEWHEEL:
            case Native.WM_NCLBUTTONDOWN:
            case Native.WM_MOUSEMOVE:
                _lastActivity = Environment.TickCount64;
                break;
        }
        return false;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect
            && Settings.LockOnWindowsLock)
            Post(Lock);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
            Post(() =>
            {
                if (Settings.Theme == ThemeMode.System && Theme.Resolve(ThemeMode.System) != Theme.Current)
                    ApplyThemeEverywhere();
            });
    }

    // ---------------------------------------------------------------- global hotkey

    public string HotkeyText => "Ctrl+Alt+N";

    private void UpdateHotkey()
    {
        Native.UnregisterHotKey(_hotkey.Handle, HotkeyId);
        if (Settings.GlobalHotkeyEnabled)
            Native.RegisterHotKey(_hotkey.Handle, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (int)Keys.N);
    }

    private void OnHotkey() => BringToFront(newNote: true);

    // ---------------------------------------------------------------- moving tabs between windows

    /// <summary>
    /// Handles a tab dropped outside its tab bar: onto another window it joins that window;
    /// anywhere else it opens in a new window at that spot.
    /// </summary>
    public void MoveTab(EditorForm source, NoteEditor ed, Point screenPoint)
    {
        EditorForm? target = WindowAt(screenPoint);
        if (target is null || target == source)
        {
            if (source.Editors.Count <= 1)
            {
                // Only one tab: dragging it out just moves its window.
                if (source.WindowState == FormWindowState.Normal)
                    source.Location = new Point(screenPoint.X - source.Width / 3, screenPoint.Y - 15);
                return;
            }
            Rectangle b = source.WindowState == FormWindowState.Normal ? source.Bounds : source.RestoreBounds;
            target = CreateWindow(new Rectangle(screenPoint.X - b.Width / 3, screenPoint.Y - 15, b.Width, b.Height));
            source.DetachEditor(ed);
            target.AddEditor(ed, select: true);
            target.Show();
        }
        else
        {
            source.DetachEditor(ed);
            target.AddEditor(ed, select: true);
            if (target.WindowState == FormWindowState.Minimized)
                target.WindowState = FormWindowState.Normal;
        }
        target.Activate();
        ed.Box.Focus();
        if (source.Editors.Count == 0)
            source.Close();
    }

    public void MoveTabToNewWindow(EditorForm source, NoteEditor ed)
    {
        Rectangle b = source.WindowState == FormWindowState.Normal ? source.Bounds : source.RestoreBounds;
        EditorForm target = CreateWindow(new Rectangle(b.X + 40, b.Y + 40, b.Width, b.Height));
        source.DetachEditor(ed);
        target.AddEditor(ed, select: true);
        target.Show();
        target.Activate();
        if (source.Editors.Count == 0)
            source.Close();
    }

    private EditorForm? WindowAt(Point screen)
    {
        IntPtr hwnd = Native.WindowFromPoint(screen);
        Control? c = hwnd == IntPtr.Zero ? null : Control.FromChildHandle(hwnd);
        return c?.FindForm() as EditorForm;
    }

    /// <summary>A hidden window that receives the global hotkey.</summary>
    private sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private readonly Action _onHotkey;

        public HotkeyWindow(Action onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && (int)m.WParam == HotkeyId)
                _onHotkey();
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                Native.UnregisterHotKey(Handle, HotkeyId);
                DestroyHandle();
            }
        }
    }
}
