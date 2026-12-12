using VailITTopUsage.Model;

namespace VailITTopUsage.Processing;

/// <summary>
/// Turns readings (every 2 s, 15 s, whatever the interval is) into one history record per minute.
///
/// Each reading's rates are weighted by how many seconds it covers, so the minute's figures are
/// true averages whatever the reading interval was. Only the busiest apps are stored for each minute
/// (top N by CPU, by memory, by I/O and by network, combined); the rest are added together as
/// "(other apps)", which keeps the database small without losing the totals.
/// </summary>
public sealed class MinuteAggregator(int appsPerMinute)
{
    public const string OtherKey = "~other";
    public const string OtherName = "(other apps)";

    private sealed class AppAcc
    {
        public string Name = "";
        public double CpuSeconds, CpuMax, MemSeconds, MemMax, IoRead, IoWrite, NetRecv, NetSend, Seconds;
        public int Instances;
    }

    private readonly Dictionary<string, AppAcc> _apps = new(StringComparer.Ordinal);
    private DateTime _minute = DateTime.MinValue;
    private double _seconds, _cpuSec, _cpuMax, _memUsedSec, _memTotal, _diskR, _diskW, _diskBusySec,
        _netR, _netS, _selfCpuSec, _selfMemSec;
    private int _processes;

    public int AppsPerMinute { get; set; } = appsPerMinute;

    /// <summary>Adds a reading. Returns the previous minute's record when this reading starts a new minute.</summary>
    public MinuteRecord? Add(Snapshot s)
    {
        var minute = TruncateToMinute(s.Timestamp);
        MinuteRecord? done = null;
        if (minute != _minute)
        {
            done = Flush();
            _minute = minute;
        }

        double dt = Math.Max(0.001, s.ElapsedSeconds);
        _seconds += dt;
        var sys = s.System;
        _cpuSec += sys.CpuPercent * dt;
        _cpuMax = Math.Max(_cpuMax, sys.CpuPercent);
        _memUsedSec += sys.MemoryUsedBytes * dt;
        _memTotal = sys.MemoryTotalBytes;
        _diskR += sys.DiskReadBytesPerSec * dt;
        _diskW += sys.DiskWriteBytesPerSec * dt;
        _diskBusySec += sys.DiskBusyPercent * dt;
        _netR += sys.NetRecvBytesPerSec * dt;
        _netS += sys.NetSendBytesPerSec * dt;
        _selfCpuSec += sys.SelfCpuPercent * dt;
        _selfMemSec += sys.SelfMemoryBytes * dt;
        _processes = Math.Max(_processes, sys.ProcessCount);

        foreach (var a in s.Apps)
        {
            if (!_apps.TryGetValue(a.Key, out var acc))
                _apps[a.Key] = acc = new AppAcc();
            acc.Name = a.Name;
            acc.CpuSeconds += a.CpuPercent * dt;
            acc.CpuMax = Math.Max(acc.CpuMax, a.CpuPercent);
            acc.MemSeconds += a.MemoryBytes * dt;
            acc.MemMax = Math.Max(acc.MemMax, a.MemoryBytes);
            acc.IoRead += a.IoReadBytesPerSec * dt;
            acc.IoWrite += a.IoWriteBytesPerSec * dt;
            acc.NetRecv += a.NetRecvBytesPerSec * dt;
            acc.NetSend += a.NetSendBytesPerSec * dt;
            acc.Instances = Math.Max(acc.Instances, a.Instances);
            acc.Seconds += dt;
        }

        return done;
    }

    /// <summary>Returns whatever has been gathered for the current minute (e.g. when the app closes), and starts afresh.</summary>
    public MinuteRecord? Flush() => Build(reset: true);

    /// <summary>
    /// The current minute so far, WITHOUT starting afresh. Saving it lets a report made right now include
    /// the last few seconds; the full minute replaces it in the database when the minute ends.
    /// </summary>
    public MinuteRecord? Peek() => Build(reset: false);

    private MinuteRecord? Build(bool reset)
    {
        if (_seconds <= 0 || _minute == DateTime.MinValue)
        {
            if (reset) Reset();
            return null;
        }

        double t = _seconds;
        double minutes = Math.Min(1.0, t / 60.0);
        var system = new SystemPeriodRow(_minute, _cpuSec / t, _cpuMax, _memUsedSec / t, _memTotal,
            _diskR / t, _diskW / t, _diskBusySec / t, _netR / t, _netS / t, _processes,
            _selfCpuSec / t, _selfMemSec / t, minutes);

        AppPeriodRow Row(string key, AppAcc a) => new(_minute, key, a.Name,
            a.CpuSeconds / t, a.CpuMax,
            a.Seconds > 0 ? a.MemSeconds / a.Seconds : 0, a.MemMax,
            a.IoRead, a.IoWrite, a.NetRecv, a.NetSend, a.Instances, minutes);

        // Keep the union of the top N by each measure.
        int n = AppsPerMinute;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in _apps.OrderByDescending(p => p.Value.CpuSeconds).Take(n)) keep.Add(k.Key);
        foreach (var k in _apps.OrderByDescending(p => p.Value.MemSeconds).Take(n)) keep.Add(k.Key);
        foreach (var k in _apps.OrderByDescending(p => p.Value.IoRead + p.Value.IoWrite).Take(n)) keep.Add(k.Key);
        foreach (var k in _apps.Where(p => p.Value.NetRecv + p.Value.NetSend > 0)
                     .OrderByDescending(p => p.Value.NetRecv + p.Value.NetSend).Take(n)) keep.Add(k.Key);

        var rows = new List<AppPeriodRow>(keep.Count + 1);
        var other = new AppAcc { Name = OtherName };
        foreach (var (key, a) in _apps)
        {
            if (keep.Contains(key))
            {
                rows.Add(Row(key, a));
                continue;
            }
            other.CpuSeconds += a.CpuSeconds;
            other.MemSeconds += a.MemSeconds;   // sums of memory over time: divided by t below
            other.IoRead += a.IoRead;
            other.IoWrite += a.IoWrite;
            other.NetRecv += a.NetRecv;
            other.NetSend += a.NetSend;
            other.Instances += a.Instances;
        }
        if (other.Instances > 0)
        {
            other.Seconds = t;
            other.CpuMax = other.CpuSeconds / t;
            other.MemMax = other.MemSeconds / t;
            rows.Add(Row(OtherKey, other));
        }

        var record = new MinuteRecord(_minute, system, rows);
        if (reset) Reset();
        return record;
    }

    private void Reset()
    {
        _apps.Clear();
        _seconds = _cpuSec = _cpuMax = _memUsedSec = _memTotal = _diskR = _diskW = _diskBusySec = 0;
        _netR = _netS = _selfCpuSec = _selfMemSec = 0;
        _processes = 0;
    }

    public static DateTime TruncateToMinute(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Kind);
}
