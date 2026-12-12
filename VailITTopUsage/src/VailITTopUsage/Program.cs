// VailITTopUsage - entry point.
//
//   VailITTopUsage.exe                          start (opens the window unless General > StartMinimized)
//   VailITTopUsage.exe --minimized              start in the tray (used by Start with Windows)
//   VailITTopUsage.exe --settings <file>        use another settings file
//   VailITTopUsage.exe report <period> [formats]  create a report and exit, e.g.: report yesterday html,pdf
//                                               periods: hour, 24h, today, yesterday, week, 30days, month, lastmonth
//   VailITTopUsage.exe demo [folder]            fill a separate demo database with simulated data and create sample reports
//
// Only one copy runs at a time per Windows user: starting it again just opens the existing window.

using VailITTopUsage.Native;
using VailITTopUsage.Platform;
using VailITTopUsage.Storage;
using VailITTopUsage.Tools;
using VailITTopUsage.UI;

namespace VailITTopUsage;

internal static class Program
{
    private const string MutexName = @"Local\VailITTopUsage.SingleInstance";
    private const string ShowEventName = @"Local\VailITTopUsage.Show";

    [STAThread]
    private static int Main(string[] args)
    {
        string settingsPath = Option(args, "--settings") is { } p ? Path.GetFullPath(p) : SettingsStore.DefaultPath;
        var positional = Positional(args);
        string command = positional.Count > 0 ? positional[0].ToLowerInvariant() : "";

        var settings = SettingsStore.Load(settingsPath);
        Log.Initialize(settings.LogFolder);

        switch (command)
        {
            case "report": return RunReport(settings, positional.Skip(1).ToList());
            case "demo": return RunDemo(settings, positional.Count > 1 ? positional[1] : Path.Combine(settings.ResolvedDataFolder, "Demo"));
            case "help" or "/?" or "-h" or "--help":
                Console.WriteLine("VailITTopUsage [--minimized] [--settings file] | report <period> [html,pdf,csv] | demo [folder]");
                return 0;
        }

        bool elevatedRestart = args.Contains("--elevated");

        // Asks for admin rights first, before taking the single-instance lock, if the settings want them.
        if (settings.WantsAdministrator && !Elevation.IsAdministrator && !elevatedRestart)
        {
            if (Elevation.RestartAsAdministrator(args)) return 0;
            // Declined: carry on as a standard user (per-app network will show as unavailable).
        }

        using var mutex = new Mutex(initiallyOwned: false, MutexName);
        if (!TakeMutex(mutex, wait: elevatedRestart))
        {
            // Already running: ask that copy to show its window, and exit.
            try { using var show = EventWaitHandle.OpenExisting(ShowEventName); show.Set(); } catch { /* it is closing */ }
            return 0;
        }

        try
        {
            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            ApplicationConfiguration.Initialize();
            Application.SetColorMode(SystemColorMode.Classic);
            Application.ThreadException += (_, e) => Log.Error("Unexpected error", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unexpected error", e.ExceptionObject as Exception);

            Log.Info($"VailITTopUsage started ({(Elevation.IsAdministrator ? "administrator" : "standard user")}).");
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            bool minimized = args.Contains("--minimized") || settings.General.StartMinimized;
            var context = new TrayAppContext(settings, settingsPath, minimized);

            // Another copy was started: show our window.
            var ui = SynchronizationContext.Current!;
            var wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => ui.Post(_ => context.ShowMain(), null), null, Timeout.Infinite, executeOnlyOnce: false);
            Application.Run(context);
            wait.Unregister(null);
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static bool TakeMutex(Mutex mutex, bool wait)
    {
        try { return mutex.WaitOne(wait ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { return true; }   // the previous copy crashed: we own it now
    }

    // ------------------------------------------------------------------ command line

    private static int RunReport(AppSettings settings, List<string> rest)
    {
        NativeMethods.AttachConsole(NativeMethods.AttachParentProcess);
        if (rest.Count == 0 || !ReportRanges.TryParse(rest[0], out var range))
        {
            Console.Error.WriteLine("Usage: VailITTopUsage report <hour|24h|today|yesterday|week|30days|month|lastmonth> [html,pdf,csv]");
            return 2;
        }
        var formats = settings.Reports.DefaultFormats;
        if (rest.Count > 1)
        {
            formats = ReportFormats.None;
            foreach (var f in rest[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Enum.TryParse<ReportFormats>(f, ignoreCase: true, out var one)) formats |= one;
        }

        var (from, to) = ReportRanges.Resolve(range, DateTime.Now);
        var store = new UsageStore(settings.DatabasePath);
        foreach (var file in ReportService.Generate(store, settings, from, to, ReportRanges.Label(range), formats))
            Console.WriteLine(file);
        return 0;
    }

    private static int RunDemo(AppSettings real, string folder)
    {
        NativeMethods.AttachConsole(NativeMethods.AttachParentProcess);
        var demo = SettingsStore.Clone(real);
        demo.History.DataFolder = Path.GetFullPath(folder);
        demo.Reports.Folder = "";
        demo.Reports.CompanyName = "Demo (simulated data)";
        if (File.Exists(demo.DatabasePath)) File.Delete(demo.DatabasePath);

        Console.WriteLine($"Creating a week of simulated readings in {demo.DatabasePath} …");
        var store = new UsageStore(demo.DatabasePath);
        var today = DateTime.Today;
        DemoData.Seed(store, today.AddDays(-8), today, demo.History.AppsPerMinute);

        var now = today.AddMinutes(-1);
        foreach (var r in new[] { ReportRange.Last24Hours, ReportRange.Last7Days })
        {
            var (from, to) = ReportRanges.Resolve(r, now);
            foreach (var f in ReportService.Generate(store, demo, from, to, "DEMO (simulated data) – " + ReportRanges.Label(r), ReportFormats.All, now))
                Console.WriteLine("  " + f);
        }
        Console.WriteLine("Done. Open the files above to see what real reports look like.");
        return 0;
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static List<string> Positional(string[] args)
    {
        var list = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--settings") { i++; continue; }
            if (!args[i].StartsWith("--")) list.Add(args[i]);
        }
        return list;
    }
}
