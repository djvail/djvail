using System.Runtime.InteropServices;
using VailITTopUsage.Native;
using static VailITTopUsage.Native.NativeMethods;

namespace VailITTopUsage.Collection;

/// <summary>What changed for one process since the previous reading.</summary>
internal struct ProcessDelta
{
    public int Pid;
    public string Key;            // file name without .exe, lower case
    public string FileName;       // file name without .exe, as Windows reports it
    public long CpuTime100ns;     // CPU time used since the previous reading
    public long ReadBytes;        // read since the previous reading
    public long WriteBytes;
    public long PrivateWorkingSet;
    public long WorkingSet;
    public long PrivateBytes;
}

/// <summary>
/// Reads every process with ONE call to NtQuerySystemInformation, into a buffer that is allocated
/// once and reused. Strings are only created when a new process appears, so a normal reading
/// allocates almost nothing (no garbage = no garbage-collector work).
/// </summary>
internal sealed unsafe class ProcessReader : IDisposable
{
    private sealed class Known
    {
        public long CreateTime;
        public string Key = "";
        public string FileName = "";
        public long Cpu, Read, Write;
        public int Generation;
    }

    private byte* _buffer;
    private int _size = 512 * 1024;
    private readonly Dictionary<int, Known> _known = new(512);
    private readonly List<int> _gone = [];
    private int _generation;

    public ProcessReader() => _buffer = (byte*)NativeMemory.Alloc((nuint)_size);

    public int ProcessCount { get; private set; }

    /// <summary>Fills <paramref name="output"/> with one entry per process (except the Idle process).</summary>
    public void Read(List<ProcessDelta> output)
    {
        output.Clear();
        int status;
        while ((status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _size, out int needed)) == StatusInfoLengthMismatch)
        {
            // Grow with headroom so it rarely needs to happen again.
            _size = Math.Max(needed, _size) + 64 * 1024;
            NativeMemory.Free(_buffer);
            _buffer = (byte*)NativeMemory.Alloc((nuint)_size);
        }
        if (status != 0) throw new InvalidOperationException($"NtQuerySystemInformation failed: 0x{status:X8}");

        int gen = ++_generation;
        int count = 0;
        byte* p = _buffer;
        while (true)
        {
            int pid = (int)*(nint*)(p + Spi.UniqueProcessId);
            count++;
            if (pid != 0)   // 0 = "System Idle Process": not a real process
            {
                long create = *(long*)(p + Spi.CreateTime);
                long cpu = *(long*)(p + Spi.UserTime) + *(long*)(p + Spi.KernelTime);
                long read = *(long*)(p + Spi.ReadTransferCount);
                long write = *(long*)(p + Spi.WriteTransferCount);

                bool isNew = !_known.TryGetValue(pid, out var k) || k.CreateTime != create;
                if (isNew)
                {
                    // New process (or the PID was reused): first reading only sets the baseline.
                    string file = NameFrom(p, pid);
                    k = new Known { CreateTime = create, FileName = file, Key = file.ToLowerInvariant(), Cpu = cpu, Read = read, Write = write };
                    _known[pid] = k;
                }

                output.Add(new ProcessDelta
                {
                    Pid = pid,
                    Key = k!.Key,
                    FileName = k.FileName,
                    CpuTime100ns = isNew ? 0 : Math.Max(0, cpu - k.Cpu),
                    ReadBytes = isNew ? 0 : Math.Max(0, read - k.Read),
                    WriteBytes = isNew ? 0 : Math.Max(0, write - k.Write),
                    PrivateWorkingSet = *(long*)(p + Spi.WorkingSetPrivateSize),
                    WorkingSet = (long)*(nuint*)(p + Spi.WorkingSetSize),
                    PrivateBytes = (long)*(nuint*)(p + Spi.PagefileUsage),
                });
                k.Cpu = cpu;
                k.Read = read;
                k.Write = write;
                k.Generation = gen;
            }

            int next = *(int*)(p + Spi.NextEntryOffset);
            if (next == 0) break;
            p += next;
        }
        ProcessCount = count;

        // Forget processes that have exited.
        if (_known.Count > count + 16)
        {
            _gone.Clear();
            foreach (var (pid, k) in _known) if (k.Generation != gen) _gone.Add(pid);
            foreach (int pid in _gone) _known.Remove(pid);
        }
    }

    private static string NameFrom(byte* entry, int pid)
    {
        int len = *(ushort*)(entry + Spi.ImageNameLength) / 2;
        char* name = *(char**)(entry + Spi.ImageNameBuffer);
        if (len == 0 || name == null) return pid == 4 ? "System" : $"pid{pid}";
        var span = new ReadOnlySpan<char>(name, len);
        if (span.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) span = span[..^4];
        return span.ToString();
    }

    public void Dispose()
    {
        if (_buffer != null)
        {
            NativeMemory.Free(_buffer);
            _buffer = null;
        }
    }
}
