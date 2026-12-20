using VailITSystemAudit.Model;

namespace VailITSystemAudit.Processing;

/// <summary>
/// Collapses repeated actions. Every (action, file, process, user) gets a time window starting at its
/// first event. When the window ends:
///   - fewer than Threshold events → each event is written on its own;
///   - Threshold or more          → ONE row: count, first time, last time.
/// Memory is bounded: at most Threshold-1 events are held per key, and at most MaxKeys keys.
/// Not thread-safe; the pipeline serialises calls.
/// </summary>
public sealed class RepeatActionSummarizer
{
    private sealed class Bucket
    {
        public required FileActivity First;
        public DateTime Last;
        public int Count;
        public List<FileActivity>? Held;     // the individual events, until Threshold is reached
    }

    private readonly record struct Key(FileAction Action, string Path, string Process, string User);

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        public bool Equals(Key a, Key b) => a.Action == b.Action &&
            string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Process, b.Process, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.User, b.User, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(Key k) => HashCode.Combine(k.Action,
            StringComparer.OrdinalIgnoreCase.GetHashCode(k.Path),
            StringComparer.OrdinalIgnoreCase.GetHashCode(k.Process),
            StringComparer.OrdinalIgnoreCase.GetHashCode(k.User));
    }

    private readonly Dictionary<Key, Bucket> _buckets = new(new KeyComparer());

    public int Threshold { get; set; }
    public TimeSpan Window { get; set; }
    public int MaxKeys { get; set; }

    public RepeatActionSummarizer(int threshold, TimeSpan window, int maxKeys = 50000)
    {
        Threshold = threshold;
        Window = window;
        MaxKeys = Math.Max(100, maxKeys);
    }

    public int TrackedKeys => _buckets.Count;

    /// <summary>Adds an event; anything that became final is appended to <paramref name="output"/>.</summary>
    public void Add(FileActivity activity, List<FileActivity> output)
    {
        if (Threshold <= 1 || Window <= TimeSpan.Zero)
        {
            output.Add(activity);
            return;
        }

        var key = new Key(activity.Action, activity.Path, activity.Process, activity.User);
        if (_buckets.TryGetValue(key, out var b))
        {
            if (activity.Time - b.First.Time < Window)
            {
                b.Count++;
                if (activity.Time > b.Last) b.Last = activity.Time;
                if (b.Held != null)
                {
                    if (b.Count >= Threshold) b.Held = null;   // it's a summary now; individual events no longer needed
                    else b.Held.Add(activity);
                }
                return;
            }
            Emit(b, output);   // window over: close it and start a new one
        }

        _buckets[key] = new Bucket { First = activity, Last = activity.Time, Count = 1, Held = [activity] };

        if (_buckets.Count > MaxKeys) EmitOldest(output, _buckets.Count - MaxKeys * 9 / 10);
    }

    /// <summary>Finalises every window that has ended by <paramref name="now"/>.</summary>
    public void FlushExpired(DateTime now, List<FileActivity> output)
    {
        if (_buckets.Count == 0) return;
        List<Key>? done = null;
        foreach (var (key, b) in _buckets)
        {
            if (now - b.First.Time >= Window)
            {
                Emit(b, output);
                (done ??= []).Add(key);
            }
        }
        if (done != null) foreach (var k in done) _buckets.Remove(k);
    }

    /// <summary>Finalises everything (service stopping).</summary>
    public void FlushAll(List<FileActivity> output)
    {
        foreach (var b in _buckets.Values) Emit(b, output);
        _buckets.Clear();
    }

    private void EmitOldest(List<FileActivity> output, int howMany)
    {
        foreach (var (key, b) in _buckets.OrderBy(kv => kv.Value.First.Time).Take(Math.Max(1, howMany)).ToList())
        {
            Emit(b, output);
            _buckets.Remove(key);
        }
    }

    private void Emit(Bucket b, List<FileActivity> output)
    {
        if (b.Count >= Threshold)
            output.Add(b.First with { LastTime = b.Last, Count = b.Count });
        else if (b.Held != null)
            output.AddRange(b.Held);
    }
}
