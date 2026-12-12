using VailITTopUsage.Model;
using VailITTopUsage.Storage;

namespace VailITTopUsage.Reporting;

/// <summary>Reads the history for a period and works out everything a report shows.</summary>
public static class ReportBuilder
{
    /// <summary>Lines on the "top apps over time" charts. More than five lines becomes unreadable.</summary>
    public const int LinesPerChart = 5;
    private const int MaxSlots = 8;
    private const int MaxHeatmapRows = 15;

    private static readonly int[] BucketMinutes = [1, 2, 5, 10, 15, 30, 60, 120, 180, 360, 720, 1440, 2880, 10080];

    public static ReportData Build(UsageStore store, DateTime from, DateTime to, int topApps,
        string title, string companyName, DateTime? now = null)
    {
        var generated = now ?? DateTime.Now;

        // Short periods use the per-minute history; long ones (or ones older than the per-minute
        // history goes back) use the hourly summary, which is far smaller.
        var oldestMinute = store.OldestMinute();
        bool hourly = (to - from).TotalHours > 48 || oldestMinute is null || oldestMinute > from.AddMinutes(30);
        if (hourly)
        {
            store.RollupHours(generated);
            // If there is no hourly data yet (e.g. the app has only run for a few minutes), fall back to minutes.
            if (store.ReadSystemRows(from, to, hourly: true).Count == 0) hourly = false;
        }

        var sys = store.ReadSystemRows(from, to, hourly);
        var rows = store.ReadAppRows(from, to, hourly);
        double rowMinutes = hourly ? 60 : 1;

        double total = sys.Sum(s => s.Minutes);
        double W(Func<SystemPeriodRow, double> f) => total <= 0 ? 0 : sys.Sum(s => f(s) * s.Minutes) / total;
        double Bytes(Func<SystemPeriodRow, double> rate) => sys.Sum(s => rate(s) * s.Minutes * 60);
        var peakRow = sys.Count == 0 ? null : sys.MaxBy(s => s.CpuPercent);

        // ---- Per-app totals
        var summaries = rows.GroupBy(r => r.Key).Select(g =>
        {
            double appMinutes = g.Sum(r => r.Minutes);
            double cpuMinutes = g.Sum(r => r.CpuPercent * r.Minutes);
            return new AppSummary(g.Key, g.Last().Name,
                CpuAvg: total <= 0 ? 0 : cpuMinutes / total,
                CpuPeak: g.Max(r => r.CpuPercent),
                // % of machine x minutes -> seconds of one CPU core (the report is made on the machine measured).
                CpuSeconds: cpuMinutes * 60 / 100.0 * Environment.ProcessorCount,
                MemAvg: appMinutes <= 0 ? 0 : g.Sum(r => r.MemoryAvgBytes * r.Minutes) / appMinutes,
                MemPeak: g.Max(r => r.MemoryMaxBytes),
                IoRead: g.Sum(r => r.IoReadBytes), IoWrite: g.Sum(r => r.IoWriteBytes),
                NetRecv: g.Sum(r => r.NetRecvBytes), NetSend: g.Sum(r => r.NetSendBytes),
                MinutesSeen: g.Count() * rowMinutes, MaxInstances: g.Max(r => r.Instances), ColorSlot: -1);
        }).ToList();

        var real = summaries.Where(a => !a.IsOther).ToList();
        var topCpu = real.OrderByDescending(a => a.CpuAvg).Take(topApps).ToList();
        var topMem = real.OrderByDescending(a => a.MemAvg).Take(topApps).ToList();

        // Colour follows the app, never its rank: each app gets one colour used in every chart.
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var a in topCpu.Take(LinesPerChart).Concat(topMem.Take(LinesPerChart)).Concat(topCpu))
            if (slots.Count < MaxSlots && !slots.ContainsKey(a.Key)) slots[a.Key] = slots.Count;
        AppSummary Paint(AppSummary a) => a with { ColorSlot = slots.TryGetValue(a.Key, out int s) ? s : -1 };

        summaries = summaries.Select(Paint).OrderBy(a => a.IsOther).ThenByDescending(a => a.CpuAvg).ToList();
        var byKey = summaries.ToDictionary(a => a.Key);
        topCpu = topCpu.Select(a => byKey[a.Key]).ToList();
        topMem = topMem.Select(a => byKey[a.Key]).ToList();
        var topIo = real.OrderByDescending(a => a.Io).Where(a => a.Io > 0).Take(topApps).Select(a => byKey[a.Key]).ToList();
        var topNet = real.OrderByDescending(a => a.Net).Where(a => a.Net > 0).Take(topApps).Select(a => byKey[a.Key]).ToList();

        // ---- Time buckets
        var bucket = PickBucket(to - from, 120, rowMinutes);
        var heatBucket = PickBucket(to - from, 48, rowMinutes);

        var sysByBucket = sys.GroupBy(s => Floor(s.Start, bucket)).OrderBy(g => g.Key).ToList();
        Series SysSeries(string label, int slot, Func<SystemPeriodRow, double> f) => new(label, slot,
            sysByBucket.Select(g => new TimePoint(g.Key, g.Sum(s => f(s) * s.Minutes) / Math.Max(1e-9, g.Sum(s => s.Minutes)))).ToList());

        var sysMinutesPerBucket = sysByBucket.ToDictionary(g => g.Key, g => g.Sum(s => s.Minutes));

        List<Series> AppSeries(IEnumerable<AppSummary> apps, bool memory)
        {
            var list = new List<Series>();
            foreach (var app in apps)
            {
                var pts = rows.Where(r => r.Key == app.Key)
                    .GroupBy(r => Floor(r.Start, bucket))
                    .OrderBy(g => g.Key)
                    .Select(g => new TimePoint(g.Key, memory
                        ? g.Sum(r => r.MemoryAvgBytes * r.Minutes) / Math.Max(1e-9, g.Sum(r => r.Minutes))
                        : g.Sum(r => r.CpuPercent * r.Minutes) / Math.Max(1e-9, sysMinutesPerBucket.GetValueOrDefault(g.Key, 1))))
                    .ToList();
                list.Add(new Series(app.Name, app.ColorSlot, pts));
            }
            return list;
        }

        Heatmap? Heat(IReadOnlyList<AppSummary> apps, bool memory)
        {
            if (apps.Count == 0 || sys.Count == 0) return null;
            var picked = apps.Take(MaxHeatmapRows).ToList();
            var cols = new List<DateTime>();
            for (var t = Floor(from, heatBucket); t < to; t = t.Add(heatBucket)) cols.Add(t);
            var colIndex = cols.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
            var sysMin = new double[cols.Count];
            foreach (var s in sys)
                if (colIndex.TryGetValue(Floor(s.Start, heatBucket), out int c)) sysMin[c] += s.Minutes;

            var values = new double[picked.Count, cols.Count];
            var weight = new double[picked.Count, cols.Count];
            var rowIndex = picked.Select((a, i) => (a.Key, i)).ToDictionary(x => x.Key, x => x.i);
            foreach (var r in rows)
            {
                if (!rowIndex.TryGetValue(r.Key, out int ri) || !colIndex.TryGetValue(Floor(r.Start, heatBucket), out int ci)) continue;
                values[ri, ci] += (memory ? r.MemoryAvgBytes : r.CpuPercent) * r.Minutes;
                weight[ri, ci] += r.Minutes;
            }
            for (int ri = 0; ri < picked.Count; ri++)
                for (int ci = 0; ci < cols.Count; ci++)
                {
                    double div = memory ? weight[ri, ci] : sysMin[ci];
                    values[ri, ci] = sysMin[ci] <= 0 ? double.NaN : div <= 0 ? 0 : values[ri, ci] / div;
                }
            return new Heatmap(picked.Select(a => a.Name).ToList(), cols, heatBucket, values);
        }

        return new ReportData
        {
            Title = title,
            CompanyName = companyName,
            MachineName = Environment.MachineName,
            From = from,
            To = to,
            GeneratedAt = generated,
            Resolution = hourly ? "hourly" : "per-minute",
            Bucket = bucket,
            HasNetworkPerApp = rows.Any(r => r.NetRecvBytes + r.NetSendBytes > 0),
            MinutesRecorded = total,
            CpuAvg = W(s => s.CpuPercent),
            CpuPeak = peakRow?.CpuPercent ?? 0,
            CpuPeakTime = peakRow?.Start ?? from,
            MemAvgPercent = total <= 0 ? 0 : sys.Sum(s => Pct(s) * s.Minutes) / total,
            MemPeakPercent = sys.Count == 0 ? 0 : sys.Max(Pct),
            MemTotalBytes = sys.Count == 0 ? 0 : sys.Max(s => s.MemoryTotalBytes),
            DiskReadBytes = Bytes(s => s.DiskReadBytesPerSec),
            DiskWriteBytes = Bytes(s => s.DiskWriteBytesPerSec),
            NetRecvBytes = Bytes(s => s.NetRecvBytesPerSec),
            NetSendBytes = Bytes(s => s.NetSendBytesPerSec),
            SelfCpuAvg = W(s => s.SelfCpuPercent),
            SelfMemAvg = W(s => s.SelfMemoryBytes),
            Apps = summaries,
            TopByCpu = topCpu,
            TopByMemory = topMem,
            TopByIo = topIo,
            TopByNetwork = topNet,
            SystemCpu = [SysSeries("Total CPU", 0, s => s.CpuPercent)],
            SystemMemory = [SysSeries("Memory in use", 0, Pct)],
            SystemDisk = [SysSeries("Read", 0, s => s.DiskReadBytesPerSec), SysSeries("Write", 1, s => s.DiskWriteBytesPerSec)],
            SystemNetwork = [SysSeries("Received", 0, s => s.NetRecvBytesPerSec), SysSeries("Sent", 1, s => s.NetSendBytesPerSec)],
            AppCpu = AppSeries(topCpu.Take(LinesPerChart), memory: false),
            AppMemory = AppSeries(topMem.Take(LinesPerChart), memory: true),
            CpuHeatmap = Heat(topCpu, memory: false),
            MemoryHeatmap = Heat(topMem, memory: true),
            Alerts = store.ReadAlerts(from, to),
        };

        static double Pct(SystemPeriodRow s) => s.MemoryTotalBytes <= 0 ? 0 : 100 * s.MemoryUsedBytes / s.MemoryTotalBytes;
    }

    /// <summary>The smallest "nice" bucket that gives at most <paramref name="maxBuckets"/> buckets.</summary>
    internal static TimeSpan PickBucket(TimeSpan range, int maxBuckets, double minMinutes)
    {
        foreach (int m in BucketMinutes)
            if (m >= minMinutes && range.TotalMinutes / m <= maxBuckets) return TimeSpan.FromMinutes(m);
        return TimeSpan.FromMinutes(BucketMinutes[^1]);
    }

    /// <summary>Rounds a time down to a bucket boundary (days start at midnight local time).</summary>
    internal static DateTime Floor(DateTime t, TimeSpan bucket)
    {
        if (bucket.TotalDays >= 7) return t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7));   // weeks start on Monday
        if (bucket.TotalDays >= 1) return t.Date;
        long ticks = (t - t.Date).Ticks / bucket.Ticks * bucket.Ticks;
        return t.Date.AddTicks(ticks);
    }
}
