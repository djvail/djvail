namespace VailITNetInfo.Gui;

/// <summary>
/// Remembers the window's choices between runs, in a small "key=value" text file:
/// %LOCALAPPDATA%\VailITNetInfo\window.settings. Command-line runs never read it.
/// </summary>
public sealed class GuiSettings
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VailITNetInfo", "window.settings");

    public string? LastFolder { get; set; }
    public string? Name { get; set; }
    public int FormatIndex { get; set; }
    public bool ChangesOnly { get; set; } = true;
    public bool History { get; set; }
    public bool ChangeLog { get; set; } = true;

    public static GuiSettings Load()
    {
        var settings = new GuiSettings();
        try
        {
            if (!File.Exists(FilePath))
                return settings;
            var values = File.ReadAllLines(FilePath)
                .Select(line => line.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);

            settings.LastFolder = values.GetValueOrDefault(nameof(LastFolder));
            settings.Name = values.GetValueOrDefault(nameof(Name));
            settings.FormatIndex = int.TryParse(values.GetValueOrDefault(nameof(FormatIndex)), out var i) ? i : 0;
            settings.ChangesOnly = values.GetValueOrDefault(nameof(ChangesOnly)) != "False";
            settings.History = values.GetValueOrDefault(nameof(History)) == "True";
            settings.ChangeLog = values.GetValueOrDefault(nameof(ChangeLog)) != "False";
        }
        catch (Exception)
        {
            // A damaged settings file just means defaults.
        }
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath,
            [
                $"{nameof(LastFolder)}={LastFolder}",
                $"{nameof(Name)}={Name}",
                $"{nameof(FormatIndex)}={FormatIndex}",
                $"{nameof(ChangesOnly)}={ChangesOnly}",
                $"{nameof(History)}={History}",
                $"{nameof(ChangeLog)}={ChangeLog}",
            ]);
        }
        catch (Exception)
        {
            // Not being able to remember settings is not worth an error message.
        }
    }
}
