using System.Diagnostics;

namespace VailITTopUsage.Collection;

/// <summary>
/// Takes one reading: every process, the machine totals and (optionally) per-app network, then adds
/// the processes up into apps. Called by <see cref="Services.MonitorEngine"/> on a timer.
/// </summary>
internal sealed class Sampler : IDisposable
{
    private readonly ProcessReader _processes = new();
    private readonly SystemReader _system;
    private readonly AppNames _names = new();
    private readonly List<ProcessDelta> _deltas = new(512);
    private readonly Dictionary<string, Acc> _apps = new(256, StringComparer.Ordinal);
    private readonly int _selfPid = Environment.ProcessId;
    private readonly int _cores = Environment.ProcessorCount;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _last;
    private NetworkTracer? _network;
    private AppSettings _settings;
    private HashSet<string> _exclude;

    private sealed class Acc
    {
        public string Name = "";
        public int Pid, Count;
        public long Cpu, Read, Write, Mem, NetR, NetS;
    }

    public Sampler(AppSettings settings)
    {
        _settings = settings;
        _exclude = new HashSet<string>(settings.Sampling.ExcludeApps.Select(a => a.Trim().ToLowerInvariant()));
        _system = new SystemReader(settings.Network.ExcludeAdapters);
        _processes.Read(_deltas);   // baseline, so the first real reading has something to compare to
        _last = _clock.Elapsed;
    }

    public AppNames Names => _names;
    public string? NetworkError { get; private set; }
    public bool NetworkRunning => _network?.IsRunning == true;

    public void ApplySettings(AppSettings settings)
    {
        bool namesChanged = settings.Sampling.FriendlyNames != _settings.Sampling.FriendlyNames
                         || settings.Sampling.GroupByApp != _settings.Sampling.GroupByApp;
        _settings = settings;
        _exclude = new HashSet<string>(settings.Sampling.ExcludeApps.Select(a => a.Trim().ToLowerInvariant()));
        _system.UpdateExcludes(settings.Network.ExcludeAdapters);
        if (namesChanged) { _names.Clear(); _apps.Clear(); }
        UpdateNetwork();
    }

    /// <summary>Starts or stops per-app network to match the settings.</summary>
    public void UpdateNetwork()
    {
        if (_settings.Network.PerAppNetwork)
        {
            _network ??= new NetworkTracer();
            NetworkError = _network.Start() ? null : _network.Error;
        }
        else
        {
            _network?.Dispose();
            _network = null;
            NetworkError = null;
        }
    }

    public Snapshot Take()
    {
        var now = _clock.Elapsed;
        double elapsed = Math.Max(0.001, (now - _last).TotalSeconds);
        _last = now;

        _processes.Read(_deltas);
        var sys = _system.Read(elapsed);
        var net = _network?.IsRunning == true ? _network.Take() : null;

        bool group = _settings.Sampling.GroupByApp;
        var memory = _settings.Sampling.Memory;
        foreach (var a in _apps.Values) a.Count = 0;

        long selfCpu = 0, selfMem = 0;
        foreach (ref readonly var d in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_deltas))
        {
            if (d.Pid == _selfPid)
            {
                selfCpu = d.CpuTime100ns;
                selfMem = d.PrivateWorkingSet;
            }
            if (_exclude.Contains(d.Key)) continue;

            string key = group ? d.Key : $"{d.Key}#{d.Pid}";
            if (!_apps.TryGetValue(key, out var acc))
                _apps[key] = acc = new Acc();
            if (acc.Count == 0)
            {
                acc.Cpu = acc.Read = acc.Write = acc.Mem = acc.NetR = acc.NetS = 0;
                acc.Pid = d.Pid;
            }
            acc.Count++;
            acc.Cpu += d.CpuTime100ns;
            acc.Read += d.ReadBytes;
            acc.Write += d.WriteBytes;
            acc.Mem += memory switch
            {
                MemoryMeasure.WorkingSet => d.WorkingSet,
                MemoryMeasure.PrivateBytes => d.PrivateBytes,
                _ => d.PrivateWorkingSet,
            };
            if (net is not null && net.TryGetValue(d.Pid, out var n))
            {
                acc.NetR += n.Recv;
                acc.NetS += n.Sent;
            }
            if (acc.Name.Length == 0)
            {
                string name = _names.Get(d.Key, d.FileName, d.Pid, _settings.Sampling.FriendlyNames);
                acc.Name = group ? name : $"{name} ({d.Pid})";
            }
        }

        double cpuScale = 100.0 / (elapsed * 10_000_000.0 * _cores);   // 100 ns ticks -> % of the whole machine
        var apps = new List<AppUsage>(_apps.Count);
        List<string>? stale = null;
        foreach (var (key, a) in _apps)
        {
            if (a.Count == 0)
            {
                (stale ??= []).Add(key);
                continue;
            }
            apps.Add(new AppUsage(key, a.Name, a.Count,
                Math.Min(100, a.Cpu * cpuScale), a.Mem,
                a.Read / elapsed, a.Write / elapsed, a.NetR / elapsed, a.NetS / elapsed));
        }
        if (stale is not null) foreach (var k in stale) _apps.Remove(k);

        var system = new SystemUsage(sys.CpuPercent, sys.MemUsed, sys.MemTotal, sys.DiskRead, sys.DiskWrite, sys.DiskBusy,
            sys.NetRecv, sys.NetSent, _processes.ProcessCount, Math.Min(100, selfCpu * cpuScale), selfMem);
        return new Snapshot(DateTime.Now, elapsed, system, apps, net is not null);
    }

    public void Dispose()
    {
        _network?.Dispose();
        _processes.Dispose();
        _system.Dispose();
    }
}
