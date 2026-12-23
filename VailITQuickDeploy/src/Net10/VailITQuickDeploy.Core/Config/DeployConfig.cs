using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VailITQuickDeploy.Core.Config;

// The attributes ([Category], [Description], [PasswordPropertyText] ...) are only used by the
// manager's PropertyGrid. They do not affect the JSON.
// Enum values are stored as numbers; both editions use the same numbers, so the files are shared.

public enum ScriptType { None = 0, Batch = 1, PowerShell = 2, PowerShellCore = 3 }

public enum ExecutionMode
{
    /// <summary>The script and the SQL script start at the same time.</summary>
    Parallel = 0,
    /// <summary>The script runs first; the SQL script runs only if the script succeeded.</summary>
    ScriptThenSql = 1,
}

public enum ScheduleMode { Manual = 0, OnServiceStart = 1, Interval = 2, Daily = 3 }

public enum SqlAuthMode
{
    /// <summary>Windows authentication as the job's Run-As user (or the service account if none is set).</summary>
    Windows = 0,
    /// <summary>A SQL Server login (user name and password).</summary>
    SqlLogin = 1,
}

public enum LogonKind { Batch = 0, Interactive = 1, Service = 2 }

public enum NetInfoFormat { Text = 0, Json = 1, Both = 2 }

/// <summary>The whole configuration. Stored encrypted in config.vqd.</summary>
public sealed class DeployConfig
{
    public int FormatVersion { get; set; } = 1;
    public string ConfigName { get; set; } = "Default";
    public string Description { get; set; } = "";
    public List<DeployJob> Jobs { get; set; } = [];
    public NetworkInfoSettings NetworkInfo { get; set; } = new();
}

/// <summary>One job: a batch/PowerShell script and/or a SQL script, run as a given user.</summary>
public sealed class DeployJob
{
    [Browsable(false)] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [Category("1. Job"), Description("A name for this job. Used in logs and on the command line (--job).")]
    public string Name { get; set; } = "New job";

    [Category("1. Job"), DefaultValue(true), Description("Disabled jobs are never run.")]
    public bool Enabled { get; set; } = true;

    [Category("1. Job"), Description("Comma-separated computer names this job applies to. Leave empty for every server.")]
    public string TargetComputers { get; set; } = "";

    [Category("1. Job"), Description("Parallel: the script and the SQL script start at the same time. ScriptThenSql: SQL only runs if the script succeeds.")]
    public ExecutionMode Mode { get; set; } = ExecutionMode.Parallel;

    [Category("2. When"), TypeConverter(typeof(ExpandableObjectConverter)), Description("When the service runs this job by itself.")]
    public JobSchedule Schedule { get; set; } = new();

    [Category("3. Run as"), TypeConverter(typeof(ExpandableObjectConverter)), Description("The Windows account the script (and Windows-authenticated SQL) runs under. Leave the user name empty to use the service account (LocalSystem).")]
    public RunAsAccount RunAs { get; set; } = new();

    [Category("4. Script"), TypeConverter(typeof(ExpandableObjectConverter)), Description("The batch or PowerShell script.")]
    public ScriptStep Script { get; set; } = new();

    [Category("5. SQL"), TypeConverter(typeof(ExpandableObjectConverter)), Description("An optional SQL script.")]
    public SqlStep Sql { get; set; } = new();

    public bool AppliesTo(string computerName)
    {
        if (string.IsNullOrWhiteSpace(TargetComputers)) return true;
        return TargetComputers.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(t => string.Equals(t, computerName, StringComparison.OrdinalIgnoreCase));
    }

    public override string ToString() => Enabled ? Name : $"{Name} (disabled)";
}

public sealed class JobSchedule
{
    [Description("Manual: only when started from the manager or the command line. OnServiceStart, Interval or Daily: the service runs it by itself.")]
    public ScheduleMode Mode { get; set; } = ScheduleMode.Manual;

    [Description("For Interval: minutes between runs.")]
    public int IntervalMinutes { get; set; } = 60;

    [Description("For Daily: local time of day, HH:mm (24-hour).")]
    public string DailyTime { get; set; } = "02:00";

    public override string ToString() => Mode switch
    {
        ScheduleMode.Interval => $"Every {IntervalMinutes} min",
        ScheduleMode.Daily => $"Daily at {DailyTime}",
        _ => Mode.ToString(),
    };
}

public sealed class RunAsAccount
{
    [Description("Domain (or computer name, or '.') of the account. Can be left empty if the user name is DOMAIN\\user or user@domain.")]
    public string Domain { get; set; } = "";

    [Description("User name. Leave empty to run as the service account.")]
    public string UserName { get; set; } = "";

    [PasswordPropertyText(true), Description("The account's password. Stored only inside the encrypted configuration.")]
    public string Password { get; set; } = "";

    [Description("Batch (default) needs the 'Log on as a batch job' right; Interactive needs 'Allow log on locally'. If Batch is refused, Interactive is tried.")]
    public LogonKind LogonType { get; set; } = LogonKind.Batch;

    [JsonIgnore, Browsable(false)]
    public bool IsSet => !string.IsNullOrWhiteSpace(UserName);

    /// <summary>Splits DOMAIN\user and user@domain into (domain, user).</summary>
    public (string? Domain, string User) Resolve()
    {
        string user = UserName.Trim();
        int slash = user.IndexOf('\\');
        if (slash > 0) return (user[..slash], user[(slash + 1)..]);
        if (user.Contains('@')) return (null, user);   // UPN: LogonUser wants domain = null
        return (string.IsNullOrWhiteSpace(Domain) ? "." : Domain.Trim(), user);
    }

    public override string ToString() => IsSet ? (string.IsNullOrWhiteSpace(Domain) ? UserName : $"{Domain}\\{UserName}") : "(service account)";
}

public sealed class ScriptStep
{
    [Description("None, Batch (.cmd/.bat via cmd.exe), PowerShell (Windows PowerShell 5.1) or PowerShellCore (pwsh.exe 7+).")]
    public ScriptType Type { get; set; } = ScriptType.None;

    [Description("Full path of the script file, local or UNC (\\\\server\\share\\script.ps1). Leave empty to use the inline script (Script tab).")]
    public string Path { get; set; } = "";

    [Browsable(false)]
    public string Inline { get; set; } = "";

    [Description("Arguments passed to the script.")]
    public string Arguments { get; set; } = "";

    [Description("Working folder. Empty = the script's folder (or C:\\Windows\\System32 for inline scripts).")]
    public string WorkingDirectory { get; set; } = "";

    [Description("Stop the script (and everything it started) after this many minutes. 0 = no limit.")]
    public int TimeoutMinutes { get; set; } = 30;

    [JsonIgnore, Browsable(false)]
    public bool IsSet => Type != ScriptType.None && (!string.IsNullOrWhiteSpace(Path) || !string.IsNullOrWhiteSpace(Inline));

    public override string ToString() => !IsSet ? "(none)" : $"{Type}: {(string.IsNullOrWhiteSpace(Path) ? "inline" : Path)}";
}

public sealed class SqlStep
{
    [Description("Run a SQL script as part of this job.")]
    public bool Enabled { get; set; }

    [Description("SQL Server instance, e.g. localhost, .\\SQLEXPRESS, sql01.contoso.com,1433.")]
    public string Server { get; set; } = "localhost";

    public string Database { get; set; } = "master";

    [Description("Windows: as the job's Run-As user (or the service account). SqlLogin: the SQL user name and password below.")]
    public SqlAuthMode Authentication { get; set; } = SqlAuthMode.Windows;

    [Description("For SqlLogin.")]
    public string SqlUserName { get; set; } = "";

    [PasswordPropertyText(true), Description("For SqlLogin. Stored only inside the encrypted configuration.")]
    public string SqlPassword { get; set; } = "";

    [Description("Full path of a .sql file (local or UNC). Leave empty to use the inline SQL (SQL tab). 'GO' lines split batches.")]
    public string ScriptPath { get; set; } = "";

    [Browsable(false)]
    public string Inline { get; set; } = "";

    [Description("Encrypt the connection.")]
    public bool Encrypt { get; set; } = true;

    [Description("Accept the server's certificate without validating it (typical for internal servers with self-signed certificates).")]
    public bool TrustServerCertificate { get; set; } = true;

    [Description("Seconds each batch may run. 0 = no limit.")]
    public int CommandTimeoutSeconds { get; set; } = 600;

    [Description("Stop at the first batch that fails.")]
    public bool StopOnError { get; set; } = true;

    [JsonIgnore, Browsable(false)]
    public bool IsSet => Enabled && (!string.IsNullOrWhiteSpace(ScriptPath) || !string.IsNullOrWhiteSpace(Inline));

    public override string ToString() => !Enabled ? "(none)" : $"{Server}/{Database} ({Authentication})";
}

/// <summary>Collection of the computer's network settings.</summary>
public sealed class NetworkInfoSettings
{
    [Category("Schedule"), Description("Let the service collect network settings by itself.")]
    public bool Enabled { get; set; } = true;

    [Category("Schedule"), Description("Collect when the service starts.")]
    public bool RunOnServiceStart { get; set; } = true;

    [Category("Schedule"), Description("Minutes between collections (1440 = daily). 0 = only at service start / on request.")]
    public int IntervalMinutes { get; set; } = 1440;

    [Category("Output"), Description("Folder to save to: a local folder or a network share (\\\\server\\share\\NetInfo). Empty = C:\\ProgramData\\VailITQuickDeploy\\NetInfo. The service writes to shares as the computer account (DOMAIN\\SERVER$).")]
    public string OutputFolder { get; set; } = "";

    [Category("Output"), Description("File name without extension. Tokens: {ComputerName}, {Date}, {Time}. Default: the device name.")]
    public string FileName { get; set; } = "{ComputerName}";

    [Category("Output")]
    public NetInfoFormat Format { get; set; } = NetInfoFormat.Both;

    [Category("Output"), Description("Also add the full 'ipconfig /all' output to the text file.")]
    public bool IncludeIpconfigAll { get; set; } = true;

    [Category("Output"), Description("Include loopback and tunnel adapters.")]
    public bool IncludeAllAdapters { get; set; }

    [Category("Changes"), Description("Compare with the previous file and append any differences to <name>_changes.log.")]
    public bool TrackChanges { get; set; } = true;

    [Category("Changes"), Description("When something changed, also keep a dated copy in a 'history' subfolder.")]
    public bool KeepHistory { get; set; }

    public override string ToString() => Enabled ? $"Every {IntervalMinutes} min" : "Off";
}
