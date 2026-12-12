using System.Globalization;
using VailITTopUsage.Configuration;
using VailITTopUsage.Storage;

namespace VailITTopUsage.Reporting;

/// <summary>The ready-made report periods offered in the app and on the command line.</summary>
public enum ReportRange { LastHour, Last24Hours, Today, Yesterday, Last7Days, Last30Days, ThisMonth, LastMonth, Custom }

public static class ReportRanges
{
    public static readonly ReportRange[] Presets =
        [ReportRange.LastHour, ReportRange.Last24Hours, ReportRange.Today, ReportRange.Yesterday,
         ReportRange.Last7Days, ReportRange.Last30Days, ReportRange.ThisMonth, ReportRange.LastMonth];

    public static string Label(ReportRange r) => r switch
    {
        ReportRange.LastHour => "Last hour",
        ReportRange.Last24Hours => "Last 24 hours",
        ReportRange.Today => "Today",
        ReportRange.Yesterday => "Yesterday",
        ReportRange.Last7Days => "Last 7 days",
        ReportRange.Last30Days => "Last 30 days",
        ReportRange.ThisMonth => "This month",
        ReportRange.LastMonth => "Last month",
        _ => "Custom",
    };

    /// <summary>The [from, to) times of a preset, relative to <paramref name="now"/>.</summary>
    public static (DateTime From, DateTime To) Resolve(ReportRange r, DateTime now)
    {
        var nextMinute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(1);
        var month = new DateTime(now.Year, now.Month, 1);
        return r switch
        {
            ReportRange.LastHour => (nextMinute.AddHours(-1), nextMinute),
            ReportRange.Last24Hours => (nextMinute.AddDays(-1), nextMinute),
            ReportRange.Today => (now.Date, now.Date.AddDays(1)),
            ReportRange.Yesterday => (now.Date.AddDays(-1), now.Date),
            ReportRange.Last7Days => (now.Date.AddDays(-6), now.Date.AddDays(1)),
            ReportRange.Last30Days => (now.Date.AddDays(-29), now.Date.AddDays(1)),
            ReportRange.ThisMonth => (month, month.AddMonths(1)),
            ReportRange.LastMonth => (month.AddMonths(-1), month),
            _ => (now.Date, now.Date.AddDays(1)),
        };
    }

    public static bool TryParse(string s, out ReportRange range)
    {
        string k = s.Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();
        range = k switch
        {
            "hour" or "lasthour" => ReportRange.LastHour,
            "24h" or "24hours" or "last24hours" or "day" => ReportRange.Last24Hours,
            "today" => ReportRange.Today,
            "yesterday" => ReportRange.Yesterday,
            "week" or "7days" or "last7days" => ReportRange.Last7Days,
            "30days" or "last30days" => ReportRange.Last30Days,
            "month" or "thismonth" => ReportRange.ThisMonth,
            "lastmonth" => ReportRange.LastMonth,
            _ => ReportRange.Custom,
        };
        return range != ReportRange.Custom;
    }
}

/// <summary>Creates report files: builds the data once, then writes each requested format.</summary>
public static class ReportService
{
    public static IReadOnlyList<string> Generate(UsageStore store, AppSettings settings, DateTime from, DateTime to,
        string title, ReportFormats formats, DateTime? now = null)
    {
        var data = ReportBuilder.Build(store, from, to, settings.Reports.TopApps, title, settings.Reports.CompanyName, now);
        Directory.CreateDirectory(settings.ReportsFolder);

        string stamp = from.ToString(to - from <= TimeSpan.FromDays(1.01) && from.TimeOfDay != TimeSpan.Zero
            ? "yyyy-MM-dd_HHmm" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
        string name = $"TopUsage_{stamp}_{Slug(title)}";
        string basePath = Path.Combine(settings.ReportsFolder, name);

        var files = new List<string>();
        if (formats.HasFlag(ReportFormats.Html))
        {
            HtmlReport.Write(data, basePath + ".html");
            files.Add(basePath + ".html");
        }
        if (formats.HasFlag(ReportFormats.Pdf))
        {
            PdfReport.Write(data, basePath + ".pdf", settings.Reports.PageSize);
            files.Add(basePath + ".pdf");
        }
        if (formats.HasFlag(ReportFormats.Csv))
            files.AddRange(CsvReport.Write(data, basePath));

        Log.Info($"Report created: {string.Join(", ", files.Select(Path.GetFileName))}");
        return files;
    }

    /// <summary>Deletes report files older than Reports > KeepDays.</summary>
    public static void CleanupOldReports(AppSettings settings, DateTime now)
    {
        if (settings.Reports.KeepDays <= 0 || !Directory.Exists(settings.ReportsFolder)) return;
        var cut = now.AddDays(-settings.Reports.KeepDays);
        foreach (var f in Directory.EnumerateFiles(settings.ReportsFolder, "TopUsage_*"))
        {
            try { if (File.GetLastWriteTime(f) < cut) File.Delete(f); }
            catch (IOException) { /* open in a viewer: try again next time */ }
        }
    }

    private static string Slug(string s) =>
        new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-').Replace("--", "-");
}
