namespace VailITSystemAudit.Processing;

/// <summary>
/// Saving one file usually produces many low-level write events. This keeps only the first write
/// by a process to a file within a short gap, so one save = one "Modified".
/// Not thread-safe: used only on the ETW event thread.
/// </summary>
public sealed class WriteCoalescer
{
    private const int MaxEntries = 20000;
    private readonly Dictionary<string, DateTime> _lastWrite = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastCleanup = DateTime.MinValue;

    public TimeSpan Gap { get; set; }

    public WriteCoalescer(TimeSpan gap) => Gap = gap;

    /// <summary>True if this write should be recorded; false if it continues a recent burst.</summary>
    public bool ShouldRecord(int processId, string path, DateTime time)
    {
        if (Gap <= TimeSpan.Zero) return true;

        string key = string.Concat(processId.ToString(), "|", path);
        bool record = !_lastWrite.TryGetValue(key, out var last) || time - last > Gap;
        _lastWrite[key] = time;

        if (time - _lastCleanup > TimeSpan.FromSeconds(30) || _lastWrite.Count > MaxEntries)
            Cleanup(time);
        return record;
    }

    /// <summary>Another action (delete, rename) ends the burst.</summary>
    public void Forget(int processId, string path) => _lastWrite.Remove(string.Concat(processId.ToString(), "|", path));

    public int Count => _lastWrite.Count;

    private void Cleanup(DateTime now)
    {
        _lastCleanup = now;
        foreach (var kv in _lastWrite)
            if (now - kv.Value > Gap) _lastWrite.Remove(kv.Key);   // removing while enumerating is allowed for Dictionary in .NET Core 3+
        if (_lastWrite.Count > MaxEntries) _lastWrite.Clear();
    }
}
