using System.Text.Json;
using System.Text.Json.Serialization;

namespace VailITOrganizeIT.Core;

/// <summary>A record of one Organize run: every file it moved, so the run can be undone.</summary>
public sealed class OrganizeJournal
{
    public string Id { get; set; } = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    public string Root { get; set; } = "";
    public DateTime When { get; set; }
    public DateTime? UndoneAt { get; set; }
    public List<JournalEntry> Entries { get; set; } = [];
    public List<string> CreatedFolders { get; set; } = [];
}

public sealed class JournalEntry
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>
/// Keeps the journals as one JSON file per run in a folder (by default
/// %LOCALAPPDATA%\VailITOrganizeIT\History).
/// </summary>
public sealed class HistoryStore(string folder)
{
    public string Folder { get; } = folder;

    public static string DefaultFolder =>
        Path.Combine(AppSettings.DataFolder, "History");

    public void Save(OrganizeJournal journal)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, journal.Id + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(journal, CoreJson.Default.OrganizeJournal));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Every run, newest first. Damaged files are skipped.</summary>
    public List<OrganizeJournal> Load()
    {
        var journals = new List<OrganizeJournal>();
        if (!Directory.Exists(Folder))
            return journals;
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                var journal = JsonSerializer.Deserialize(File.ReadAllText(file), CoreJson.Default.OrganizeJournal);
                if (journal is not null)
                    journals.Add(journal);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return [.. journals.OrderByDescending(j => j.When)];
    }

    public void Delete(OrganizeJournal journal)
    {
        var path = Path.Combine(Folder, journal.Id + ".json");
        if (File.Exists(path))
            File.Delete(path);
    }
}

/// <summary>
/// The app's settings in %LOCALAPPDATA%\VailITOrganizeIT\settings.json: the categories, and the
/// window's last choices.
/// </summary>
public sealed class AppSettings
{
    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VailITOrganizeIT");

    public static string DefaultPath => Path.Combine(DataFolder, "settings.json");

    public List<Category> Categories { get; set; } = CategoryCatalog.DefaultCategories();
    public string? LastFolder { get; set; }
    public bool IncludeSubfolders { get; set; }
    public Grouping Grouping { get; set; } = Grouping.Category;
    public KeepRule KeepRule { get; set; } = KeepRule.BestName;
    public int OldInstallerDays { get; set; } = 30;
    public int OldFileDays { get; set; } = 365;
    public long LargeFileMegabytes { get; set; } = 1024;

    public CategoryCatalog Catalog() => new(Categories);

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJson.Default.AppSettings);
                if (settings is not null)
                {
                    if (settings.Categories.Count == 0)
                        settings.Categories = CategoryCatalog.DefaultCategories();
                    return settings;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged settings file just means defaults.
        }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, CoreJson.Default.AppSettings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember settings is not worth an error message.
        }
    }
}

/// <summary>Source-generated JSON (fast, and no reflection).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(OrganizeJournal))]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class CoreJson : JsonSerializerContext;
