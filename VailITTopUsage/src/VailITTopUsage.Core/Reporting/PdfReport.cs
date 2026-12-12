using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace VailITTopUsage.Reporting;

/// <summary>
/// Writes the report as a printable PDF with QuestPDF (https://www.questpdf.com). It uses the same SVG
/// charts as the HTML report, so the two always match. QuestPDF is only loaded when a PDF is made,
/// so it costs nothing while the app is just monitoring.
/// </summary>
public static class PdfReport
{
    private const string Text1 = SvgCharts.TextPrimary;
    private const string Text2 = SvgCharts.TextSecondary;
    private const string Border = "#e6e6e6";

    public static void Write(ReportData d, string path, string pageSize)
    {
        // Free for individuals and companies with under USD 1M annual revenue; see questpdf.com/license.
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(doc => doc.Page(page =>
        {
            page.Size(pageSize.Equals("A4", StringComparison.OrdinalIgnoreCase) ? PageSizes.A4 : PageSizes.Letter);
            page.Margin(32);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Text1));

            page.Header().PaddingBottom(10).Column(h =>
            {
                h.Item().Text($"{d.CompanyName} · VailITTopUsage".ToUpperInvariant()).FontSize(8).FontColor(Text2).LetterSpacing(0.04f);
                h.Item().Text(d.Title).FontSize(18).SemiBold();
                h.Item().Text($"{d.MachineName} · {Format.Range(d.From, d.To)} · {Format.Duration(d.MinutesRecorded)} recorded ({d.Resolution} data)")
                    .FontColor(Text2);
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Text2));
                t.Span($"Created by VailITTopUsage on {d.GeneratedAt:f} · page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });

            page.Content().Column(col =>
            {
                col.Spacing(10);
                if (d.IsEmpty)
                {
                    col.Item().Text("No usage was recorded in this period.");
                    return;
                }

                col.Item().Row(row =>
                {
                    row.Spacing(6);
                    Tile(row, "Average CPU", Format.Percent(d.CpuAvg), $"peak {Format.Percent(d.CpuPeak)}");
                    Tile(row, "Average memory", Format.Percent(d.MemAvgPercent), $"of {Format.Bytes(d.MemTotalBytes)}");
                    Tile(row, "Disk read / written", $"{Format.Bytes(d.DiskReadBytes)} / {Format.Bytes(d.DiskWriteBytes)}", "whole machine");
                    Tile(row, "Network in / out", $"{Format.Bytes(d.NetRecvBytes)} / {Format.Bytes(d.NetSendBytes)}", "all adapters");
                    Tile(row, "VailITTopUsage itself", Format.Percent(d.SelfCpuAvg) + " CPU", Format.Bytes(d.SelfMemAvg));
                });

                Chart(col, "Share of CPU by app", "Box size = share of all CPU used in the period.", SvgCharts.Treemap(ReportCharts.CpuTreemap(d), 360));
                Chart(col, "Share of memory by app", "Box size = average memory while running.", SvgCharts.Treemap(ReportCharts.MemoryTreemap(d), 360));
                Chart(col, "Top apps by CPU", "Average % of the whole machine (all cores = 100 %).", SvgCharts.Bars(ReportCharts.CpuBars(d)));
                Chart(col, "Top apps by memory", "Average while running.", SvgCharts.Bars(ReportCharts.MemoryBars(d)));
                Chart(col, "Top apps by disk & file I/O", "Total read + written.", SvgCharts.Bars(ReportCharts.IoBars(d)));
                if (d.TopByNetwork.Count > 0)
                    Chart(col, "Top apps by network", "Total received + sent.", SvgCharts.Bars(ReportCharts.NetworkBars(d)));
                Chart(col, "Top apps' CPU over time", $"Average per {Format.Duration(d.Bucket.TotalMinutes)}.",
                    SvgCharts.Lines(d.AppCpu, d.From, d.To, d.Bucket, Format.Percent));
                Chart(col, "Top apps' memory over time", "", SvgCharts.Lines(d.AppMemory, d.From, d.To, d.Bucket, Format.Bytes));
                if (d.CpuHeatmap is not null)
                    Chart(col, "CPU heatmap", "Darker = more CPU. Empty = not recorded.", SvgCharts.HeatmapChart(d.CpuHeatmap, d.From, d.To, Format.Percent));
                if (d.MemoryHeatmap is not null)
                    Chart(col, "Memory heatmap", "Darker = more memory.", SvgCharts.HeatmapChart(d.MemoryHeatmap, d.From, d.To, Format.Bytes));
                Chart(col, "Whole machine: total CPU", "", SvgCharts.Lines(d.SystemCpu, d.From, d.To, d.Bucket, Format.Percent, 100, 200));
                Chart(col, "Whole machine: memory in use", "", SvgCharts.Lines(d.SystemMemory, d.From, d.To, d.Bucket, Format.Percent, 100, 200));
                Chart(col, "Whole machine: disk", "", SvgCharts.Lines(d.SystemDisk, d.From, d.To, d.Bucket, Format.Rate, null, 200));
                Chart(col, "Whole machine: network", "", SvgCharts.Lines(d.SystemNetwork, d.From, d.To, d.Bucket, Format.Rate, null, 200));

                col.Item().PageBreak();
                col.Item().Text("All apps").FontSize(12).SemiBold();
                AppTable(col.Item(), d);
                col.Item().Text("CPU time is CPU-core time. \"(other apps)\" adds together apps too small to store individually each minute.")
                    .FontSize(8).FontColor(Text2);

                if (d.Alerts.Count > 0)
                {
                    col.Item().PaddingTop(6).Text("Alerts").FontSize(12).SemiBold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.ConstantColumn(90); c.RelativeColumn(2); c.RelativeColumn(2); c.RelativeColumn(2); c.ConstantColumn(50); c.ConstantColumn(50); });
                        foreach (var h in new[] { "Time", "Rule", "App", "Measure", "Value", "Limit" }) Head(t.Cell(), h);
                        foreach (var a in d.Alerts)
                        {
                            Body(t.Cell(), $"{a.Time:g}", left: true);
                            Body(t.Cell(), a.Rule, left: true);
                            Body(t.Cell(), a.App, left: true);
                            Body(t.Cell(), a.Metric, left: true);
                            Body(t.Cell(), $"{a.Value:N1}");
                            Body(t.Cell(), $"{a.Threshold:N1}");
                        }
                    });
                }
            });
        })).GeneratePdf(path);
    }

    private static void Tile(RowDescriptor row, string label, string value, string detail) =>
        row.RelativeItem().Border(0.75f).BorderColor(Border).CornerRadius(6).Padding(7).Column(c =>
        {
            c.Item().Text(label).FontSize(7.5f).FontColor(Text2);
            c.Item().Text(value).FontSize(11).SemiBold();
            c.Item().Text(detail).FontSize(7).FontColor(Text2);
        });

    private static void Chart(ColumnDescriptor col, string title, string note, string svg) =>
        col.Item().ShowEntire().Border(0.75f).BorderColor(Border).CornerRadius(6).Padding(8).Column(c =>
        {
            c.Item().Text(title).FontSize(10.5f).SemiBold();
            if (note.Length > 0) c.Item().Text(note).FontSize(7.5f).FontColor(Text2);
            c.Item().PaddingTop(4).Svg(svg);
        });

    private static void AppTable(IContainer container, ReportData d) => container.Table(t =>
    {
        t.ColumnsDefinition(c =>
        {
            c.RelativeColumn(3.2f);
            for (int i = 0; i < 8; i++) c.RelativeColumn(1);
        });
        t.Header(h =>
        {
            foreach (var name in new[] { "App", "Avg CPU", "Peak CPU", "CPU time", "Avg mem", "Peak mem", "I/O read", "I/O write", "Seen" })
                Head(h.Cell(), name);
        });
        foreach (var a in d.Apps)
        {
            Body(t.Cell(), a.Name, left: true);
            Body(t.Cell(), Format.Percent(a.CpuAvg));
            Body(t.Cell(), Format.Percent(a.CpuPeak));
            Body(t.Cell(), Format.Duration(a.CpuSeconds / 60));
            Body(t.Cell(), Format.Bytes(a.MemAvg));
            Body(t.Cell(), Format.Bytes(a.MemPeak));
            Body(t.Cell(), Format.Bytes(a.IoRead));
            Body(t.Cell(), Format.Bytes(a.IoWrite));
            Body(t.Cell(), Format.Duration(a.MinutesSeen));
        }
    });

    private static void Head(IContainer c, string text) =>
        c.BorderBottom(0.75f).BorderColor(Text2).PaddingVertical(3).PaddingHorizontal(3).AlignRight()
         .Text(text).FontSize(7.5f).SemiBold().FontColor(Text2);

    private static void Body(IContainer c, string text, bool left = false)
    {
        var cell = c.BorderBottom(0.5f).BorderColor(Border).PaddingVertical(2.5f).PaddingHorizontal(3);
        (left ? cell.AlignLeft() : cell.AlignRight()).Text(text).FontSize(7.5f);
    }
}
