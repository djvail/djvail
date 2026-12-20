using System.IO.Compression;
using Microsoft.Extensions.Options;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Model;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Reporting;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Tests;

/// <summary>End to end on a temporary folder: write events → summaries → reports → archive → retention.</summary>
public sealed class StorageAndReportingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vailaudit-" + Guid.NewGuid().ToString("N"));
    private readonly AuditOptions _options;
    private readonly AuditStore _store;
    private readonly RollupService _rollups;
    private readonly Periods _periods = new();

    public StorageAndReportingTests()
    {
        _options = new AuditOptions { DataFolder = _root, ServerName = "SERVER01" };
        _options.Archive.NetworkFolder = Path.Combine(_root, "network-share");
        _store = new AuditStore(_options);
        _rollups = new RollupService(_store);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static FileActivity File(DateTime t, FileAction a, string path, string proc, string user, int count = 1) =>
        new(t, a, path, proc, $@"C:\Apps\{proc}", 42, user) { Count = count, LastTime = t.AddMinutes(count > 1 ? 10 : 0) };

    /// <summary>October-December 2026 with a little activity each month.</summary>
    private void SeedQuarter()
    {
        foreach (var month in new[] { 10, 11, 12 })
        {
            var d = new DateTime(2026, month, 5, 9, 0, 0);
            _store.Write(
                [
                    File(d, FileAction.Created, @"C:\Finance\q.xlsx", "EXCEL.EXE", @"CORP\joe"),
                    File(d.AddMinutes(1), FileAction.Modified, @"C:\Finance\q.xlsx", "EXCEL.EXE", @"CORP\joe", count: 30),
                    File(d.AddDays(1), FileAction.Modified, @"C:\Finance\q.xlsx", "EXCEL.EXE", @"CORP\ann", count: 5),
                    File(d.AddDays(2), FileAction.Deleted, @"C:\Finance\old,file.csv", "explorer.exe", @"CORP\joe"),
                    File(d.AddDays(1).AddHours(3), FileAction.Modified, @"D:\Shares\HR\salaries.xlsx", "SMB share", @"CORP\remote1", count: 2),
                    File(d.AddDays(1).AddHours(4), FileAction.Denied, @"D:\Shares\HR\salaries.xlsx", "SMB share", @"CORP\intern"),
                ],
                [
                    new LogonRecord(d, 4624, LogonActions.Logon, @"CORP\joe", 10, "Remote Desktop", "10.0.0.5", "LAPTOP", "svchost.exe", ""),
                    new LogonRecord(d.AddHours(1), 4625, LogonActions.Failed, @"SERVER01\administrator", 3, "Network", "203.0.113.9", "", "", "Wrong password"),
                ],
                [new UpdateRecord(d.AddHours(2), UpdateCategories.WindowsUpdate, "Installed", $"2026-{month:00} Cumulative Update (KB50{month})",
                                  "Microsoft-Windows-WindowsUpdateClient", 19, "")],
                new Dictionary<string, string> { ["eventlog:test"] = "99" });
        }
    }

    [Fact]
    public void WritesOneDetailFilePerDayAndKeepsState()
    {
        SeedQuarter();
        Assert.Equal(9, _store.DailyFiles().Count);   // 3 days in each of 3 months
        Assert.Equal("99", _store.GetState("eventlog:test"));
    }

    [Fact]
    public void RollsUpDaysWeeksMonthsQuartersAndYears()
    {
        SeedQuarter();
        var built = _rollups.Run(new DateOnly(2027, 1, 2), _periods);

        Assert.Equal(9, built.Count(b => b.Type == PeriodType.Day));
        Assert.Equal(3, built.Count(b => b.Type == PeriodType.Month));
        Assert.Contains((PeriodType.Quarter, new DateOnly(2026, 10, 1)), built);
        Assert.Contains((PeriodType.Year, new DateOnly(2026, 1, 1)), built);

        // Re-running with nothing new does no work.
        Assert.Empty(_rollups.Run(new DateOnly(2027, 1, 2), _periods));

        using var c = _store.OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT SUM(count) FROM file_rollup WHERE period='Quarter' AND path LIKE '%q.xlsx' AND user='CORP\\joe' AND action='Modified'";
        Assert.Equal(90L, cmd.ExecuteScalar());
    }

    [Fact]
    public void UnfinishedPeriodsAreNotSummarised()
    {
        SeedQuarter();
        var built = _rollups.Run(new DateOnly(2026, 12, 6), _periods);   // Dec 6 and 7 not finished
        Assert.DoesNotContain(built, b => b.Type == PeriodType.Day && b.Start >= new DateOnly(2026, 12, 6));
        Assert.DoesNotContain(built, b => b.Type == PeriodType.Month && b.Start == new DateOnly(2026, 12, 1));
        Assert.DoesNotContain(built, b => b.Type == PeriodType.Quarter);
    }

    [Fact]
    public void LateEventsCauseTheDayAndItsPeriodsToBeRebuilt()
    {
        SeedQuarter();
        _rollups.Run(new DateOnly(2027, 1, 2), _periods);
        Thread.Sleep(50);
        _store.Write([File(new DateTime(2026, 11, 5, 20, 0, 0), FileAction.Renamed, @"C:\Finance\x.docx", "WINWORD.EXE", @"CORP\joe")], [], []);
        System.IO.File.SetLastWriteTimeUtc(_store.DailyPath(new DateOnly(2026, 11, 5)), DateTime.UtcNow.AddSeconds(5));

        var built = _rollups.Run(new DateOnly(2027, 1, 2), _periods);
        Assert.Contains((PeriodType.Day, new DateOnly(2026, 11, 5)), built);
        Assert.Contains((PeriodType.Month, new DateOnly(2026, 11, 1)), built);
        Assert.Contains((PeriodType.Quarter, new DateOnly(2026, 10, 1)), built);
    }

    [Fact]
    public void MaintenanceWritesReportsAndCopiesTheQuarterlyArchive()
    {
        SeedQuarter();
        var monitor = new StaticOptions(_options);
        var reports = new ReportGenerator(_store);
        var archiver = new QuarterlyArchiver(_store);
        var maintenance = new MaintenanceService(monitor, _store, _rollups, reports, archiver, new RetentionService(_store, _rollups));

        maintenance.RunOnce(new DateTime(2027, 1, 2, 1, 0, 0));

        string reportRoot = _options.ResolvedReportFolder;
        foreach (var label in new[] { @"Monthly/2026-10", @"Monthly/2026-11", @"Monthly/2026-12", @"Quarterly/2026-Q4", @"Yearly/2026" })
            Assert.True(Directory.Exists(Path.Combine(reportRoot, label)), label);

        string html = System.IO.File.ReadAllText(Path.Combine(reportRoot, "Quarterly", "2026-Q4", "SERVER01_Quarterly_2026-Q4.html"));
        Assert.Contains("SERVER01", html);
        Assert.Contains("2026-10-01 to 2026-12-31", html);
        Assert.Contains("File activity by month", html);
        Assert.Contains(@"CORP\ann", html);
        Assert.Contains("KB5012", html);
        Assert.Contains("203.0.113.9", html);
        Assert.Contains("Network share activity by user", html);
        Assert.Contains(@"CORP\remote1", html);
        Assert.Contains(@"CORP\intern", html);   // share access denied

        string csv = System.IO.File.ReadAllText(Path.Combine(reportRoot, "Quarterly", "2026-Q4", "SERVER01_Quarterly_2026-Q4_deleted_files.csv"));
        Assert.Contains("\"C:\\Finance\\old,file.csv\"", csv);

        // Daily CSV logs
        Assert.True(System.IO.File.Exists(Path.Combine(_options.DailyLogFolder, "2026-10-05", "SERVER01_2026-10-05_file_activity.csv")));

        // Archive: local copy and network copy, named with server and date range, with a manifest inside.
        string zipName = "VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip";
        string networkZip = Path.Combine(_options.Archive.NetworkFolder, "SERVER01", zipName);
        Assert.True(System.IO.File.Exists(Path.Combine(_options.ArchiveFolder, zipName)));
        Assert.True(System.IO.File.Exists(networkZip));

        using var zip = ZipFile.OpenRead(networkZip);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("SERVER01_2026-10-01_to_2026-12-31/MANIFEST.txt", names);
        Assert.Contains(names, n => n.StartsWith("SERVER01_2026-10-01_to_2026-12-31/Monthly/2026-11/"));
        Assert.Contains(names, n => n.StartsWith("SERVER01_2026-10-01_to_2026-12-31/Quarterly/2026-Q4/"));
        using var manifest = new StreamReader(zip.GetEntry("SERVER01_2026-10-01_to_2026-12-31/MANIFEST.txt")!.Open());
        string text = manifest.ReadToEnd();
        Assert.Contains("Server:      SERVER01", text);
        Assert.Contains("Date range:  2026-10-01 to 2026-12-31", text);

        // Second run: nothing to redo.
        var before = System.IO.File.GetLastWriteTimeUtc(networkZip);
        maintenance.RunOnce(new DateTime(2027, 1, 2, 2, 0, 0));
        Assert.Equal(before, System.IO.File.GetLastWriteTimeUtc(networkZip));
    }

    [Fact]
    public void UnreachableNetworkFolderIsRetriedNextRun()
    {
        SeedQuarter();
        // A path below an existing *file* can never be created.
        string blocker = Path.Combine(_root, "blocker");
        Directory.CreateDirectory(_root);
        System.IO.File.WriteAllText(blocker, "");
        _options.Archive.NetworkFolder = Path.Combine(blocker, "share");

        var maintenance = new MaintenanceService(new StaticOptions(_options), _store, _rollups, new ReportGenerator(_store),
                                                 new QuarterlyArchiver(_store), new RetentionService(_store, _rollups));
        maintenance.RunOnce(new DateTime(2027, 1, 2, 1, 0, 0));
        Assert.True(System.IO.File.Exists(Path.Combine(_options.ArchiveFolder, "VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip")));

        _options.Archive.NetworkFolder = Path.Combine(_root, "share-now-online");
        maintenance.RunOnce(new DateTime(2027, 1, 2, 2, 0, 0));
        Assert.True(System.IO.File.Exists(Path.Combine(_options.Archive.NetworkFolder, "SERVER01", "VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip")));
    }

    [Fact]
    public void RetentionDeletesOnlySummarisedOldDays()
    {
        SeedQuarter();
        var retention = new RetentionService(_store, _rollups);
        var r = new RetentionOptions { DailyDays = 30 };

        // Nothing summarised yet → nothing deleted, even though it is old.
        retention.Run(new DateOnly(2027, 3, 1), r, _periods, _options.DailyLogFolder, _options.ResolvedReportFolder);
        Assert.Equal(9, _store.DailyFiles().Count);

        _rollups.Run(new DateOnly(2027, 1, 2), _periods);
        retention.Run(new DateOnly(2026, 12, 20), r, _periods, _options.DailyLogFolder, _options.ResolvedReportFolder);
        Assert.Equal(3, _store.DailyFiles().Count);   // December days are within 30 days
        Assert.All(_store.DailyFiles(), d => Assert.Equal(12, d.Month));

        // Month summaries survive.
        Assert.Contains(new DateOnly(2026, 10, 1), _rollups.DoneTimes(PeriodType.Month).Keys);
    }

    [Fact]
    public void OnDemandReportForAnUnfinishedQuarterIsNotArchived()
    {
        SeedQuarter();
        var periods = _periods;
        var completeBefore = new DateOnly(2026, 12, 7);   // Dec 7 not finished
        _rollups.RunPartial(PeriodType.Quarter, new DateOnly(2026, 10, 1), completeBefore, periods);
        new ReportGenerator(_store).Generate(PeriodType.Quarter, new DateOnly(2026, 10, 1), periods,
            _options.ResolvedReportFolder, "SERVER01", 50, true);

        using (var c = _store.OpenSummary())
        using (var cmd = c.CreateCommand())
        {
            // Oct and Nov complete (40 actions each) + Dec 5-6 so far (39): Dec 7 is not finished yet
            cmd.CommandText = "SELECT SUM(count) FROM file_rollup WHERE period='Quarter' AND period_start='2026-10-01'";
            Assert.Equal(3L * 39 + 2, cmd.ExecuteScalar());
        }

        var maintenance = new MaintenanceService(new StaticOptions(_options), _store, _rollups, new ReportGenerator(_store),
                                                 new QuarterlyArchiver(_store), new RetentionService(_store, _rollups));
        maintenance.RunOnce(new DateTime(2026, 12, 7, 12, 0, 0));
        Assert.False(Directory.Exists(_options.ArchiveFolder));

        // Once the quarter is over, it is summarised again with all days and archived.
        maintenance.RunOnce(new DateTime(2027, 1, 2, 1, 0, 0));
        using (var c = _store.OpenSummary())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT SUM(count) FROM file_rollup WHERE period='Quarter' AND period_start='2026-10-01'";
            Assert.Equal(3L * 40, cmd.ExecuteScalar());
        }
        Assert.True(Directory.Exists(_options.ArchiveFolder));
    }

    [Fact]
    public void CsvNeutralisesFormulaInjection()
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, "t.csv");
        ReportGenerator.WriteCsv(path, ["a", "b"], [["=HYPERLINK(\"x\")", (object)(-5L)]]);
        var lines = System.IO.File.ReadAllLines(path);
        Assert.Equal("\"'=HYPERLINK(\"\"x\"\")\",-5", lines[1]);
    }

    private sealed class StaticOptions(AuditOptions value) : IOptionsMonitor<AuditOptions>
    {
        public AuditOptions CurrentValue => value;
        public AuditOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AuditOptions, string?> listener) => null;
    }
}
