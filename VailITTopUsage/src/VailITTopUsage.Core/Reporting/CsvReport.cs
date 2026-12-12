using System.Globalization;
using System.Text;

namespace VailITTopUsage.Reporting;

/// <summary>
/// Writes the report data as CSV files for Excel or Power BI. Numbers are plain (no units) and use
/// a dot as the decimal separator, so they import the same way on every PC:
///   &lt;name&gt;_apps.csv      one row per app with its totals for the period
///   &lt;name&gt;_timeline.csv  one row per time bucket per top app (CPU % and memory MB)
///   &lt;name&gt;_system.csv    one row per time bucket for the whole machine
/// </summary>
public static class CsvReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const double MB = 1024 * 1024;

    public static IReadOnlyList<string> Write(ReportData d, string basePath)
    {
        string apps = basePath + "_apps.csv", timeline = basePath + "_timeline.csv", system = basePath + "_system.csv";

        var sb = new StringBuilder();
        sb.AppendLine("app,key,avg_cpu_percent,peak_cpu_percent,cpu_core_hours,avg_memory_mb,peak_memory_mb,io_read_mb,io_write_mb,net_received_mb,net_sent_mb,minutes_seen,max_processes");
        foreach (var a in d.Apps)
            sb.AppendLine(string.Join(',', Q(a.Name), Q(a.Key), N(a.CpuAvg), N(a.CpuPeak), N(a.CpuSeconds / 3600),
                N(a.MemAvg / MB), N(a.MemPeak / MB), N(a.IoRead / MB), N(a.IoWrite / MB), N(a.NetRecv / MB), N(a.NetSend / MB),
                N(a.MinutesSeen), a.MaxInstances.ToString(Inv)));
        File.WriteAllText(apps, sb.ToString(), new UTF8Encoding(true));   // BOM so Excel reads accents correctly

        sb.Clear();
        sb.AppendLine("time,app,measure,value");
        foreach (var s in d.AppCpu)
            foreach (var p in s.Points) sb.AppendLine(string.Join(',', T(p.Time), Q(s.Label), "cpu_percent", N(p.Value)));
        foreach (var s in d.AppMemory)
            foreach (var p in s.Points) sb.AppendLine(string.Join(',', T(p.Time), Q(s.Label), "memory_mb", N(p.Value / MB)));
        File.WriteAllText(timeline, sb.ToString(), new UTF8Encoding(true));

        sb.Clear();
        sb.AppendLine("time,cpu_percent,memory_used_percent,disk_read_mb_per_s,disk_write_mb_per_s,net_received_mb_per_s,net_sent_mb_per_s");
        var cpu = d.SystemCpu.FirstOrDefault()?.Points ?? [];
        var mem = d.SystemMemory.FirstOrDefault()?.Points.ToDictionary(p => p.Time, p => p.Value) ?? [];
        var dr = d.SystemDisk.ElementAtOrDefault(0)?.Points.ToDictionary(p => p.Time, p => p.Value) ?? [];
        var dw = d.SystemDisk.ElementAtOrDefault(1)?.Points.ToDictionary(p => p.Time, p => p.Value) ?? [];
        var nr = d.SystemNetwork.ElementAtOrDefault(0)?.Points.ToDictionary(p => p.Time, p => p.Value) ?? [];
        var ns = d.SystemNetwork.ElementAtOrDefault(1)?.Points.ToDictionary(p => p.Time, p => p.Value) ?? [];
        foreach (var p in cpu)
            sb.AppendLine(string.Join(',', T(p.Time), N(p.Value), N(mem.GetValueOrDefault(p.Time)),
                N(dr.GetValueOrDefault(p.Time) / MB), N(dw.GetValueOrDefault(p.Time) / MB),
                N(nr.GetValueOrDefault(p.Time) / MB), N(ns.GetValueOrDefault(p.Time) / MB)));
        File.WriteAllText(system, sb.ToString(), new UTF8Encoding(true));

        return [apps, timeline, system];
    }

    private static string N(double v) => double.IsNaN(v) ? "" : v.ToString("0.###", Inv);
    private static string T(DateTime t) => t.ToString("yyyy-MM-dd HH:mm", Inv);
    private static string Q(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
