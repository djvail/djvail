using System.Runtime.CompilerServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace VailITTopUsage.Collection;

/// <summary>
/// Per-app network traffic, from Windows' own TCP/IP event tracing (ETW). This is the only part of
/// VailITTopUsage that needs administrator rights, and it is OFF by default (Network > PerAppNetwork).
///
/// Windows reports each send/receive with the process ID and size; we only add the sizes up per
/// process. On a PC moving a lot of small packets that is many events, which is why it is optional.
/// </summary>
internal sealed class NetworkTracer : IDisposable
{
    private const string SessionName = "VailITTopUsage-Network";

    private TraceEventSession? _session;
    private Thread? _thread;
    private readonly Lock _gate = new();
    private Dictionary<int, (long Recv, long Sent)> _current = [];
    private Dictionary<int, (long Recv, long Sent)> _spare = [];

    public bool IsRunning { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Starts tracing. Returns false (and sets <see cref="Error"/>) if it can't, e.g. without admin rights.</summary>
    public bool Start()
    {
        if (IsRunning) return true;
        try
        {
            if (TraceEventSession.IsElevated() != true)
            {
                Error = "Per-app network needs administrator rights.";
                return false;
            }
            StartSession();
            IsRunning = true;
            Error = null;
            Log.Info("Per-app network tracing started.");
            return true;
        }
        catch (Exception ex)
        {
            Error = $"Per-app network could not start: {ex.Message}";
            Log.Warn(Error);
            Stop();
            return false;
        }
    }

    // Kept in its own method (not inlined) so the TraceEvent library is only loaded when this feature is used.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void StartSession()
    {
        // On Windows 8+ a kernel provider can be used in a session with our own name, so we never
        // disturb other tools that use the classic "NT Kernel Logger" session.
        _session = new TraceEventSession(SessionName) { StopOnDispose = true, BufferSizeMB = 4 };
        _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);

        var k = _session.Source.Kernel;
        k.TcpIpRecv += e => Add(e.ProcessID, e.size, 0);
        k.TcpIpSend += e => Add(e.ProcessID, 0, e.size);
        k.TcpIpRecvIPV6 += e => Add(e.ProcessID, e.size, 0);
        k.TcpIpSendIPV6 += e => Add(e.ProcessID, 0, e.size);
        k.UdpIpRecv += e => Add(e.ProcessID, e.size, 0);
        k.UdpIpSend += e => Add(e.ProcessID, 0, e.size);
        k.UdpIpRecvIPV6 += e => Add(e.ProcessID, e.size, 0);
        k.UdpIpSendIPV6 += e => Add(e.ProcessID, 0, e.size);

        var source = _session.Source;
        _thread = new Thread(() =>
        {
            try { source.Process(); }
            catch (Exception ex) { Log.Warn($"Network tracing stopped: {ex.Message}"); }
        })
        { IsBackground = true, Name = "VailITTopUsage network trace", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Add(int pid, int recv, int sent)
    {
        lock (_gate)
        {
            _current.TryGetValue(pid, out var v);
            _current[pid] = (v.Recv + recv, v.Sent + sent);
        }
    }

    /// <summary>Bytes per process since the last call (and starts counting afresh).</summary>
    public Dictionary<int, (long Recv, long Sent)> Take()
    {
        lock (_gate)
        {
            (_current, _spare) = (_spare, _current);
            _current.Clear();
            return _spare;
        }
    }

    public void Stop()
    {
        IsRunning = false;
        try { _session?.Dispose(); } catch { /* already stopped */ }
        _session = null;
        _thread = null;
    }

    public void Dispose() => Stop();
}
