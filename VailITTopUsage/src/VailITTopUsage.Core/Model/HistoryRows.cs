namespace VailITTopUsage.Model;

/// <summary>
/// One app over one stored period (a minute, or an hour in the hourly summary).
/// Byte figures are TOTALS over the period; CPU is the average % of the machine over the period.
/// </summary>
/// <param name="Minutes">How many minutes of readings this row covers (1 for a minute row, up to 60 for an hour).</param>
public sealed record AppPeriodRow(
    DateTime Start,
    string Key,
    string Name,
    double CpuPercent,
    double CpuMaxPercent,
    double MemoryAvgBytes,
    double MemoryMaxBytes,
    double IoReadBytes,
    double IoWriteBytes,
    double NetRecvBytes,
    double NetSendBytes,
    int Instances,
    double Minutes);

/// <summary>The machine over one stored period. Rates are per-second averages over the period.</summary>
public sealed record SystemPeriodRow(
    DateTime Start,
    double CpuPercent,
    double CpuMaxPercent,
    double MemoryUsedBytes,
    double MemoryTotalBytes,
    double DiskReadBytesPerSec,
    double DiskWriteBytesPerSec,
    double DiskBusyPercent,
    double NetRecvBytesPerSec,
    double NetSendBytesPerSec,
    int ProcessCount,
    double SelfCpuPercent,
    double SelfMemoryBytes,
    double Minutes);

/// <summary>A minute of history, ready to be written to the database.</summary>
public sealed record MinuteRecord(DateTime Start, SystemPeriodRow System, IReadOnlyList<AppPeriodRow> Apps);

/// <summary>An alert that fired.</summary>
public sealed record AlertEvent(DateTime Time, string Rule, string App, string Metric, double Value, double Threshold, bool Notify)
{
    public string Message => App.Length == 0
        ? $"{Rule}: {Metric} is {Value:N1} (limit {Threshold:N1})"
        : $"{Rule}: {App} {Metric} is {Value:N1} (limit {Threshold:N1})";
}
