namespace VailITTopUsage.Model;

/// <summary>One app (all its processes added together) during one reading.</summary>
/// <param name="Key">Stable identity: the program's file name without .exe, lower case (e.g. "chrome").</param>
/// <param name="Name">What to show: the friendly description if known, otherwise the file name.</param>
/// <param name="CpuPercent">CPU use as a % of the WHOLE machine (all cores = 100 %).</param>
/// <param name="MemoryBytes">Memory, measured as chosen in Sampling > Memory.</param>
/// <param name="IoReadBytesPerSec">Disk and file reads (Windows counts all file I/O, not only the physical disk).</param>
/// <param name="NetRecvBytesPerSec">Only filled in when per-app network is on; otherwise 0.</param>
public sealed record AppUsage(
    string Key,
    string Name,
    int Instances,
    double CpuPercent,
    double MemoryBytes,
    double IoReadBytesPerSec,
    double IoWriteBytesPerSec,
    double NetRecvBytesPerSec,
    double NetSendBytesPerSec)
{
    public double IoBytesPerSec => IoReadBytesPerSec + IoWriteBytesPerSec;
    public double NetBytesPerSec => NetRecvBytesPerSec + NetSendBytesPerSec;
}

/// <summary>Machine-wide figures for one reading.</summary>
public sealed record SystemUsage(
    double CpuPercent,
    double MemoryUsedBytes,
    double MemoryTotalBytes,
    double DiskReadBytesPerSec,
    double DiskWriteBytesPerSec,
    double DiskBusyPercent,
    double NetRecvBytesPerSec,
    double NetSendBytesPerSec,
    int ProcessCount,
    double SelfCpuPercent,
    double SelfMemoryBytes)
{
    public double MemoryPercent => MemoryTotalBytes <= 0 ? 0 : 100.0 * MemoryUsedBytes / MemoryTotalBytes;
}

/// <summary>Everything measured in one reading.</summary>
/// <param name="Timestamp">When the reading was taken (local time).</param>
/// <param name="ElapsedSeconds">Seconds since the previous reading: rates are averages over this time.</param>
/// <param name="Apps">Every app seen, in no particular order.</param>
/// <param name="PerAppNetwork">True when the network columns of the apps contain real figures.</param>
public sealed record Snapshot(
    DateTime Timestamp,
    double ElapsedSeconds,
    SystemUsage System,
    IReadOnlyList<AppUsage> Apps,
    bool PerAppNetwork);
