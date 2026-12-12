namespace VailITTopUsage.Reporting;

/// <summary>Turns report data into chart items. Shared by the HTML and PDF reports so they always match.</summary>
public static class ReportCharts
{
    public static List<ChartItem> CpuTreemap(ReportData d)
    {
        var items = d.TopByCpu.Where(a => a.CpuAvg > 0).Select(a => new ChartItem(a.Name, a.CpuAvg, a.ColorSlot,
            Format.Percent(a.CpuAvg),
            $"{a.Name}\nAverage CPU: {Format.Percent(a.CpuAvg)}\nPeak: {Format.Percent(a.CpuPeak)}\nCPU time: {Format.Duration(a.CpuSeconds / 60)}")).ToList();
        var shown = d.TopByCpu.Select(a => a.Key).ToHashSet();
        double rest = d.Apps.Where(a => !shown.Contains(a.Key)).Sum(a => a.CpuAvg);
        if (rest > 0) items.Add(new ChartItem("Everything else", rest, -1, Format.Percent(rest), $"All other apps together\nAverage CPU: {Format.Percent(rest)}"));
        return items;
    }

    public static List<ChartItem> MemoryTreemap(ReportData d)
    {
        var items = d.TopByMemory.Where(a => a.MemAvg > 0).Select(a => new ChartItem(a.Name, a.MemAvg, a.ColorSlot,
            Format.Bytes(a.MemAvg),
            $"{a.Name}\nAverage memory: {Format.Bytes(a.MemAvg)}\nPeak: {Format.Bytes(a.MemPeak)}\nProcesses: up to {a.MaxInstances}")).ToList();
        var shown = d.TopByMemory.Select(a => a.Key).ToHashSet();
        // "Everything else" for memory: average memory of the rest, weighted by how much of the period each ran.
        double rest = d.MinutesRecorded <= 0 ? 0 : d.Apps.Where(a => !shown.Contains(a.Key))
            .Sum(a => a.MemAvg * Math.Min(1, a.MinutesSeen / d.MinutesRecorded));
        if (rest > 0) items.Add(new ChartItem("Everything else", rest, -1, Format.Bytes(rest), $"All other apps together\nAbout {Format.Bytes(rest)} on average"));
        return items;
    }

    public static List<ChartItem> CpuBars(ReportData d) => d.TopByCpu.Select(a => new ChartItem(a.Name, a.CpuAvg, a.ColorSlot,
        Format.Percent(a.CpuAvg), $"{a.Name}\nAverage {Format.Percent(a.CpuAvg)}, peak {Format.Percent(a.CpuPeak)}")).ToList();

    public static List<ChartItem> MemoryBars(ReportData d) => d.TopByMemory.Select(a => new ChartItem(a.Name, a.MemAvg, a.ColorSlot,
        Format.Bytes(a.MemAvg), $"{a.Name}\nAverage {Format.Bytes(a.MemAvg)}, peak {Format.Bytes(a.MemPeak)}")).ToList();

    public static List<ChartItem> IoBars(ReportData d) => d.TopByIo.Select(a => new ChartItem(a.Name, a.Io, a.ColorSlot,
        Format.Bytes(a.Io), $"{a.Name}\nRead {Format.Bytes(a.IoRead)}, written {Format.Bytes(a.IoWrite)}")).ToList();

    public static List<ChartItem> NetworkBars(ReportData d) => d.TopByNetwork.Select(a => new ChartItem(a.Name, a.Net, a.ColorSlot,
        Format.Bytes(a.Net), $"{a.Name}\nReceived {Format.Bytes(a.NetRecv)}, sent {Format.Bytes(a.NetSend)}")).ToList();
}
