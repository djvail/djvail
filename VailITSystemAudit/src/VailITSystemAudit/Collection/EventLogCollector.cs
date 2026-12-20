using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using Microsoft.Extensions.Logging;
using VailITSystemAudit.Configuration;
using VailITSystemAudit.EventParsing;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Processing;
using VailITSystemAudit.Storage;

namespace VailITSystemAudit.Collection;

/// <summary>
/// Subscribes to the Security, System, Setup and Application logs for logons, network share access and updates.
/// Windows pushes matching events to us (no polling). The last record read from each subscription is
/// saved with the data, so after a restart reading continues where it left off and nothing is missed.
/// </summary>
public sealed class EventLogCollector : IDisposable
{
    private readonly AuditOptions _options;
    private readonly AuditPipeline _pipeline;
    private readonly AuditStore _store;
    private readonly ILogger _log;
    private readonly LogonEventParser _logonParser;
    private readonly ShareAccessParser _shareParser;
    private readonly ExclusionProvider _exclusions;
    private readonly List<EventLogWatcher> _watchers = [];

    public EventLogCollector(AuditOptions options, AuditPipeline pipeline, AuditStore store, ExclusionProvider exclusions, ILogger log)
    {
        _exclusions = exclusions;
        _shareParser = new ShareAccessParser(options.FileShares);
        _options = options;
        _pipeline = pipeline;
        _store = store;
        _log = log;
        _logonParser = new LogonEventParser(options.Logons);
    }

    public void Start()
    {
        foreach (var watch in EventLogQueries.Build(_options))
        {
            try
            {
                string stateKey = StateKey(watch);
                long? after = long.TryParse(_store.GetState(stateKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
                if (after is > 0 && NewestRecordId(watch.Channel) is long newest && newest < after)
                {
                    _log.LogWarning("The {Channel} log was cleared or reset; reading it from the start.", watch.Channel);
                    after = null;
                }

                var query = new EventLogQuery(watch.Channel, PathType.LogName, EventLogQueries.XPath(watch, after));
                var watcher = new EventLogWatcher(query, bookmark: null, readExistingEvents: true);
                watcher.EventRecordWritten += (_, e) => OnEvent(watch, stateKey, e);
                watcher.Enabled = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
            {
                // e.g. the Setup log is missing on some editions, or not running as an administrator.
                _log.LogWarning(ex, "Could not subscribe to {Channel} ({Key}).", watch.Channel, watch.Key);
            }
        }
        _log.LogInformation("Event log monitoring started ({Count} subscription(s)).", _watchers.Count);
    }

    private void OnEvent(EventLogWatch watch, string stateKey, EventRecordWrittenEventArgs e)
    {
        if (e.EventException != null)
        {
            _log.LogWarning(e.EventException, "Event log subscription {Key} reported an error.", watch.Key);
            return;
        }
        using var record = e.EventRecord;
        if (record == null) return;
        try
        {
            if (watch.Kind == EventLogKind.FileShare)
            {
                // Busy file servers log many of these, so read the fields directly instead of parsing XML.
                var share = ReadShareAccess(record);
                if (_shareParser.TryParse(share, out var activity) && !_exclusions.Current.IsExcludedPath(activity.Path))
                    _pipeline.PostFile(activity);
            }
            else if (watch.Kind == EventLogKind.Update)
            {
                var xml = EventXml.Parse(record.ToXml());
                string? message = null;
                if (xml.Provider == UpdateEventParser.PnpProvider)
                {
                    try { message = record.FormatDescription(); } catch (EventLogException) { }
                }
                if (UpdateEventParser.TryParse(xml, message, out var update)) _pipeline.PostUpdate(update);
            }
            else if (_logonParser.TryParse(EventXml.Parse(record.ToXml()), out var logon))
            {
                _pipeline.PostLogon(logon);
            }

            if (record.RecordId is long rid)
                _pipeline.SaveStateWithNextFlush(stateKey, rid.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not read event {Id} from {Channel}.", record.Id, watch.Channel);
        }
    }

    private static ShareAccessEvent ReadShareAccess(EventRecord record)
    {
        var p = record.Properties;
        bool success = ((record.Keywords ?? 0) & ShareAccessParser.AuditFailureKeyword) == 0;
        if (p.Count < ShareAccessEvent.PropertyCount)
            return ShareAccessEvent.FromXml(EventXml.Parse(record.ToXml()));   // unexpected layout: fall back to XML (by field name)

        static string S(EventProperty prop) => Convert.ToString(prop.Value, CultureInfo.InvariantCulture) ?? "";
        long mask = p[ShareAccessEvent.PropAccessMask].Value switch
        {
            uint u => u,
            int i => (uint)i,
            long l => l,
            ulong ul => (long)ul,
            object o => ShareAccessParser.ParseMask(Convert.ToString(o, CultureInfo.InvariantCulture) ?? ""),
            null => 0,
        };
        return new ShareAccessEvent(record.TimeCreated ?? DateTime.Now,
            S(p[ShareAccessEvent.PropUserName]), S(p[ShareAccessEvent.PropUserDomain]), S(p[ShareAccessEvent.PropObjectType]),
            S(p[ShareAccessEvent.PropIpAddress]), S(p[ShareAccessEvent.PropShareName]), S(p[ShareAccessEvent.PropShareLocalPath]),
            S(p[ShareAccessEvent.PropRelativeTargetName]), mask, success);
    }

    private static string StateKey(EventLogWatch w) => $"eventlog:{w.Key}:lastRecordId";

    private static long? NewestRecordId(string channel)
    {
        using var reader = new EventLogReader(new EventLogQuery(channel, PathType.LogName, "*") { ReverseDirection = true });
        using var newest = reader.ReadEvent();
        return newest?.RecordId;
    }

    public void Dispose()
    {
        foreach (var w in _watchers)
        {
            try { w.Enabled = false; w.Dispose(); } catch (Exception) { }
        }
        _watchers.Clear();
    }
}
