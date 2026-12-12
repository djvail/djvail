using VailITTopUsage.Model;
using VailITTopUsage.Processing;
using VailITTopUsage.Storage;

namespace VailITTopUsage.Tools;

/// <summary>
/// Fills a SEPARATE database with simulated readings (a working week of an office PC) so you can see
/// what reports look like straight away. Used by "VailITTopUsage.exe demo". Never touches real data.
/// The readings go through the real MinuteAggregator, so the demo also exercises that code.
/// </summary>
public static class DemoData
{
    private sealed record DemoApp(string Key, string Name, double Cpu, double MemMB, double IoKBs, double NetKBs, int Instances, Func<DateTime, double> Activity);

    private const double MB = 1024 * 1024;

    public static void Seed(UsageStore store, DateTime from, DateTime to, int appsPerMinute = 25, int seed = 42)
    {
        var rnd = new Random(seed);
        static bool Work(DateTime t) => t.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && t.Hour is >= 8 and < 18;
        static double Lunch(DateTime t) => t.Hour == 12 ? 0.3 : 1;

        var apps = new List<DemoApp>
        {
            new("chrome", "Google Chrome", 9, 1900, 120, 400, 28, t => Work(t) ? Lunch(t) : 0.08),
            new("teams", "Microsoft Teams", 6, 950, 40, 600, 6, t => Work(t) ? (t.Hour is 10 or 14 ? 2.6 : 0.6) : 0.05),
            new("outlook", "Microsoft Outlook", 2.5, 520, 80, 60, 1, t => Work(t) ? 1 : 0.15),
            new("excel", "Microsoft Excel", 7, 640, 300, 5, 1, t => Work(t) && t.Hour is >= 13 and < 17 ? 1.4 : Work(t) ? 0.3 : 0),
            new("code", "Visual Studio Code", 4, 780, 60, 15, 12, t => Work(t) && t.Hour is >= 9 and < 12 ? 1.5 : Work(t) ? 0.4 : 0),
            new("msmpeng", "Antimalware Service Executable", 3, 260, 900, 2, 1, t => t.Hour == 12 ? 4 : 0.25),
            new("sqlservr", "SQL Server Windows NT", 3, 1400, 700, 30, 1, t => Work(t) ? 0.8 : 0.3),
            new("onedrive", "Microsoft OneDrive", 1.2, 180, 500, 900, 1, t => t.Hour is 9 or 17 ? 3 : 0.3),
            new("explorer", "Windows Explorer", 0.8, 160, 30, 0, 1, t => Work(t) ? 1 : 0.2),
            new("dwm", "Desktop Window Manager", 1.5, 120, 0, 0, 1, t => Work(t) ? 1 : 0.2),
            new("svchost", "Host Process for Windows Services", 1.2, 900, 120, 40, 85, _ => 1),
            new("backupagent", "Backup Agent", 22, 350, 9000, 4000, 1, t => t.Hour == 1 ? 1 : 0),
            new("tiworker", "Windows Modules Installer Worker", 18, 420, 3000, 200, 1, t => t.DayOfWeek == DayOfWeek.Wednesday && t.Hour is 3 or 4 ? 1 : 0),
            new("zoom", "Zoom Meetings", 8, 380, 20, 1200, 3, t => Work(t) && t.Hour == 11 ? 1.2 : 0),
            new("searchindexer", "Microsoft Windows Search Indexer", 1.5, 90, 400, 0, 1, t => Work(t) ? 0.3 : 0.9),
            new("vailittopusage", "VailITTopUsage", 0.05, 26, 1, 0, 1, _ => 1),
        };
        for (int i = 0; i < 14; i++)   // small background apps that end up in "(other apps)"
            apps.Add(new($"helper{i}", $"Helper Service {i + 1}", 0.05 + 0.01 * i, 8 + i, 1, 0, 1, _ => 1));

        var agg = new MinuteAggregator(appsPerMinute);
        long totalMem = 16L * 1024 * 1024 * 1024;
        int count = 0;
        for (var t = from; t < to; t = t.AddMinutes(1))
        {
            // The PC is switched off overnight on Friday and on Sunday, so reports show gaps.
            if (t.DayOfWeek == DayOfWeek.Sunday || (t.DayOfWeek == DayOfWeek.Friday && t.Hour >= 20)) continue;

            var list = new List<AppUsage>(apps.Count);
            double cpuSum = 0, memSum = 0, ioR = 0, ioW = 0, netR = 0, netS = 0;
            foreach (var a in apps)
            {
                double act = a.Activity(t);
                double noise = 0.6 + rnd.NextDouble() * 0.8;
                bool running = act > 0 || a.Key.StartsWith("helper") || a.Key is "svchost" or "dwm" or "explorer" or "msmpeng" or "vailittopusage";
                if (!running) continue;
                double cpu = Math.Min(95, a.Cpu * act * noise);
                double mem = a.MemMB * MB * (0.85 + 0.3 * Math.Min(1.5, act)) * (0.95 + rnd.NextDouble() * 0.1);
                double io = a.IoKBs * 1024 * act * noise;
                double net = a.NetKBs * 1024 * act * noise;
                list.Add(new AppUsage(a.Key, a.Name, a.Instances, cpu, mem, io * 0.6, io * 0.4, net * 0.7, net * 0.3));
                cpuSum += cpu; memSum += mem; ioR += io * 0.6; ioW += io * 0.4; netR += net * 0.7; netS += net * 0.3;
            }

            var sys = new SystemUsage(Math.Min(100, cpuSum + 2), memSum + 3.2 * 1024 * MB, totalMem,
                ioR * 0.7, ioW * 0.8, Math.Min(100, (ioR + ioW) / MB * 4), netR, netS, 240 + list.Count, 0.05, 26 * MB);

            // Two readings per simulated minute, 30 s apart, to exercise the time weighting.
            foreach (var at in new[] { t.AddSeconds(29), t.AddSeconds(59) })
            {
                var rec = agg.Add(new Snapshot(at, 30, sys, list, PerAppNetwork: true));
                if (rec is not null) { store.WriteMinute(rec); count++; }
            }
        }
        if (agg.Flush() is { } last) store.WriteMinute(last);
        store.RollupHours(to.AddHours(1));
        Log.Info($"Demo data: {count} minutes written.");
    }
}
