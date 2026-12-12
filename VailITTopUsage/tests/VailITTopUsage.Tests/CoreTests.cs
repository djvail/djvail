using VailITTopUsage.Alerts;
using VailITTopUsage.Configuration;
using VailITTopUsage.Model;
using VailITTopUsage.Processing;
using VailITTopUsage.Reporting;
using VailITTopUsage.Storage;
using VailITTopUsage.Tools;

namespace VailITTopUsage.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vailit-tests-" + Guid.NewGuid().ToString("N"));
    public TempFolder() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, true); } catch { /* best effort */ }
    }
}

internal static class Make
{
    public static SystemUsage Sys(double cpu = 10) => new(cpu, 4e9, 16e9, 1000, 2000, 5, 300, 100, 200, 0.1, 25e6);
    public static AppUsage App(string key, double cpu, double mem = 100e6, double io = 0) => new(key, key.ToUpperInvariant(), 1, cpu, mem, io, 0, 0, 0);
    public static Snapshot Snap(DateTime t, double dt, params AppUsage[] apps) => new(t, dt, Sys(), apps, false);
}

public class MinuteAggregatorTests
{
    [Fact]
    public void Averages_are_weighted_by_reading_length()
    {
        var agg = new MinuteAggregator(10);
        var t = new DateTime(2026, 1, 5, 10, 0, 0);
        Assert.Null(agg.Add(Make.Snap(t.AddSeconds(20), 20, Make.App("a", 10))));
        Assert.Null(agg.Add(Make.Snap(t.AddSeconds(59), 40, Make.App("a", 40))));
        var rec = agg.Add(Make.Snap(t.AddMinutes(1).AddSeconds(5), 6, Make.App("a", 0)));

        Assert.NotNull(rec);
        Assert.Equal(t, rec!.Start);
        var a = Assert.Single(rec.Apps);
        Assert.Equal((10 * 20 + 40 * 40) / 60.0, a.CpuPercent, 6);   // 30 %
        Assert.Equal(40, a.CpuMaxPercent, 6);
        Assert.Equal(1.0, a.Minutes, 6);
    }

    [Fact]
    public void Small_apps_are_folded_into_other()
    {
        var agg = new MinuteAggregator(1);
        var t = new DateTime(2026, 1, 5, 10, 0, 30);
        agg.Add(Make.Snap(t, 60,
            Make.App("cpuhog", 50, mem: 10e6),
            Make.App("memhog", 1, mem: 900e6),
            Make.App("iohog", 1, mem: 10e6, io: 5e6),
            Make.App("tiny1", 0.5, mem: 5e6),
            Make.App("tiny2", 0.5, mem: 5e6)));
        var rec = agg.Flush()!;

        Assert.Equal(["cpuhog", "iohog", "memhog", MinuteAggregator.OtherKey], rec.Apps.Select(a => a.Key).Order(StringComparer.Ordinal).ToArray());
        var other = rec.Apps.Single(a => a.Key == MinuteAggregator.OtherKey);
        Assert.Equal(1.0, other.CpuPercent, 6);
        Assert.Equal(2, other.Instances);
    }

    [Fact]
    public void Peek_does_not_reset_the_minute()
    {
        var agg = new MinuteAggregator(10);
        var t = new DateTime(2026, 1, 5, 10, 0, 10);
        agg.Add(Make.Snap(t, 10, Make.App("a", 20)));
        Assert.NotNull(agg.Peek());
        agg.Add(Make.Snap(t.AddSeconds(10), 10, Make.App("a", 40)));
        Assert.Equal(30, agg.Flush()!.Apps.Single().CpuPercent, 6);
    }
}

public class TreemapTests
{
    [Fact]
    public void Boxes_fill_the_area_in_proportion()
    {
        double[] values = [50, 25, 12, 8, 3, 2];
        var rects = SvgCharts.Squarify(values, new SvgCharts.Rect(0, 0, 400, 200));
        Assert.Equal(values.Length, rects.Count);
        double total = 400 * 200;
        for (int i = 0; i < values.Length; i++)
        {
            Assert.Equal(values[i] / values.Sum() * total, rects[i].W * rects[i].H, 3);
            Assert.InRange(rects[i].X, -0.001, 400.001);
            Assert.InRange(rects[i].Y + rects[i].H, 0, 200.001);
        }
    }

    [Fact]
    public void Svg_is_well_formed()
    {
        var svg = SvgCharts.Treemap([new ChartItem("A & B <x>", 3, 0, "3 %", "tip"), new ChartItem("C", 1, -1, "1 %", "tip")]);
        System.Xml.Linq.XDocument.Parse(svg);   // throws if not valid XML
        Assert.Contains("A &amp; B &lt;x&gt;", svg);
    }
}

public class StoreAndReportTests
{
    [Fact]
    public void Hourly_summary_spreads_cpu_over_the_recorded_hour()
    {
        using var tmp = new TempFolder();
        var store = new UsageStore(Path.Combine(tmp.Path, "t.db"));
        var hour = new DateTime(2026, 1, 5, 9, 0, 0);
        var agg = new MinuteAggregator(10);
        for (int m = 0; m < 60; m++)
        {
            var app = m < 10 ? Make.App("busy", 60) : Make.App("busy", 0);
            if (agg.Add(Make.Snap(hour.AddMinutes(m).AddSeconds(30), 60, app)) is { } rec) store.WriteMinute(rec);
        }
        store.WriteMinute(agg.Flush()!);
        Assert.Equal(1, store.RollupHours(hour.AddHours(1).AddMinutes(5)));

        var rows = store.ReadAppRows(hour, hour.AddHours(1), hourly: true);
        var busy = Assert.Single(rows);
        Assert.Equal(10, busy.CpuPercent, 6);   // 60 % for 10 of 60 minutes
        Assert.Equal(60, busy.Minutes, 6);
        Assert.Equal(0, store.RollupHours(hour.AddHours(1).AddMinutes(10)));   // nothing new to do
    }

    [Fact]
    public void Reports_are_created_in_every_format()
    {
        using var tmp = new TempFolder();
        var settings = new AppSettings();
        settings.History.DataFolder = tmp.Path;
        var store = new UsageStore(settings.DatabasePath);
        var day = new DateTime(2026, 1, 6);   // a Tuesday
        DemoData.Seed(store, day, day.AddDays(1));

        var files = ReportService.Generate(store, settings, day, day.AddDays(1), "Test", ReportFormats.All, day.AddDays(1).AddMinutes(1));
        Assert.Equal(5, files.Count);
        Assert.All(files, f => Assert.True(new FileInfo(f).Length > 500, f));

        string html = File.ReadAllText(files.Single(f => f.EndsWith(".html")));
        Assert.Contains("Share of CPU by app", html);
        Assert.Contains("Google Chrome", html);
        Assert.Equal("%PDF", File.ReadAllText(files.Single(f => f.EndsWith(".pdf")))[..4]);
        var csv = File.ReadAllBytes(files.Single(f => f.EndsWith("_apps.csv")));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv[..3]);   // BOM, so Excel reads accents correctly
        Assert.StartsWith("app,key,avg_cpu_percent", System.Text.Encoding.UTF8.GetString(csv, 3, csv.Length - 3));
    }

    [Fact]
    public void Report_for_an_empty_period_says_so()
    {
        using var tmp = new TempFolder();
        var store = new UsageStore(Path.Combine(tmp.Path, "t.db"));
        var d = ReportBuilder.Build(store, new DateTime(2026, 1, 1), new DateTime(2026, 1, 2), 10, "Empty", "Test");
        Assert.True(d.IsEmpty);
        Assert.Contains("No usage was recorded", HtmlReport.Render(d));
    }
}

public class AlertTests
{
    [Fact]
    public void Fires_after_the_duration_then_waits_for_the_cooldown()
    {
        var settings = new AlertSettings
        {
            Enabled = true,
            Rules = [new AlertRule { Name = "hog", App = "*", Metric = AlertMetric.AppCpuPercent, Threshold = 50, ForSeconds = 60, CooldownMinutes = 10 }],
        };
        var engine = new AlertEngine(settings);
        var t = new DateTime(2026, 1, 5, 10, 0, 0);
        List<AlertEvent> At(int sec, double cpu) => engine.Evaluate(Make.Snap(t.AddSeconds(sec), 15, Make.App("x", cpu)));

        Assert.Empty(At(15, 80));
        Assert.Empty(At(30, 80));
        Assert.Single(At(60, 80));     // above since t+0 (reading covers 15 s), 60 s reached
        Assert.Empty(At(75, 80));      // cooldown
        Assert.Empty(At(90, 10));      // back to normal
        Assert.Empty(At(11 * 60, 90));
        Assert.Single(At(12 * 60 + 15, 90));
    }

    [Fact]
    public void Disabled_by_default()
    {
        Assert.False(new AppSettings().Alerts.Enabled);
        Assert.Empty(new AppSettings().Alerts.Rules);
    }
}

public class SettingsTests
{
    [Fact]
    public void Missing_file_is_created_with_defaults_and_values_are_clamped()
    {
        using var tmp = new TempFolder();
        string path = Path.Combine(tmp.Path, "settings.json");
        var s = SettingsStore.Load(path);
        Assert.True(File.Exists(path));
        Assert.Equal(ElevationMode.StandardUser, s.General.Elevation);
        Assert.False(s.Network.PerAppNetwork);
        Assert.False(s.WantsAdministrator);

        File.WriteAllText(path, """
            // comments are allowed
            { "Sampling": { "VisibleIntervalSeconds": 0, "Memory": "WorkingSet" }, "General": { "Elevation": "WhenNeeded" }, "Network": { "PerAppNetwork": true } }
            """);
        s = SettingsStore.Load(path);
        Assert.Equal(1, s.Sampling.VisibleIntervalSeconds);
        Assert.Equal(MemoryMeasure.WorkingSet, s.Sampling.Memory);
        Assert.True(s.WantsAdministrator);
    }

    [Fact]
    public void Broken_file_is_kept_aside()
    {
        using var tmp = new TempFolder();
        string path = Path.Combine(tmp.Path, "settings.json");
        File.WriteAllText(path, "{ not json");
        var s = SettingsStore.Load(path);
        Assert.Equal(2, s.Sampling.VisibleIntervalSeconds);
        Assert.True(File.Exists(path + ".broken"));
    }

    [Theory]
    [InlineData("yesterday", ReportRange.Yesterday)]
    [InlineData("24h", ReportRange.Last24Hours)]
    [InlineData("last-7-days", ReportRange.Last7Days)]
    public void Report_periods_parse(string text, ReportRange expected)
    {
        Assert.True(ReportRanges.TryParse(text, out var r));
        Assert.Equal(expected, r);
        var (from, to) = ReportRanges.Resolve(r, new DateTime(2026, 3, 15, 14, 20, 0));
        Assert.True(to > from);
    }
}
