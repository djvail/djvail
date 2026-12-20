using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.Model;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Processing;

/// <summary>
/// Collectors post events here; one background loop runs them through the repeat-action summarizer
/// and writes them to disk in batches every few seconds.
/// The file-event queue is bounded: if the disk can't keep up, extra events are counted and dropped
/// rather than slowing Windows down or growing memory.
/// </summary>
public sealed class AuditPipeline
{
    private readonly AuditStore _store;
    private readonly IOptionsMonitor<AuditOptions> _options;
    private readonly ILogger _log;
    private readonly Channel<FileActivity> _files;
    private readonly ConcurrentQueue<LogonRecord> _logons = new();
    private readonly ConcurrentQueue<UpdateRecord> _updates = new();
    private readonly ConcurrentDictionary<string, string> _pendingState = new();
    private readonly RepeatActionSummarizer _summarizer;
    private readonly Lock _sync = new();
    private long _dropped;
    private long _reportedDropped;

    public AuditPipeline(AuditStore store, IOptionsMonitor<AuditOptions> options, ILogger<AuditPipeline>? log = null)
    {
        _store = store;
        _options = options;
        _log = (ILogger?)log ?? NullLogger.Instance;
        var o = options.CurrentValue;
        _files = Channel.CreateBounded<FileActivity>(new BoundedChannelOptions(Math.Max(1000, o.FileMonitoring.QueueCapacity))
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });
        _summarizer = new RepeatActionSummarizer(o.RepeatSummary.Threshold, TimeSpan.FromMinutes(o.RepeatSummary.WindowMinutes), o.RepeatSummary.MaxTrackedKeys);
    }

    public long DroppedEvents => Interlocked.Read(ref _dropped);

    public void PostFile(FileActivity activity)
    {
        if (!_files.Writer.TryWrite(activity)) Interlocked.Increment(ref _dropped);
    }

    public void PostLogon(LogonRecord record) => _logons.Enqueue(record);
    public void PostUpdate(UpdateRecord record) => _updates.Enqueue(record);

    /// <summary>A value saved together with the next batch (e.g. how far an event log has been read).</summary>
    public void SaveStateWithNextFlush(string key, string value) => _pendingState[key] = value;

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var reader = Task.Run(() => ReadLoop(stoppingToken), CancellationToken.None);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.CurrentValue.FlushIntervalSeconds)), stoppingToken)
                          .ConfigureAwait(false);
                Flush(final: false);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _files.Writer.TryComplete();
            await reader.ConfigureAwait(false);
            Flush(final: true);
        }
    }

    private async Task ReadLoop(CancellationToken ct)
    {
        try
        {
            await foreach (var a in _files.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                lock (_sync) _summarizer.Add(a, _ready);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping: take whatever is still queued.
            while (_files.Reader.TryRead(out var a)) lock (_sync) _summarizer.Add(a, _ready);
        }
    }

    private readonly List<FileActivity> _ready = [];
    private const int MaxRetained = 200_000;   // cap on records kept for retry while the disk is unavailable

    /// <summary>Writes everything that is final. With final=true, all open summary windows are closed too.</summary>
    public void Flush(bool final)
    {
        List<FileActivity> files;
        lock (_sync)
        {
            var o = _options.CurrentValue.RepeatSummary;
            _summarizer.Threshold = o.Threshold;
            _summarizer.Window = TimeSpan.FromMinutes(o.WindowMinutes);
            _summarizer.MaxKeys = Math.Max(100, o.MaxTrackedKeys);

            if (final) _summarizer.FlushAll(_ready);
            else _summarizer.FlushExpired(DateTime.Now, _ready);
            files = [.. _ready];
            _ready.Clear();
        }

        var logons = Drain(_logons);
        var updates = Drain(_updates);
        var state = new Dictionary<string, string>();
        foreach (var key in _pendingState.Keys)
            if (_pendingState.TryRemove(key, out var v)) state[key] = v;

        if (files.Count == 0 && logons.Count == 0 && updates.Count == 0 && state.Count == 0) return;
        try
        {
            _store.Write(files, logons, updates, state);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not write {Count} audit record(s); they will be retried.", files.Count + logons.Count + updates.Count);
            lock (_sync)
            {
                if (_ready.Count + files.Count <= MaxRetained) _ready.InsertRange(0, files);
                else Interlocked.Add(ref _dropped, files.Count);
            }
            foreach (var l in logons) _logons.Enqueue(l);
            foreach (var u in updates) _updates.Enqueue(u);
            foreach (var (k, v) in state) _pendingState.TryAdd(k, v);
            return;
        }

        long dropped = DroppedEvents;
        if (dropped > _reportedDropped)
        {
            _log.LogWarning("{Count} file event(s) were dropped because the queue was full. Consider raising FileMonitoring:QueueCapacity or adding exclusions.",
                dropped - _reportedDropped);
            _reportedDropped = dropped;
        }
    }

    private static List<T> Drain<T>(ConcurrentQueue<T> q)
    {
        var list = new List<T>();
        while (q.TryDequeue(out var item)) list.Add(item);
        return list;
    }
}
