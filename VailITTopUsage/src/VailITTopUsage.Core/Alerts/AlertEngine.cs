using VailITTopUsage.Configuration;
using VailITTopUsage.Model;

namespace VailITTopUsage.Alerts;

/// <summary>
/// Checks every reading against the alert rules in settings.json (Alerts > Rules).
/// A rule fires when its value has stayed above the threshold for ForSeconds, then stays quiet for
/// CooldownMinutes (per rule and per app). There are no rules by default.
/// </summary>
public sealed class AlertEngine
{
    private readonly Dictionary<(int Rule, string App), DateTime> _overSince = [];
    private readonly Dictionary<(int Rule, string App), DateTime> _lastFired = [];
    private AlertSettings _settings;

    public AlertEngine(AlertSettings settings) => _settings = settings;

    public void Update(AlertSettings settings)
    {
        _settings = settings;
        _overSince.Clear();
        _lastFired.Clear();
    }

    public List<AlertEvent> Evaluate(Snapshot s)
    {
        var fired = new List<AlertEvent>();
        if (!_settings.Enabled || _settings.Rules.Count == 0) return fired;

        for (int i = 0; i < _settings.Rules.Count; i++)
        {
            var rule = _settings.Rules[i];
            if (!rule.Enabled) continue;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (app, display, value) in Values(rule, s))
            {
                seen.Add(app);
                var key = (i, app);
                if (value <= rule.Threshold)
                {
                    _overSince.Remove(key);
                    continue;
                }

                if (!_overSince.TryGetValue(key, out var since))
                    _overSince[key] = since = s.Timestamp.AddSeconds(-s.ElapsedSeconds);
                if ((s.Timestamp - since).TotalSeconds < rule.ForSeconds) continue;
                if (_lastFired.TryGetValue(key, out var last) && (s.Timestamp - last).TotalMinutes < rule.CooldownMinutes) continue;

                _lastFired[key] = s.Timestamp;
                fired.Add(new AlertEvent(s.Timestamp, rule.Name, display, Label(rule.Metric), value, rule.Threshold, rule.Notify));
            }

            // Apps that have gone away start from scratch next time.
            foreach (var key in _overSince.Keys.Where(k => k.Rule == i && !seen.Contains(k.App)).ToList())
                _overSince.Remove(key);
        }
        return fired;
    }

    private static IEnumerable<(string Key, string Display, double Value)> Values(AlertRule rule, Snapshot s)
    {
        const double MB = 1024 * 1024;
        switch (rule.Metric)
        {
            case AlertMetric.SystemCpuPercent:
                yield return ("", "", s.System.CpuPercent);
                yield break;
            case AlertMetric.SystemMemoryPercent:
                yield return ("", "", s.System.MemoryPercent);
                yield break;
        }

        bool any = rule.App == "*";
        foreach (var a in s.Apps)
        {
            if (!any && !a.Key.Equals(rule.App, StringComparison.OrdinalIgnoreCase)
                     && !a.Name.Equals(rule.App, StringComparison.OrdinalIgnoreCase)) continue;
            double v = rule.Metric switch
            {
                AlertMetric.AppCpuPercent => a.CpuPercent,
                AlertMetric.AppMemoryMB => a.MemoryBytes / MB,
                AlertMetric.AppIoMBps => a.IoBytesPerSec / MB,
                AlertMetric.AppNetworkMBps => a.NetBytesPerSec / MB,
                _ => 0,
            };
            yield return (a.Key, a.Name, v);
        }
    }

    public static string Label(AlertMetric m) => m switch
    {
        AlertMetric.AppCpuPercent => "CPU %",
        AlertMetric.AppMemoryMB => "memory MB",
        AlertMetric.AppIoMBps => "disk/file I/O MB/s",
        AlertMetric.AppNetworkMBps => "network MB/s",
        AlertMetric.SystemCpuPercent => "total CPU %",
        AlertMetric.SystemMemoryPercent => "memory in use %",
        _ => m.ToString(),
    };
}
