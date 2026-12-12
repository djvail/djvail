using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VailITTopUsage.Configuration;

// Every setting VailITTopUsage has. The Settings window (a PropertyGrid) shows these classes
// directly: [Category] groups them, [Description] is the help text at the bottom of the window,
// and [DefaultValue] makes changed values show in bold. Full reference: docs/03-Configuration.md.
//
// The defaults below are the recommended "version 1" values. They are used whenever a setting is
// missing from settings.json, so deleting the file returns everything to these values.

/// <summary>What the app measures memory by.</summary>
public enum MemoryMeasure
{
    /// <summary>RAM used only by the process (Task Manager's "Memory" column). Recommended.</summary>
    PrivateWorkingSet,
    /// <summary>All RAM the process touches, including shared DLL pages.</summary>
    WorkingSet,
    /// <summary>Memory committed by the process, in RAM or in the page file.</summary>
    PrivateBytes,
}

/// <summary>When VailITTopUsage asks Windows for administrator rights.</summary>
public enum ElevationMode
{
    /// <summary>Never. Runs as a standard user (recommended).</summary>
    StandardUser,
    /// <summary>Only when a feature that needs it (per-app network) is turned on.</summary>
    WhenNeeded,
    /// <summary>Always start as administrator (a UAC prompt each time it starts).</summary>
    Always,
}

/// <summary>Report file types.</summary>
[Flags]
public enum ReportFormats
{
    None = 0,
    /// <summary>One self-contained web page with interactive charts.</summary>
    Html = 1,
    /// <summary>A printable PDF with the same charts.</summary>
    Pdf = 2,
    /// <summary>Spreadsheet-ready data (two CSV files).</summary>
    Csv = 4,
    All = Html | Pdf | Csv,
}

/// <summary>The value an alert rule watches.</summary>
public enum AlertMetric
{
    /// <summary>CPU % of one app (all its processes together), as a share of the whole machine.</summary>
    AppCpuPercent,
    /// <summary>Memory of one app, in MB.</summary>
    AppMemoryMB,
    /// <summary>Disk and file I/O of one app (read + write), in MB/s.</summary>
    AppIoMBps,
    /// <summary>Network traffic of one app (sent + received), in MB/s. Needs per-app network.</summary>
    AppNetworkMBps,
    /// <summary>Total CPU % of the machine.</summary>
    SystemCpuPercent,
    /// <summary>Memory in use on the machine, as a % of installed RAM.</summary>
    SystemMemoryPercent,
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class GeneralSettings
{
    [Category("Startup"), DefaultValue(true)]
    [Description("Start VailITTopUsage when you sign in to Windows.")]
    public bool StartWithWindows { get; set; } = true;

    [Category("Startup"), DefaultValue(true)]
    [Description("Start hidden in the notification area (system tray) instead of opening the window.")]
    public bool StartMinimized { get; set; } = true;

    [Category("Window"), DefaultValue(true)]
    [Description("Closing the window (X) hides it to the tray and keeps recording. Use File > Exit or the tray menu to quit.")]
    public bool CloseToTray { get; set; } = true;

    [Category("Window"), DefaultValue(true)]
    [Description("Show the current total CPU % as a small bar in the tray icon.")]
    public bool CpuInTrayIcon { get; set; } = true;

    [Category("Administrator"), DefaultValue(ElevationMode.StandardUser)]
    [Description("StandardUser (recommended): never asks for admin rights. CPU, memory and disk I/O of every app are still read. " +
                 "WhenNeeded: asks for admin rights only if PerAppNetwork is on. Always: always starts as administrator.")]
    public ElevationMode Elevation { get; set; } = ElevationMode.StandardUser;

    [Category("Light footprint"), DefaultValue(true)]
    [Description("Ask Windows to run VailITTopUsage in 'efficiency mode' (low priority, power-saving CPU scheduling). Windows 11 shows a leaf icon in Task Manager.")]
    public bool EfficiencyMode { get; set; } = true;

    [Category("Light footprint"), DefaultValue(true)]
    [Description("Give unused memory back to Windows when the window is hidden to the tray.")]
    public bool TrimMemoryWhenHidden { get; set; } = true;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class SamplingSettings
{
    [DefaultValue(2)]
    [Description("Seconds between readings while the window is open (1-60).")]
    public int VisibleIntervalSeconds { get; set; } = 2;

    [DefaultValue(15)]
    [Description("Seconds between readings while the window is hidden or minimised (5-300). Higher = even lighter. " +
                 "CPU % and I/O are worked out from Windows' running totals, so nothing is missed between readings.")]
    public int HiddenIntervalSeconds { get; set; } = 15;

    [DefaultValue(MemoryMeasure.PrivateWorkingSet)]
    [Description("How memory is measured. PrivateWorkingSet matches Task Manager's Memory column.")]
    public MemoryMeasure Memory { get; set; } = MemoryMeasure.PrivateWorkingSet;

    [DefaultValue(true)]
    [Description("Add up all processes with the same program name (e.g. every chrome.exe) into one app.")]
    public bool GroupByApp { get; set; } = true;

    [DefaultValue(true)]
    [Description("Show programs by their description (e.g. 'Google Chrome') instead of the file name, where Windows allows reading it.")]
    public bool FriendlyNames { get; set; } = true;

    [DefaultValue(20)]
    [Description("How many apps the live table shows.")]
    public int TopAppsShown { get; set; } = 20;

    [DefaultValue(10)]
    [Description("How many minutes of history the live trend charts show (1-120).")]
    public int TrendMinutes { get; set; } = 10;

    [Description("Programs to leave out completely (file name without .exe, case-insensitive).")]
    public List<string> ExcludeApps { get; set; } = [];
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class NetworkSettings
{
    [DefaultValue(false)]
    [Description("Measure network traffic for each app (uses Windows event tracing). NEEDS ADMINISTRATOR RIGHTS " +
                 "(set General > Elevation to WhenNeeded or Always) and costs a little CPU on very busy networks. " +
                 "The machine's total network traffic is always shown.")]
    public bool PerAppNetwork { get; set; }

    [Description("Network adapters to leave out of the totals (name contains, case-insensitive).")]
    public List<string> ExcludeAdapters { get; set; } = ["Loopback", "isatap", "Teredo", "Bluetooth"];
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class HistorySettings
{
    [DefaultValue(true)]
    [Description("Keep a per-minute history of the busiest apps in the background, for reports.")]
    public bool Enabled { get; set; } = true;

    [DefaultValue("")]
    [Description(@"Where the database, reports and log live. Empty = %LocalAppData%\VailITTopUsage. Environment variables are expanded.")]
    public string DataFolder { get; set; } = "";

    [DefaultValue(15)]
    [Description("Each minute, this many top apps by CPU, by memory and by I/O are stored (the three lists are combined). The rest are added together as '(other apps)'.")]
    public int AppsPerMinute { get; set; } = 15;

    [DefaultValue(14)]
    [Description("Days to keep the per-minute history (0 = forever). About 2-3 MB per day. Older periods are reported from the hourly summary.")]
    public int MinuteKeepDays { get; set; } = 14;

    [DefaultValue(365)]
    [Description("Days to keep the per-hour summary, used for long reports (0 = forever). About 30 MB per year.")]
    public int HourKeepDays { get; set; } = 365;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class ReportSettings
{
    [DefaultValue("")]
    [Description(@"Folder for reports. Empty = <DataFolder>\Reports.")]
    public string Folder { get; set; } = "";

    [DefaultValue(ReportFormats.All)]
    [Description("File types ticked by default in the Generate Report window.")]
    public ReportFormats DefaultFormats { get; set; } = ReportFormats.All;

    [DefaultValue(15)]
    [Description("How many apps appear in the report charts and tables (5-40).")]
    public int TopApps { get; set; } = 15;

    [DefaultValue("Vail IT")]
    [Description("Shown in the report header.")]
    public string CompanyName { get; set; } = "Vail IT";

    [DefaultValue("Letter")]
    [Description("PDF page size: Letter or A4.")]
    public string PageSize { get; set; } = "Letter";

    [DefaultValue(true)]
    [Description("Open the HTML report in your browser when it is created.")]
    public bool OpenWhenDone { get; set; } = true;

    [DefaultValue(false)]
    [Description("Create a report for the previous day automatically, shortly after midnight.")]
    public bool AutoDailyReport { get; set; }

    [DefaultValue(90)]
    [Description("Days to keep report files in the reports folder (0 = forever).")]
    public int KeepDays { get; set; } = 90;
}

/// <summary>One alert: "when METRIC of APP is over THRESHOLD for SECONDS, tell me".</summary>
[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class AlertRule
{
    [DefaultValue(true), Description("Turn this rule on or off.")]
    public bool Enabled { get; set; } = true;

    [DefaultValue("New rule"), Description("A name shown in the notification.")]
    public string Name { get; set; } = "New rule";

    [DefaultValue(AlertMetric.AppCpuPercent), Description("What to watch.")]
    public AlertMetric Metric { get; set; } = AlertMetric.AppCpuPercent;

    [DefaultValue("*"), Description("For App* metrics: the app's file name without .exe (e.g. chrome), or * for any app. Ignored for System* metrics.")]
    public string App { get; set; } = "*";

    [DefaultValue(80.0), Description("Alert when the value is above this (%, MB or MB/s depending on Metric).")]
    public double Threshold { get; set; } = 80;

    [DefaultValue(120), Description("The value must stay above the threshold this many seconds before alerting.")]
    public int ForSeconds { get; set; } = 120;

    [DefaultValue(30), Description("After alerting, wait this many minutes before alerting again for the same rule and app.")]
    public int CooldownMinutes { get; set; } = 30;

    [DefaultValue(true), Description("Show a Windows notification.")]
    public bool Notify { get; set; } = true;

    public override string ToString() => $"{(Enabled ? "" : "(off) ")}{Name}: {Metric} {App} > {Threshold} for {ForSeconds}s";
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class AlertSettings
{
    [DefaultValue(false)]
    [Description("Master switch for alerts. No rules are set up by default: add them in Rules.")]
    public bool Enabled { get; set; }

    [Description("The alert rules. Click ... to add, change or remove rules.")]
    public List<AlertRule> Rules { get; set; } = [];

    public override string ToString() => Enabled ? $"On, {Rules.Count(r => r.Enabled)} rule(s)" : "Off";
}

/// <summary>The whole settings file.</summary>
public sealed class AppSettings
{
    [Category("1. General"), DisplayName("General"), Description("Startup, window, administrator rights and footprint.")]
    public GeneralSettings General { get; set; } = new();

    [Category("2. Sampling"), DisplayName("Sampling"), Description("How often and how readings are taken.")]
    public SamplingSettings Sampling { get; set; } = new();

    [Category("3. Network"), DisplayName("Network"), Description("Network measurement.")]
    public NetworkSettings Network { get; set; } = new();

    [Category("4. History"), DisplayName("History"), Description("The background history used by reports.")]
    public HistorySettings History { get; set; } = new();

    [Category("5. Reports"), DisplayName("Reports"), Description("Report output.")]
    public ReportSettings Reports { get; set; } = new();

    [Category("6. Alerts"), DisplayName("Alerts"), Description("Optional notifications when usage is high.")]
    public AlertSettings Alerts { get; set; } = new();

    // ---- Derived values (not saved) ----

    [Browsable(false), JsonIgnore]
    public string ResolvedDataFolder => string.IsNullOrWhiteSpace(History.DataFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VailITTopUsage")
        : Path.GetFullPath(Environment.ExpandEnvironmentVariables(History.DataFolder));

    [Browsable(false), JsonIgnore]
    public string DatabasePath => Path.Combine(ResolvedDataFolder, "VailITTopUsage.db");

    [Browsable(false), JsonIgnore]
    public string ReportsFolder => string.IsNullOrWhiteSpace(Reports.Folder)
        ? Path.Combine(ResolvedDataFolder, "Reports")
        : Path.GetFullPath(Environment.ExpandEnvironmentVariables(Reports.Folder));

    [Browsable(false), JsonIgnore]
    public string LogFolder => Path.Combine(ResolvedDataFolder, "Logs");

    /// <summary>True if the settings say the app should be running as administrator.</summary>
    [Browsable(false), JsonIgnore]
    public bool WantsAdministrator => General.Elevation == ElevationMode.Always
        || (General.Elevation == ElevationMode.WhenNeeded && Network.PerAppNetwork);

    /// <summary>Puts every number back inside a sensible range (a typo can't make the app heavy).</summary>
    public void Normalize()
    {
        Sampling.VisibleIntervalSeconds = Math.Clamp(Sampling.VisibleIntervalSeconds, 1, 60);
        Sampling.HiddenIntervalSeconds = Math.Clamp(Sampling.HiddenIntervalSeconds, 5, 300);
        Sampling.TopAppsShown = Math.Clamp(Sampling.TopAppsShown, 5, 100);
        Sampling.TrendMinutes = Math.Clamp(Sampling.TrendMinutes, 1, 120);
        Sampling.ExcludeApps ??= [];
        Network.ExcludeAdapters ??= [];
        History.AppsPerMinute = Math.Clamp(History.AppsPerMinute, 5, 200);
        History.MinuteKeepDays = Math.Max(0, History.MinuteKeepDays);
        History.HourKeepDays = Math.Max(0, History.HourKeepDays);
        Reports.TopApps = Math.Clamp(Reports.TopApps, 5, 40);
        Reports.KeepDays = Math.Max(0, Reports.KeepDays);
        Alerts.Rules ??= [];
        foreach (var r in Alerts.Rules)
        {
            r.ForSeconds = Math.Max(0, r.ForSeconds);
            r.CooldownMinutes = Math.Max(0, r.CooldownMinutes);
            r.App = string.IsNullOrWhiteSpace(r.App) ? "*" : r.App.Trim();
        }
    }
}
