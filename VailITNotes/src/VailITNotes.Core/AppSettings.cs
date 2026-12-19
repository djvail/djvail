using System.Text.Json;
using System.Text.Json.Serialization;

namespace VailITNotes.Core;

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>One editor window as it was when the app closed (only ids, never note text).</summary>
public sealed class WindowSession
{
    public List<Guid> NoteIds { get; set; } = [];
    public int SelectedIndex { get; set; }
    public int[]? Bounds { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>
/// User preferences, stored unencrypted as JSON in %APPDATA%\VailITNotes\settings.json.
/// Nothing in here is note text.
/// </summary>
public sealed class AppSettings
{
    // Appearance
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public bool ShowLineNumbers { get; set; } = true;
    public bool ShowColumnPosition { get; set; } = true;
    public bool ShowStatusBar { get; set; } = true;
    public bool WordWrap { get; set; }
    public string FontName { get; set; } = "Consolas";
    public float FontSize { get; set; } = 11f;
    public int TabWidth { get; set; } = 4;

    // Scrolling
    /// <summary>Lines one mouse-wheel click scrolls. 0 = use the Windows setting.</summary>
    public int ScrollLinesPerNotch { get; set; }
    /// <summary>Spinning the wheel quickly scrolls further with each click.</summary>
    public bool ScrollAcceleration { get; set; } = true;
    /// <summary>Middle-click and move the mouse to scroll continuously.</summary>
    public bool MiddleClickScroll { get; set; } = true;

    // New notes and time stamps
    public bool InsertTimestampInNewNotes { get; set; } = true;
    public string TimestampFormat { get; set; } = "yyyy-MM-dd HH:mm";
    /// <summary>Ask for a title when making a new note. Off: the note opens at once and is named by its first line.</summary>
    public bool AskTitleForNewNotes { get; set; } = true;

    // Advanced search (Ctrl+Shift+F)
    /// <summary>List each matching line, highlighted; clicking one opens the note there.</summary>
    public bool SearchShowMatchingLines { get; set; } = true;
    /// <summary>Offer to search older history versions too.</summary>
    public bool SearchHistoryEnabled { get; set; }
    /// <summary>Allow saving searches under a name.</summary>
    public bool SearchSavedEnabled { get; set; }
    /// <summary>Allow replacing text in many notes at once (with a preview).</summary>
    public bool SearchReplaceEnabled { get; set; }

    // Security
    /// <summary>Minutes without using the app before it locks. 0 = never.</summary>
    public int AutoLockMinutes { get; set; } = 5;
    public bool LockOnMinimize { get; set; }
    public bool LockOnWindowsLock { get; set; } = true;

    // History
    /// <summary>History versions kept per note. 0 = keep all.</summary>
    public int MaxVersionsPerNote { get; set; } = 100;
    /// <summary>While editing, save a history version at most this often (minutes). 0 = only on Save / close.</summary>
    public int AutoVersionMinutes { get; set; } = 10;

    // Sync (only used once this PC is connected to a VailITNotes Sync Service)
    /// <summary>New notes are synced (otherwise they start as local-only).</summary>
    public bool SyncNewNotesByDefault { get; set; } = true;
    /// <summary>Notes created on other PCs are added here automatically (otherwise pick them in Tools > Sync).</summary>
    public bool AutoAddRemoteNotes { get; set; } = true;

    // Behaviour
    public bool GlobalHotkeyEnabled { get; set; } = true;
    public bool RestoreOpenNotes { get; set; } = true;
    public List<WindowSession> LastSession { get; set; } = [];

    /// <summary>Leave empty to use %APPDATA%\VailITNotes\notes.vault.</summary>
    public string? VaultPath { get; set; }

    // ---------------------------------------------------------------- load / save

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VailITNotes");

    public static string DefaultSettingsPath => Path.Combine(DataFolder, "settings.json");

    public string ResolvedVaultPath =>
        string.IsNullOrWhiteSpace(VaultPath)
            ? Path.Combine(DataFolder, "notes.vault")
            : Environment.ExpandEnvironmentVariables(VaultPath);

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultSettingsPath;
        try
        {
            if (File.Exists(path))
                return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings()).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged settings file should never stop the app: fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultSettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;

    public AppSettings Normalize()
    {
        FontSize = Math.Clamp(FontSize, 6f, 72f);
        TabWidth = Math.Clamp(TabWidth, 1, 16);
        ScrollLinesPerNotch = Math.Clamp(ScrollLinesPerNotch, 0, 100);
        AutoLockMinutes = Math.Clamp(AutoLockMinutes, 0, 1440);
        MaxVersionsPerNote = Math.Clamp(MaxVersionsPerNote, 0, 100_000);
        AutoVersionMinutes = Math.Clamp(AutoVersionMinutes, 0, 1440);
        if (string.IsNullOrWhiteSpace(FontName))
            FontName = "Consolas";
        if (string.IsNullOrWhiteSpace(TimestampFormat))
            TimestampFormat = "yyyy-MM-dd HH:mm";
        LastSession ??= [];
        return this;
    }
}
