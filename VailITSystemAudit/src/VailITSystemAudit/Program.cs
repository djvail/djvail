// VailITSystemAudit - entry point.
//
//   VailITSystemAudit.exe                          run (as a Windows service, or in the console if started by hand)
//   VailITSystemAudit.exe console                  run in the console (Ctrl+C to stop)
//   VailITSystemAudit.exe maintenance              build summaries, reports, archives and clean up now
//   VailITSystemAudit.exe report monthly [date]    (re)write a report now: monthly | quarterly | yearly
//   VailITSystemAudit.exe archive [date]           (re)create the quarter's zip and copy it to the network folder
//   VailITSystemAudit.exe config                   show the folders and exclusions in use
//
// "--Audit:Key=value" arguments override settings, e.g. --Audit:FileMonitoring:Enabled=false

using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using VailITSystemAudit.Collection;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.EventParsing;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Reporting;
using VailITSystemAudit.Storage;
using VailITSystemAudit.Workers;

const string ServiceName = "VailITSystemAudit";

string[] positional = args.Where(a => !a.StartsWith("--")).ToArray();
string command = positional.Length > 0 ? positional[0].ToLowerInvariant() : "run";
string[] rest = positional.Skip(1).ToArray();

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,   // services start in System32; settings live next to the .exe
    Args = args.Where(a => a.StartsWith("--")).ToArray(),
});

builder.Services.AddWindowsService(o => o.ServiceName = ServiceName);
builder.Services.Configure<EventLogSettings>(s => s.SourceName = ServiceName);
builder.Services.Configure<AuditOptions>(builder.Configuration.GetSection(AuditOptions.SectionName));

builder.Services.AddSingleton(sp => new AuditStore(sp.GetRequiredService<IOptions<AuditOptions>>().Value, sp.GetService<ILogger<AuditStore>>()));
builder.Services.AddSingleton(sp =>
{
    // Never audit ourselves: our program folder, data, logs and reports are always excluded.
    var o = sp.GetRequiredService<IOptions<AuditOptions>>().Value;
    return new ExclusionProvider(o.FileMonitoring, [AppContext.BaseDirectory, o.ResolvedDataFolder, o.ResolvedReportFolder]);
});
builder.Services.AddSingleton<ProcessInfoCache>();
builder.Services.AddSingleton<AuditPipeline>();
builder.Services.AddSingleton<RollupService>();
builder.Services.AddSingleton<RetentionService>();
builder.Services.AddSingleton<ReportGenerator>();
builder.Services.AddSingleton<QuarterlyArchiver>();
builder.Services.AddSingleton<MaintenanceService>();

if (command is "run" or "console")
{
    builder.Services.AddHostedService<PipelineWorker>();
    builder.Services.AddHostedService<FileMonitorWorker>();
    builder.Services.AddHostedService<EventLogWorker>();
    builder.Services.AddHostedService<MaintenanceWorker>();
}

using var host = builder.Build();
var services = host.Services;
var options = services.GetRequiredService<IOptions<AuditOptions>>().Value;
var maintenance = services.GetRequiredService<MaintenanceService>();

switch (command)
{
    case "run":
    case "console":
        // Stay out of the way of real work.
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
        if (command == "console" || Environment.UserInteractive)
            Console.WriteLine($"VailITSystemAudit running. Data: {options.ResolvedDataFolder}. Press Ctrl+C to stop.");
        await host.RunAsync();
        return 0;

    case "maintenance":
        maintenance.RunOnce(DateTime.Now);
        Console.WriteLine("Maintenance complete.");
        return 0;

    case "report":
    {
        if (rest.Length == 0 || !Periods.TryParse(rest[0], out var type) || type is PeriodType.Day or PeriodType.Week)
        {
            Console.Error.WriteLine("Usage: VailITSystemAudit report monthly|quarterly|yearly [yyyy-MM-dd]");
            return 1;
        }
        var periods = maintenance.CurrentPeriods();
        var date = rest.Length > 1 ? DateOnly.ParseExact(rest[1], "yyyy-MM-dd", CultureInfo.InvariantCulture)
                                   : DateOnly.FromDateTime(DateTime.Now);
        // Bring summaries up to date first; a period that hasn't ended is summarised from the days finished so far.
        var start = periods.Start(type, date);
        services.GetRequiredService<RollupService>().RunPartial(type, start, maintenance.CompleteBefore(DateTime.Now), periods);
        var folder = services.GetRequiredService<ReportGenerator>().Generate(type, start, periods,
            options.ResolvedReportFolder, options.ResolvedServerName, options.Reports.TopN, options.Reports.WriteCsv);
        Console.WriteLine($"Report written to {folder}");
        return 0;
    }

    case "archive":
    {
        var periods = maintenance.CurrentPeriods();
        var date = rest.Length > 0 ? DateOnly.ParseExact(rest[0], "yyyy-MM-dd", CultureInfo.InvariantCulture)
                                   : DateOnly.FromDateTime(DateTime.Now).AddMonths(-3);
        var zip = services.GetRequiredService<QuarterlyArchiver>().CreateAndCopy(periods.Start(PeriodType.Quarter, date), periods,
            options.ResolvedReportFolder, options.ArchiveFolder, options.ResolvedServerName, options.Archive, force: true);
        Console.WriteLine($"Archive: {zip}");
        if (!string.IsNullOrWhiteSpace(options.Archive.NetworkFolder)) Console.WriteLine($"Copied to: {options.Archive.NetworkFolder}");
        return 0;
    }

    case "config":
        Console.WriteLine($"Server name:   {options.ResolvedServerName}");
        Console.WriteLine($"Data folder:   {options.ResolvedDataFolder}");
        Console.WriteLine($"Reports:       {options.ResolvedReportFolder}");
        Console.WriteLine($"Network copy:  {(string.IsNullOrWhiteSpace(options.Archive.NetworkFolder) ? "(not set)" : options.Archive.NetworkFolder)}");
        Console.WriteLine($"Included:      {(options.FileMonitoring.IncludedPaths.Count == 0 ? "all local drives" : string.Join("; ", options.FileMonitoring.IncludedPaths))}");
        Console.WriteLine("Excluded folders:");
        foreach (var f in options.FileMonitoring.ExcludedFolders.Append(AppContext.BaseDirectory).Append(options.ResolvedDataFolder))
            Console.WriteLine($"  {Environment.ExpandEnvironmentVariables(f)}");
        Console.WriteLine($"Excluded patterns:   {string.Join("; ", options.FileMonitoring.ExcludedPathPatterns)}");
        Console.WriteLine($"Excluded extensions: {string.Join(" ", options.FileMonitoring.ExcludedExtensions)}");
        Console.WriteLine($"Excluded processes:  {string.Join(" ", options.FileMonitoring.ExcludedProcesses)}");
        Console.WriteLine($"Share auditing:      settings {(options.FileShares.Enabled ? "on" : "off")}, Windows 'Detailed File Share' policy " +
                          (NativeMethods.IsSuccessAuditingEnabled(NativeMethods.DetailedFileShare) switch { true => "on", false => "OFF", null => "unknown" }));
        Console.WriteLine("Event log queries:");
        foreach (var w in EventLogQueries.Build(options))
            Console.WriteLine($"  {w.Channel,-12} {EventLogQueries.XPath(w, null)}");
        return 0;

    default:
        Console.Error.WriteLine($"Unknown command '{command}'. Commands: run, console, maintenance, report, archive, config.");
        return 1;
}
