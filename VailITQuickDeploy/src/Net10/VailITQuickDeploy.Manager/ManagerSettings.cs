using System.ComponentModel;
using System.Text.Json;
using VailITQuickDeploy.Core;

namespace VailITQuickDeploy.Manager;

/// <summary>The manager's own settings (server list, folders). Saved in %APPDATA%\VailITQuickDeploy\manager.json.</summary>
public sealed class ManagerSettings
{
    [Browsable(false)] public List<string> Servers { get; set; } = [];
    [Description("Folder holding the service files (VailITQuickDeploy.exe ...) that 'Install / upgrade' copies to the servers.")]
    public string PackageFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "ServicePackage");
    [Description("Where the service is installed on each server.")]
    public string InstallFolder { get; set; } = AppInfo.DefaultInstallFolder;
    [Description("The service's data folder on each server (fixed by the service: C:\\ProgramData\\VailITQuickDeploy).")]
    public string RemoteDataFolder { get; set; } = @"C:\ProgramData\VailITQuickDeploy";
    [Browsable(false)] public string LastConfigPath { get; set; } = "";
    [Description("How many servers are worked on at the same time.")]
    public int MaxParallel { get; set; } = 8;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.ProductName, "manager.json");

    public static ManagerSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<ManagerSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return new ManagerSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
