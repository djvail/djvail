namespace VailITSystemAudit.Configuration;

/// <summary>
/// All settings, bound from the "Audit" section of appsettings.json.
/// File exclusions and repeat-summary settings are re-read while the service runs;
/// event-log (logon / update) settings take effect at the next service start.
/// </summary>
public sealed class AuditOptions
{
    public const string SectionName = "Audit";

    /// <summary>Root folder for data, daily logs and reports. Environment variables are expanded.</summary>
    public string DataFolder { get; set; } = @"%ProgramData%\VailITSystemAudit";

    /// <summary>Where reports are written. Empty = &lt;DataFolder&gt;\Reports.</summary>
    public string ReportFolder { get; set; } = "";

    /// <summary>Name shown in reports and archive names. Empty = this computer's name.</summary>
    public string ServerName { get; set; } = "";

    /// <summary>How often summaries, reports, archive copies and cleanup run.</summary>
    public int MaintenanceIntervalMinutes { get; set; } = 60;

    /// <summary>How often captured events are written to disk.</summary>
    public int FlushIntervalSeconds { get; set; } = 5;

    public FileMonitoringOptions FileMonitoring { get; set; } = new();
    public RepeatSummaryOptions RepeatSummary { get; set; } = new();
    public LogonOptions Logons { get; set; } = new();
    public FileShareOptions FileShares { get; set; } = new();
    public UpdateOptions Updates { get; set; } = new();
    public RetentionOptions Retention { get; set; } = new();
    public ReportOptions Reports { get; set; } = new();
    public ArchiveOptions Archive { get; set; } = new();

    public string ResolvedDataFolder => Expand(DataFolder);
    public string ResolvedReportFolder =>
        string.IsNullOrWhiteSpace(ReportFolder) ? Path.Combine(ResolvedDataFolder, "Reports") : Expand(ReportFolder);
    public string ResolvedServerName => string.IsNullOrWhiteSpace(ServerName) ? Environment.MachineName : ServerName.Trim();

    public string DailyDataFolder => Path.Combine(ResolvedDataFolder, "Data", "Daily");
    public string SummaryDatabasePath => Path.Combine(ResolvedDataFolder, "Data", "summary.db");
    public string DailyLogFolder => Path.Combine(ResolvedDataFolder, "Logs", "Daily");
    public string ArchiveFolder => Path.Combine(ResolvedReportFolder, "Archives");

    internal static string Expand(string path) => Environment.ExpandEnvironmentVariables(path ?? "").Trim();
}

public sealed class FileMonitoringOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>ETW session name. Use "NT Kernel Logger" on Windows 7 / Server 2008 R2.</summary>
    public string SessionName { get; set; } = "VailITSystemAudit-Kernel";

    /// <summary>ETW buffer size in MB. Small keeps memory low; raise it if events are being lost.</summary>
    public int EtwBufferSizeMB { get; set; } = 8;

    /// <summary>Only watch under these folders. Empty = every local drive.</summary>
    public List<string> IncludedPaths { get; set; } = [];

    /// <summary>Folders (and everything under them) to ignore. Environment variables are expanded.</summary>
    public List<string> ExcludedFolders { get; set; } = [];

    /// <summary>Wildcard patterns (* and ?) matched against the full path, e.g. *\AppData\Local\Temp\*.</summary>
    public List<string> ExcludedPathPatterns { get; set; } = [];

    /// <summary>File types to ignore, e.g. ".tmp".</summary>
    public List<string> ExcludedExtensions { get; set; } = [];

    /// <summary>Process names to ignore, e.g. "SearchIndexer.exe". Wildcards allowed.</summary>
    public List<string> ExcludedProcesses { get; set; } = [];

    /// <summary>Record folder creation/deletion as well as files.</summary>
    public bool TrackDirectories { get; set; } = false;

    /// <summary>Drop writes by the "System" process (PID 4); these are mostly the cache flushing other programs' writes.</summary>
    public bool IgnoreSystemProcessWrites { get; set; } = true;

    /// <summary>Several writes to one file by one process within this many seconds count as one "Modified".</summary>
    public int WriteCoalesceSeconds { get; set; } = 2;

    /// <summary>Maximum events waiting to be processed. Extra events are counted and dropped, never blocking Windows.</summary>
    public int QueueCapacity { get; set; } = 20000;
}

public sealed class RepeatSummaryOptions
{
    /// <summary>Same action on the same file by the same process and user this many times in the window → one summary row. 0/1 = off.</summary>
    public int Threshold { get; set; } = 5;

    /// <summary>Length of the summary window.</summary>
    public int WindowMinutes { get; set; } = 15;

    /// <summary>Upper limit on (process, user, file, action) combinations held in memory.</summary>
    public int MaxTrackedKeys { get; set; } = 50000;
}

public sealed class LogonOptions
{
    public bool Enabled { get; set; } = true;

    // Lists start empty here on purpose: the settings binder ADDS to a list, so defaults belong in appsettings.json.

    /// <summary>Logon types recorded for logon/logoff: 2 interactive, 3 network, 7 unlock, 10 remote desktop, 11 cached. Empty = all.</summary>
    public List<int> LogonTypes { get; set; } = [];

    /// <summary>Logon types recorded for failed logons (include 3, network, to catch password guessing). Empty = all.</summary>
    public List<int> FailedLogonTypes { get; set; } = [];

    public bool TrackLogoffs { get; set; } = true;
    public bool TrackFailedLogons { get; set; } = true;

    /// <summary>Workstation lock/unlock (4800/4801), remote desktop reconnect/disconnect (4778/4779) and Security log cleared (1102).</summary>
    public bool TrackSessionEvents { get; set; } = true;

    /// <summary>Accounts to ignore. Wildcards allowed. Machine accounts (ending in $) are ignored when IgnoreMachineAccounts is true.</summary>
    public List<string> IgnoredAccounts { get; set; } = [];

    public bool IgnoreMachineAccounts { get; set; } = true;

    /// <summary>On first start, read this many days of existing logon history.</summary>
    public int InitialLookbackDays { get; set; } = 1;
}

/// <summary>
/// Network share access from the Security log (event 5145, "Detailed File Share" auditing).
/// Gives the REMOTE user for changes made through SMB shares, which ETW can only attribute to "System".
/// </summary>
public sealed class FileShareOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Record share requests that were refused (access denied).</summary>
    public bool TrackDenied { get; set; } = true;

    /// <summary>Record requests on folders as well as files.</summary>
    public bool TrackDirectories { get; set; } = false;

    /// <summary>Share names to ignore, e.g. "IPC$", "SYSVOL". Wildcards allowed.</summary>
    public List<string> IgnoredShares { get; set; } = [];

    /// <summary>Accounts to ignore. Wildcards allowed.</summary>
    public List<string> IgnoredAccounts { get; set; } = [];

    public bool IgnoreMachineAccounts { get; set; } = true;
}

public sealed class UpdateOptions
{
    public bool Enabled { get; set; } = true;
    public bool TrackWindowsUpdate { get; set; } = true;
    public bool TrackDrivers { get; set; } = true;
    public bool TrackSoftware { get; set; } = true;

    /// <summary>On first start, read this many days of existing update history.</summary>
    public int InitialLookbackDays { get; set; } = 30;
}

public sealed class RetentionOptions
{
    /// <summary>Daily detail files, daily CSV logs and daily summaries. 0 = keep forever.</summary>
    public int DailyDays { get; set; } = 90;
    public int WeeklyDays { get; set; } = 365;
    public int MonthlyDays { get; set; } = 1095;
    public int QuarterlyDays { get; set; } = 0;
    public int AnnualDays { get; set; } = 0;

    /// <summary>Generated reports and local archive zips. 0 = keep forever.</summary>
    public int ReportDays { get; set; } = 0;
}

public sealed class ReportOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Rows shown in each "top" table of the HTML report. CSV files always contain every row.</summary>
    public int TopN { get; set; } = 50;

    public bool WriteCsv { get; set; } = true;

    /// <summary>Also write each day's detail as CSV files under Logs\Daily.</summary>
    public bool WriteDailyCsv { get; set; } = true;

    public DayOfWeek WeekStartsOn { get; set; } = DayOfWeek.Monday;

    /// <summary>1 = calendar quarters/years. Otherwise the month the fiscal year starts.</summary>
    public int FiscalYearStartMonth { get; set; } = 1;
}

public sealed class ArchiveOptions
{
    /// <summary>Zip each quarter's monthly + quarterly reports and copy them to NetworkFolder.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>UNC folder on the audit server, e.g. \\auditserver\Audit$. Empty = keep the zip locally only.</summary>
    public string NetworkFolder { get; set; } = "";

    /// <summary>Put the zip in a sub-folder named after this server.</summary>
    public bool CreateServerSubfolder { get; set; } = true;
}
