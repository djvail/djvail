using VailITTopUsage.Model;

namespace VailITTopUsage.Reporting;

/// <summary>One app over the whole report period.</summary>
/// <param name="CpuAvg">Average % of the whole machine over the period.</param>
/// <param name="CpuPeak">Highest one-minute (or one-hour, for long reports) average.</param>
/// <param name="MemAvg">Average memory while it was running.</param>
/// <param name="ColorSlot">0-7 = one of the eight chart colours; -1 = shown in grey.</param>
public sealed record AppSummary(
    string Key, string Name,
    double CpuAvg, double CpuPeak, double CpuSeconds,
    double MemAvg, double MemPeak,
    double IoRead, double IoWrite, double NetRecv, double NetSend,
    double MinutesSeen, int MaxInstances, int ColorSlot)
{
    public bool IsOther => Key == Processing.MinuteAggregator.OtherKey;
    public double Io => IoRead + IoWrite;
    public double Net => NetRecv + NetSend;
}

/// <summary>A point in time with a value (for line charts).</summary>
public readonly record struct TimePoint(DateTime Time, double Value);

/// <summary>A line on a time chart.</summary>
public sealed record Series(string Label, int ColorSlot, IReadOnlyList<TimePoint> Points);

/// <summary>Apps (rows) x time buckets (columns).</summary>
public sealed record Heatmap(IReadOnlyList<string> Rows, IReadOnlyList<DateTime> Columns, TimeSpan Bucket, double[,] Values);

/// <summary>Everything a report shows. Built once, then written as HTML, PDF and/or CSV.</summary>
public sealed class ReportData
{
    public required string Title { get; init; }
    public required string CompanyName { get; init; }
    public required string MachineName { get; init; }
    public required DateTime From { get; init; }
    public required DateTime To { get; init; }
    public required DateTime GeneratedAt { get; init; }
    /// <summary>"per-minute" or "hourly": which history table the figures come from.</summary>
    public required string Resolution { get; init; }
    public required TimeSpan Bucket { get; init; }
    public required bool HasNetworkPerApp { get; init; }

    // Machine-wide summary
    public double MinutesRecorded { get; init; }
    public double CpuAvg { get; init; }
    public double CpuPeak { get; init; }
    public DateTime CpuPeakTime { get; init; }
    public double MemAvgPercent { get; init; }
    public double MemPeakPercent { get; init; }
    public double MemTotalBytes { get; init; }
    public double DiskReadBytes { get; init; }
    public double DiskWriteBytes { get; init; }
    public double NetRecvBytes { get; init; }
    public double NetSendBytes { get; init; }
    public double SelfCpuAvg { get; init; }
    public double SelfMemAvg { get; init; }

    /// <summary>Every app, busiest CPU first. "(other apps)" is included, last.</summary>
    public IReadOnlyList<AppSummary> Apps { get; init; } = [];
    /// <summary>The top N apps by CPU (no "(other apps)").</summary>
    public IReadOnlyList<AppSummary> TopByCpu { get; init; } = [];
    public IReadOnlyList<AppSummary> TopByMemory { get; init; } = [];
    public IReadOnlyList<AppSummary> TopByIo { get; init; } = [];
    public IReadOnlyList<AppSummary> TopByNetwork { get; init; } = [];

    public IReadOnlyList<Series> SystemCpu { get; init; } = [];
    public IReadOnlyList<Series> SystemMemory { get; init; } = [];
    public IReadOnlyList<Series> SystemDisk { get; init; } = [];
    public IReadOnlyList<Series> SystemNetwork { get; init; } = [];
    public IReadOnlyList<Series> AppCpu { get; init; } = [];
    public IReadOnlyList<Series> AppMemory { get; init; } = [];

    public Heatmap? CpuHeatmap { get; init; }
    public Heatmap? MemoryHeatmap { get; init; }

    public IReadOnlyList<AlertEvent> Alerts { get; init; } = [];

    public bool IsEmpty => MinutesRecorded <= 0;
}
