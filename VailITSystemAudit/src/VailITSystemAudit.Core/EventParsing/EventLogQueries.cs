using System.Globalization;
using VailITSystemAudit.Configuration;

namespace VailITSystemAudit.EventParsing;

/// <summary>
/// One event-log subscription: which log, and which events in it.
/// SystemFilter goes inside *[System[...]]; EventDataFilter (optional) is a separate *[EventData[...]] clause.
/// </summary>
public enum EventLogKind { Logon, Update, FileShare }

public sealed record EventLogWatch(string Key, string Channel, string SystemFilter, string? EventDataFilter, int InitialLookbackDays, EventLogKind Kind);

public static class EventLogQueries
{
    public static List<EventLogWatch> Build(AuditOptions o)
    {
        var list = new List<EventLogWatch>();
        if (o.Logons.Enabled)
        {
            int days = o.Logons.InitialLookbackDays;
            var ids = o.Logons.TrackLogoffs ? LogonEventParser.LogonEventIds : [4624];
            list.Add(new("security-logon", "Security", EventIds(ids), LogonTypeFilter(o.Logons.LogonTypes), days, EventLogKind.Logon));
            if (o.Logons.TrackFailedLogons)
                list.Add(new("security-failed", "Security", EventIds(LogonEventParser.FailedEventIds), LogonTypeFilter(o.Logons.FailedLogonTypes), days, EventLogKind.Logon));
            if (o.Logons.TrackSessionEvents)
                list.Add(new("security-session", "Security", EventIds(LogonEventParser.SessionEventIds), null, days, EventLogKind.Logon));
        }
        if (o.FileShares.Enabled)
            // Only from now on: share access is very frequent, and old history adds little.
            list.Add(new("security-fileshare", "Security", EventIds([ShareAccessParser.EventId]), null, 0, EventLogKind.FileShare));
        if (o.Updates.Enabled)
        {
            int days = o.Updates.InitialLookbackDays;
            if (o.Updates.TrackWindowsUpdate)
            {
                list.Add(new("system-windowsupdate", "System", Provider(UpdateEventParser.WindowsUpdateProvider, 19, 20), null, days, EventLogKind.Update));
                list.Add(new("setup-servicing", "Setup", Provider(UpdateEventParser.ServicingProvider, 2), null, days, EventLogKind.Update));
            }
            if (o.Updates.TrackDrivers)
                list.Add(new("system-drivers", "System", Provider(UpdateEventParser.PnpProvider, 20001, 20003), null, days, EventLogKind.Update));
            if (o.Updates.TrackSoftware)
                list.Add(new("application-msi", "Application", Provider(UpdateEventParser.MsiProvider, 1033, 1034, 11708), null, days, EventLogKind.Update));
        }
        return list;
    }

    /// <summary>
    /// The XPath query. After a restart, continues after the last record read; on first start,
    /// reads back <see cref="EventLogWatch.InitialLookbackDays"/> days.
    /// </summary>
    public static string XPath(EventLogWatch w, long? afterRecordId)
    {
        string extra = afterRecordId is > 0
            ? $" and EventRecordID > {afterRecordId.Value.ToString(CultureInfo.InvariantCulture)}"
            : w.InitialLookbackDays > 0
                ? $" and TimeCreated[timediff(@SystemTime) <= {((long)w.InitialLookbackDays * 86_400_000).ToString(CultureInfo.InvariantCulture)}]"
                : " and TimeCreated[timediff(@SystemTime) <= 60000]";
        string q = $"*[System[{w.SystemFilter}{extra}]]";
        return w.EventDataFilter is null ? q : $"{q} and *[EventData[{w.EventDataFilter}]]";
    }

    public static string EventIds(IEnumerable<int> ids) =>
        "(" + string.Join(" or ", ids.Select(i => $"EventID={i.ToString(CultureInfo.InvariantCulture)}")) + ")";

    private static string Provider(string name, params int[] ids) => $"Provider[@Name='{name}'] and {EventIds(ids)}";

    private static string? LogonTypeFilter(List<int> types) =>
        types.Count == 0 ? null
            : "(" + string.Join(" or ", types.Select(t => $"Data[@Name='LogonType']='{t.ToString(CultureInfo.InvariantCulture)}'")) + ")";
}
