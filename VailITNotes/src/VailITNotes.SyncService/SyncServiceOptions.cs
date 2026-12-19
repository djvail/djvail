namespace VailITNotes.SyncService;

/// <summary>The "Sync" section of appsettings.json.</summary>
public sealed class SyncServiceOptions
{
    public string DataFolder { get; set; } = "";
    public int Port { get; set; } = 5443;
    public string ListenAddress { get; set; } = "*";
    public string CertificatePath { get; set; } = "";
    public string CertificatePassword { get; set; } = "";
    public int RevisionsToKeep { get; set; } = 200;
    public int DeletedRetentionDays { get; set; } = 90;
    public int MaxNoteKB { get; set; } = 10240;
    public int AuthAttemptsPerMinute { get; set; } = 10;

    public string ResolvedDataFolder =>
        !string.IsNullOrWhiteSpace(DataFolder)
            ? Environment.ExpandEnvironmentVariables(DataFolder)
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VailITNotesSync")
                : Path.Combine(AppContext.BaseDirectory, "data");

    public string DatabasePath => Path.Combine(ResolvedDataFolder, "sync.db");
}
