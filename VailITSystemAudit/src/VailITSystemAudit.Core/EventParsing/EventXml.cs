using System.Globalization;
using System.Xml.Linq;

namespace VailITSystemAudit.EventParsing;

/// <summary>
/// The parts of a Windows event (EventRecord.ToXml()) we need: provider, event ID, record ID, time,
/// the named &lt;Data Name="..."&gt; values, unnamed &lt;Data&gt; values, and the leaf elements of &lt;UserData&gt;.
/// Logon and update events are infrequent, so simple LINQ to XML is fine here.
/// </summary>
public sealed class EventXml
{
    public string Provider { get; private set; } = "";
    public int EventId { get; private set; }
    public long RecordId { get; private set; }
    public long Keywords { get; private set; }
    public string Channel { get; private set; } = "";
    public DateTime TimeCreatedLocal { get; private set; }
    public Dictionary<string, string> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> UnnamedData { get; } = [];

    public string Get(string name) => Data.TryGetValue(name, out var v) ? v : "";

    public static EventXml Parse(string xml)
    {
        var e = new EventXml();
        var root = XElement.Parse(xml);
        var system = root.Elements().FirstOrDefault(x => x.Name.LocalName == "System");
        if (system != null)
        {
            foreach (var x in system.Elements())
            {
                switch (x.Name.LocalName)
                {
                    case "Provider": e.Provider = (string?)x.Attribute("Name") ?? ""; break;
                    case "EventID": e.EventId = int.TryParse(x.Value, out var id) ? id : 0; break;
                    case "EventRecordID": e.RecordId = long.TryParse(x.Value, out var rid) ? rid : 0; break;
                    case "Channel": e.Channel = x.Value; break;
                    case "Keywords":
                        var k = x.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? x.Value[2..] : x.Value;
                        e.Keywords = ulong.TryParse(k, System.Globalization.NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var kw) ? unchecked((long)kw) : 0;
                        break;
                    case "TimeCreated":
                        var st = (string?)x.Attribute("SystemTime");
                        if (st != null && DateTime.TryParse(st, CultureInfo.InvariantCulture,
                                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
                            e.TimeCreatedLocal = utc.ToLocalTime();
                        break;
                }
            }
        }

        foreach (var section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "EventData":
                    foreach (var d in section.Elements().Where(d => d.Name.LocalName == "Data"))
                    {
                        var name = (string?)d.Attribute("Name");
                        if (string.IsNullOrEmpty(name)) e.UnnamedData.Add(d.Value.Trim());
                        else e.Data[name] = d.Value.Trim();
                    }
                    break;
                case "UserData":
                    foreach (var leaf in section.Descendants().Where(d => !d.HasElements))
                        e.Data.TryAdd(leaf.Name.LocalName, leaf.Value.Trim());
                    break;
            }
        }
        return e;
    }
}
