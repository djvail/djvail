using VailITTopUsage.Alerts;
using VailITTopUsage.Collection;
using VailITTopUsage.Processing;
using VailITTopUsage.Storage;

namespace VailITTopUsage.Services;

/// <summary>One point of the live trend charts (kept in memory for the last few minutes).</summary>
internal sealed record TrendPoint(DateTime Time, double Cpu, double MemoryPercent, double DiskBytesPerSec,
    double NetBytesPerSec, (string Key, string Name, double Cpu)[] TopApps);

/// <summary>
/// The heart of the app. A single timer takes a reading, feeds the minute history, checks alerts and
/// tells the window (if open) to update.
///
/// How it stays light:
///  * one reading = a handful of cheap Windows calls (see Collection/*), no WMI, no per-process handles;
///  * the timer is re-armed after each reading, so readings can never pile up;
///  * every 2 s while the window is open, every 15 s while it is hidden (both configurable) -
///    CPU and I/O come from Windows' running totals, so a slower rate loses no accuracy, only detail;
///  * the database is written once a minute, in one transaction.
/// </summary>
internal sealed class MonitorEngine : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Sampler _sampler;
    private readonly MinuteAggregator _aggregator;
    private readonly AlertEngine _alerts;
    private readonly System.Threading.Timer _timer;
    private readonly Queue<TrendPoint> _trend = new();
    private UsageStore _store;
    private AppSettings _settings;
    private bool _visible;
    private bool _disposed;
    private DateTime _nextMaintenance = DateTime.Now.AddMinutes(2);
    private int _autoReportRunning;

    public MonitorEngine(AppSettings settings)
    {
        _settings = settings;
        _store = new UsageStore(settings.DatabasePath);
        _sampler = new Sampler(settings);
        _sampler.UpdateNetwork();
        _aggregator = new MinuteAggregator(settings.History.AppsPerMinute);
        _alerts = new AlertEngine(settings.Alerts);
        _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised on a background thread after every reading.</summary>
    public event Action<Snapshot>? SnapshotTaken;
    /// <summary>Raised on a background thread when an alert rule fires.</summary>
    public event Action<AlertEvent>? AlertRaised;

    public Snapshot? Latest { get; private set; }
    public UsageStore Store => _store;
    public AppSettings Settings => _settings;
    public string? NetworkError => _sampler.NetworkError;
    public bool NetworkRunning => _sampler.NetworkRunning;
    public string? PathFor(string key) => _sampler.Names.PathFor(key.Split('#')[0]);

    public TimeSpan Interval => TimeSpan.FromSeconds(_visible ? _settings.Sampling.VisibleIntervalSeconds : _settings.Sampling.HiddenIntervalSeconds);

    public TrendPoint[] Trend
    {
        get { lock (_trend) return [.. _trend]; }
    }

    /// <summary>The window tells the engine when it is shown or hidden, to switch reading speed.</summary>
    public void SetVisible(bool visible)
    {
        if (_visible == visible) return;
        _visible = visible;
        if (visible && !_disposed) _timer.Change(TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan);   // fresh figures straight away
    }

    public void ApplySettings(AppSettings settings)
    {
        lock (_gate)
        {
            bool newStore = settings.DatabasePath != _settings.DatabasePath;
            _settings = settings;
            if (newStore)
            {
                if (_aggregator.Flush() is { } rec) SafeWrite(rec);
                _store = new UsageStore(settings.DatabasePath);
            }
            _sampler.ApplySettings(settings);
            _aggregator.AppsPerMinute = settings.History.AppsPerMinute;
            _alerts.Update(settings.Alerts);
        }
    }

    private void Tick()
    {
        try
        {
            Snapshot snap;
            List<AlertEvent> fired;
            lock (_gate)
            {
                if (_disposed) return;
                snap = _sampler.Take();
                Latest = snap;

                if (_settings.History.Enabled && _aggregator.Add(snap) is { } minute)
                    SafeWrite(minute);

                fired = _alerts.Evaluate(snap);
                foreach (var a in fired)
                {
                    Log.Info($"Alert: {a.Message}");
                    try { _store.WriteAlert(a); } catch (Exception ex) { Log.Error("Could not save alert", ex); }
                }

                if (DateTime.Now >= _nextMaintenance) Maintenance();
            }

            AddTrend(snap);
            SnapshotTaken?.Invoke(snap);
            foreach (var a in fired) AlertRaised?.Invoke(a);
        }
        catch (Exception ex)
        {
            Log.Error("Reading failed", ex);
        }
        finally
        {
            if (!_disposed) _timer.Change(Interval, Timeout.InfiniteTimeSpan);
        }
    }

    private void AddTrend(Snapshot s)
    {
        var top = s.Apps.OrderByDescending(a => a.CpuPercent).Take(8).Select(a => (a.Key, a.Name, a.CpuPercent)).ToArray();
        var p = new TrendPoint(s.Timestamp, s.System.CpuPercent, s.System.MemoryPercent,
            s.System.DiskReadBytesPerSec + s.System.DiskWriteBytesPerSec,
            s.System.NetRecvBytesPerSec + s.System.NetSendBytesPerSec, top);
        var cut = s.Timestamp.AddMinutes(-_settings.Sampling.TrendMinutes);
        lock (_trend)
        {
            _trend.Enqueue(p);
            while (_trend.Count > 0 && _trend.Peek().Time < cut) _trend.Dequeue();
        }
    }

    private void SafeWrite(MinuteRecord rec)
    {
        try { _store.WriteMinute(rec); }
        catch (Exception ex) { Log.Error("Could not save the minute's history", ex); }
    }

    /// <summary>Once an hour: hourly summary, delete old history and old report files, automatic daily report.</summary>
    private void Maintenance()
    {
        var now = DateTime.Now;
        _nextMaintenance = now.AddHours(1);
        try
        {
            _store.RollupHours(now);
            _store.Cleanup(now, _settings.History.MinuteKeepDays, _settings.History.HourKeepDays);
            ReportService.CleanupOldReports(_settings, now);
        }
        catch (Exception ex)
        {
            Log.Error("Maintenance failed", ex);
        }

        if (_settings.Reports.AutoDailyReport && now.TimeOfDay >= TimeSpan.FromMinutes(5))
        {
            // Check again shortly after midnight rather than waiting a whole hour.
            var tomorrow = now.Date.AddDays(1).AddMinutes(6);
            if (tomorrow < _nextMaintenance) _nextMaintenance = tomorrow;
            AutoDailyReport(now);
        }
    }

    private void AutoDailyReport(DateTime now)
    {
        var settings = _settings;
        var (from, to) = ReportRanges.Resolve(ReportRange.Yesterday, now);
        string marker = Path.Combine(settings.ReportsFolder, $"TopUsage_{from:yyyy-MM-dd}_Daily*");
        if (Directory.Exists(settings.ReportsFolder) &&
            Directory.EnumerateFiles(settings.ReportsFolder, Path.GetFileName(marker)).Any()) return;
        if (Interlocked.Exchange(ref _autoReportRunning, 1) == 1) return;

        var store = _store;
        Task.Run(() =>
        {
            try { ReportService.Generate(store, settings, from, to, $"Daily {from:yyyy-MM-dd}", settings.Reports.DefaultFormats); }
            catch (Exception ex) { Log.Error("Automatic daily report failed", ex); }
            finally { Interlocked.Exchange(ref _autoReportRunning, 0); }
        });
    }

    /// <summary>Saves the minute so far, so a report made right now includes the latest readings.</summary>
    public void SaveCurrentMinute()
    {
        lock (_gate)
        {
            if (_settings.History.Enabled && _aggregator.Peek() is { } rec) SafeWrite(rec);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _timer.Dispose();
        lock (_gate)
        {
            if (_settings.History.Enabled && _aggregator.Flush() is { } rec) SafeWrite(rec);   // nothing lost at exit
        }
        _sampler.Dispose();
    }
}
