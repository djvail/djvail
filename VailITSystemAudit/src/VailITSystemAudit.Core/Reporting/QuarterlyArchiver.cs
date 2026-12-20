using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Reporting;

/// <summary>
/// After a quarter's report is written, zips that quarter's monthly reports and the quarterly report:
///   VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip
///     SERVER01_2026-10-01_to_2026-12-31\MANIFEST.txt   (server, period, date range, file list)
///     SERVER01_2026-10-01_to_2026-12-31\Monthly\2026-10\...  \Quarterly\2026-Q4\...
/// The zip is kept in &lt;ReportFolder&gt;\Archives and copied to the network audit folder.
/// If the network folder can't be reached the copy is retried at every maintenance run.
/// </summary>
public sealed class QuarterlyArchiver
{
    private readonly AuditStore _store;
    private readonly ILogger _log;

    public QuarterlyArchiver(AuditStore store, ILogger<QuarterlyArchiver>? log = null)
    {
        _store = store;
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    public static string ArchiveBaseName(string server, DateOnly start, DateOnly lastDay) =>
        ReportGenerator.Safe($"{server}_{start:yyyy-MM-dd}_to_{lastDay:yyyy-MM-dd}");

    public static string ZipFileName(string server, DateOnly start, DateOnly lastDay) =>
        $"VailITSystemAudit_{ArchiveBaseName(server, start, lastDay)}.zip";

    /// <summary>Creates the zip (if needed) and copies it to the network folder (if set). Returns the local zip path.</summary>
    public string CreateAndCopy(DateOnly quarterStart, Periods periods, string reportRoot, string archiveFolder,
                                string server, ArchiveOptions options, bool force = false)
    {
        var lastDay = periods.LastDay(PeriodType.Quarter, quarterStart);
        string zipPath = Path.Combine(archiveFolder, ZipFileName(server, quarterStart, lastDay));

        if (force || !File.Exists(zipPath))
            CreateZip(zipPath, quarterStart, periods, reportRoot, server);

        string copiedTo = "";
        if (!string.IsNullOrWhiteSpace(options.NetworkFolder))
            copiedTo = CopyToNetwork(zipPath, server, options);

        using var c = _store.OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO archive_done VALUES ($s,$z,$c,$d)";
        cmd.Parameters.AddWithValue("$s", AuditStore.FormatDate(quarterStart));
        cmd.Parameters.AddWithValue("$z", zipPath);
        cmd.Parameters.AddWithValue("$c", copiedTo);
        cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
        return zipPath;
    }

    /// <summary>Quarters already archived (and copied, when a network folder is set).</summary>
    public HashSet<DateOnly> Completed(bool requireCopy)
    {
        var set = new HashSet<DateOnly>();
        using var c = _store.OpenSummary();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT period_start, copied_to FROM archive_done";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (!requireCopy || r.GetString(1).Length > 0) set.Add(AuditStore.ParseDate(r.GetString(0)));
        return set;
    }

    private void CreateZip(string zipPath, DateOnly quarterStart, Periods periods, string reportRoot, string server)
    {
        var lastDay = periods.LastDay(PeriodType.Quarter, quarterStart);
        string root = ArchiveBaseName(server, quarterStart, lastDay);

        var folders = new List<(string Source, string EntryPrefix)>();
        for (var m = quarterStart; m < periods.End(PeriodType.Quarter, quarterStart); m = m.AddMonths(1))
            folders.Add((ReportGenerator.FolderFor(reportRoot, PeriodType.Month, m, periods), $"Monthly/{periods.Label(PeriodType.Month, m)}"));
        folders.Add((ReportGenerator.FolderFor(reportRoot, PeriodType.Quarter, quarterStart, periods), $"Quarterly/{periods.Label(PeriodType.Quarter, quarterStart)}"));

        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
        string temp = zipPath + ".partial";
        var included = new List<string>();
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            foreach (var (source, prefix) in folders)
            {
                if (!Directory.Exists(source)) { included.Add($"{prefix}/  (no report for this period)"); continue; }
                foreach (var file in Directory.EnumerateFiles(source).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string entry = $"{root}/{prefix}/{Path.GetFileName(file)}";
                    zip.CreateEntryFromFile(file, entry, CompressionLevel.Optimal);
                    included.Add($"{prefix}/{Path.GetFileName(file)}");
                }
            }

            var manifest = new StringBuilder()
                .AppendLine("VailIT System Audit - Quarterly Report Archive")
                .AppendLine("==============================================")
                .AppendLine($"Server:      {server}")
                .AppendLine($"Period:      {periods.Label(PeriodType.Quarter, quarterStart)}")
                .AppendLine($"Date range:  {quarterStart:yyyy-MM-dd} to {lastDay:yyyy-MM-dd}")
                .AppendLine($"Created:     {DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}")
                .AppendLine()
                .AppendLine("Contents:");
            foreach (var f in included) manifest.AppendLine("  " + f);
            var me = zip.CreateEntry($"{root}/MANIFEST.txt", CompressionLevel.Optimal);
            using var w = new StreamWriter(me.Open(), new UTF8Encoding(false));
            w.Write(manifest.ToString());
        }
        File.Move(temp, zipPath, overwrite: true);
        _log.LogInformation("Created quarterly archive {Zip}", zipPath);
    }

    private string CopyToNetwork(string zipPath, string server, ArchiveOptions options)
    {
        string target = AuditOptions.Expand(options.NetworkFolder);
        if (options.CreateServerSubfolder) target = Path.Combine(target, ReportGenerator.Safe(server));
        Directory.CreateDirectory(target);

        string dest = Path.Combine(target, Path.GetFileName(zipPath));
        string temp = dest + ".partial";
        File.Copy(zipPath, temp, overwrite: true);
        if (new FileInfo(temp).Length != new FileInfo(zipPath).Length)
            throw new IOException($"Copy to {temp} is incomplete.");
        File.Move(temp, dest, overwrite: true);
        _log.LogInformation("Copied quarterly archive to {Destination}", dest);
        return dest;
    }
}
