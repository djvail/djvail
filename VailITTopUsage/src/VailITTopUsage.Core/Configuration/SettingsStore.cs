using System.Text.Json;
using System.Text.Json.Serialization;

namespace VailITTopUsage.Configuration;

/// <summary>
/// Loads and saves settings.json.
///
/// Where the file lives:
///   1. next to VailITTopUsage.exe, if a settings.json is already there ("portable" mode, handy on a USB stick
///      or for a company-wide default copied with the app), otherwise
///   2. %LocalAppData%\VailITTopUsage\settings.json (created with the defaults on first run).
///
/// The file can be edited by hand (comments are allowed) or with File > Settings in the app.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath
    {
        get
        {
            string portable = Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (File.Exists(portable)) return portable;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VailITTopUsage", "settings.json");
        }
    }

    /// <summary>Reads the file. A missing file is created with the defaults; a broken file is kept aside and replaced.</summary>
    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        AppSettings settings;
        try
        {
            settings = File.Exists(path)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Keep the broken file so nothing typed by hand is lost, and carry on with defaults.
            File.Copy(path, path + ".broken", overwrite: true);
            Log.Warn($"settings.json could not be read ({ex.Message}). Saved it as settings.json.broken and using the defaults.");
            settings = new AppSettings();
        }

        settings.Normalize();
        if (!File.Exists(path)) TrySave(settings, path);
        return settings;
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        path ??= DefaultPath;
        settings.Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, path, overwrite: true);   // never leaves a half-written file behind
    }

    private static void TrySave(AppSettings settings, string path)
    {
        try { Save(settings, path); }
        catch (Exception ex) { Log.Warn($"Could not write {path}: {ex.Message}"); }
    }

    /// <summary>A deep copy (the Settings window edits a copy, so Cancel really cancels).</summary>
    public static AppSettings Clone(AppSettings s) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, Json), Json)!;
}
