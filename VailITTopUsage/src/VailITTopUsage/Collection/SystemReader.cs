using System.Net.NetworkInformation;
using static VailITTopUsage.Native.NativeMethods;

namespace VailITTopUsage.Collection;

/// <summary>
/// Machine-wide CPU, memory, disk and network. Each is one cheap Windows call:
///   CPU      GetSystemTimes
///   memory   GlobalMemoryStatusEx
///   disk     pdh.dll (the "PhysicalDisk(_Total)" counters), opened once and kept open
///   network  the byte counters of each network adapter (list refreshed once a minute)
/// </summary>
internal sealed class SystemReader : IDisposable
{
    private long _lastIdle, _lastKernel, _lastUser;
    private nint _pdhQuery, _diskRead, _diskWrite, _diskIdle;
    private bool _pdhOk;

    private NetworkInterface[] _adapters = [];
    private DateTime _adaptersRefreshed = DateTime.MinValue;
    private readonly Dictionary<string, (long Recv, long Sent)> _lastNet = [];
    private List<string> _excludeAdapters;

    public SystemReader(List<string> excludeAdapters)
    {
        _excludeAdapters = excludeAdapters;
        GetSystemTimes(out _lastIdle, out _lastKernel, out _lastUser);
        try
        {
            _pdhOk = PdhOpenQuery(null, 0, out _pdhQuery) == 0
                && PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", 0, out _diskRead) == 0
                && PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", 0, out _diskWrite) == 0
                && PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(_Total)\% Idle Time", 0, out _diskIdle) == 0
                && PdhCollectQueryData(_pdhQuery) == 0;   // first sample: rates need two
        }
        catch (Exception ex)
        {
            _pdhOk = false;
            Log.Warn($"Disk counters unavailable: {ex.Message}");
        }
        ReadNetwork(1);   // baseline
    }

    public void UpdateExcludes(List<string> excludeAdapters)
    {
        _excludeAdapters = excludeAdapters;
        _adaptersRefreshed = DateTime.MinValue;
    }

    public (double CpuPercent, double MemUsed, double MemTotal, double DiskRead, double DiskWrite, double DiskBusy, double NetRecv, double NetSent)
        Read(double elapsedSeconds)
    {
        // CPU: kernel time includes idle time.
        double cpu = 0;
        if (GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long dIdle = idle - _lastIdle, dTotal = (kernel - _lastKernel) + (user - _lastUser);
            cpu = dTotal <= 0 ? 0 : Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
            (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);
        }

        var mem = new MemoryStatusEx { Length = System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref mem);

        double dr = 0, dw = 0, busy = 0;
        if (_pdhOk && PdhCollectQueryData(_pdhQuery) == 0)
        {
            dr = Value(_diskRead);
            dw = Value(_diskWrite);
            busy = Math.Clamp(100 - Value(_diskIdle), 0, 100);
        }

        var (nr, ns) = ReadNetwork(elapsedSeconds);
        return (cpu, mem.TotalPhys - mem.AvailPhys, mem.TotalPhys, dr, dw, busy, nr, ns);
    }

    private static double Value(nint counter) =>
        PdhGetFormattedCounterValue(counter, PdhFmtDouble | PdhFmtNoCap100, out _, out var v) == 0 && v.CStatus == 0 ? v.DoubleValue : 0;

    private (double Recv, double Sent) ReadNetwork(double elapsed)
    {
        var now = DateTime.UtcNow;
        if (now - _adaptersRefreshed > TimeSpan.FromMinutes(1))
        {
            try
            {
                _adapters = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                             && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                             && !_excludeAdapters.Any(x => n.Name.Contains(x, StringComparison.OrdinalIgnoreCase)
                                                        || n.Description.Contains(x, StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
            }
            catch (NetworkInformationException) { _adapters = []; }
            _adaptersRefreshed = now;
        }

        long recv = 0, sent = 0;
        foreach (var n in _adapters)
        {
            try
            {
                var st = n.GetIPStatistics();
                long r = st.BytesReceived, s = st.BytesSent;
                if (_lastNet.TryGetValue(n.Id, out var last))
                {
                    recv += Math.Max(0, r - last.Recv);
                    sent += Math.Max(0, s - last.Sent);
                }
                _lastNet[n.Id] = (r, s);
            }
            catch (NetworkInformationException) { /* adapter just went away */ }
        }
        double e = Math.Max(0.001, elapsed);
        return (recv / e, sent / e);
    }

    public void Dispose()
    {
        if (_pdhQuery != 0)
        {
            PdhCloseQuery(_pdhQuery);
            _pdhQuery = 0;
        }
    }
}
