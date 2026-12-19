using System.Security.Cryptography;
using System.Text;
using VailITNetInfo.Collection;

namespace VailITNetInfo.Reporting;

/// <summary>One "Name : value(s)" line of a report.</summary>
/// <param name="Volatile">
/// True for readings that change on their own (link speed, temporary IPv6 addresses, ...).
/// They are shown, marked with *, but ignored when deciding whether the settings changed.
/// </param>
public sealed record ReportField(string Name, IReadOnlyList<string> Values, bool Volatile = false);

public sealed record ReportSection(string Title, List<ReportField> Fields);

/// <summary>
/// The report as a list of titled sections of fields. The text and HTML reports are drawn from it,
/// and the fingerprint / change list are worked out from it, so every format agrees.
/// </summary>
public sealed class ReportDocument
{
    public const string None = "(none)";
    public const string Unknown = "(unknown)";

    public required NetworkSnapshot Snapshot { get; init; }
    public required List<ReportSection> Sections { get; init; }

    /// <summary>The settings as flat "[Section] Name: value" lines (volatile fields left out).</summary>
    public List<string> ToSettingLines() =>
        Sections.SelectMany(s => s.Fields.Where(f => !f.Volatile)
                .SelectMany(f => ValuesOrNone(f).Select(v => SettingLine(s.Title, f.Name, v))))
            .ToList();

    public static string SettingLine(string section, string name, string value) =>
        $"[{section}] {name}: {Normalise(value)}";

    public static IReadOnlyList<string> ValuesOrNone(ReportField field) =>
        field.Values.Count == 0 ? [None] : field.Values;

    /// <summary>SHA-256 of the setting lines, as 64 hex characters.</summary>
    public string ComputeFingerprint() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ToSettingLines()))));

    /// <summary>Collapses runs of white space so values compare the same however they were laid out.</summary>
    public static string Normalise(string value) =>
        string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ------------------------------------------------------------------ building

    /// <summary>Turns the collected data into report sections (and stamps the snapshot's fingerprint).</summary>
    public static ReportDocument Create(NetworkSnapshot s)
    {
        var c = s.Computer;
        var sections = new List<ReportSection>
        {
            new("Computer",
            [
                F("Computer name", c.ComputerName),
                F("Host name", c.HostName),
                F("Domain", c.DomainName),
                F("Primary DNS suffix", c.PrimaryDnsSuffix),
                F("DNS suffix search list", c.DnsSuffixSearchList),
                F("NetBIOS node type", c.NetBiosNodeType),
                F("WINS proxy", c.IsWinsProxy),
                F("IP routing enabled", c.IpRoutingEnabled),
                V("Operating system", c.OperatingSystem),
                V("Collected as user", c.RunAsUser),
            ]),
        };

        foreach (var a in s.Adapters)
        {
            sections.Add(new($"Adapter: {a.Name}",
            [
                F("Description", a.Description),
                F("Type", a.Type),
                F("Status", a.Status),
                V("Link speed", a.LinkSpeed),
                F("MAC address", a.MacAddress),
                F("Adapter ID", a.Id),
                F("Network profile", a.NetworkProfile),
                F("Network category", a.NetworkCategory),
                V("Connectivity", a.Connectivity),
                F("DHCP enabled", a.DhcpEnabled),
                F("Autoconfiguration (APIPA)", a.AutoconfigurationActive),
                F("IPv4 address", a.IPv4Addresses),
                F("IPv6 address", a.IPv6Addresses),
                F("IPv6 address (auto)", a.IPv6AutoAddresses) with { Volatile = true },
                F("Default gateway", a.DefaultGateways),
                F("DHCP server", a.DhcpServers),
                F("DNS server", a.DnsServers),
                F("Connection DNS suffix", a.DnsSuffix),
                F("Register in DNS", a.RegisterInDns),
                F("WINS server", a.WinsServers),
                F("Uses WINS", a.UsesWins),
                F("IPv4 interface index", a.IPv4InterfaceIndex),
                F("IPv4 MTU", a.IPv4Mtu),
                F("IPv4 forwarding", a.IPv4Forwarding),
                F("IPv6 interface index", a.IPv6InterfaceIndex),
                F("IPv6 MTU", a.IPv6Mtu),
            ]));
        }

        var routes = s.Routing.IPv4Routes
            .Select(r => new ReportField(r.Destination, [$"{r.Gateway} on {r.Interface} ({r.Protocol})"]))
            .ToList();
        routes.Add(F("Persistent routes", s.Routing.PersistentRoutes));
        sections.Add(new("IPv4 routes", routes));

        var p = s.Proxy;
        sections.Add(new("Proxy",
        [
            F("User proxy enabled", p.UserProxyEnabled),
            F("User proxy server", p.UserProxyServer),
            F("User proxy bypass", p.UserProxyBypass),
            F("User auto-config script", p.UserAutoConfigScript),
            F("User auto-detect", p.UserAutoDetect),
            F("WinHTTP proxy", p.WinHttpProxy),
            F("WinHTTP bypass", p.WinHttpBypass),
        ]));

        sections.Add(new("Hosts file", [F("Entry", s.HostsFileEntries)]));

        if (s.Warnings.Count > 0)
            sections.Add(new("Warnings", [F("Warning", s.Warnings) with { Volatile = true }]));

        var document = new ReportDocument { Snapshot = s, Sections = sections };
        s.Fingerprint = document.ComputeFingerprint();
        return document;
    }

    // Small helpers that turn values into fields. Null means "Windows didn't say".
    private static ReportField F(string name, string? value) =>
        new(name, [string.IsNullOrWhiteSpace(value) ? None : value.ReplaceLineEndings(" ")]);

    private static ReportField F(string name, bool? value) =>
        new(name, [value switch { true => "Yes", false => "No", null => Unknown }]);

    private static ReportField F(string name, int? value) =>
        new(name, [value?.ToString() ?? Unknown]);

    private static ReportField F(string name, List<string> values) =>
        new(name, values.Select(v => v.ReplaceLineEndings(" ")).ToList());

    private static ReportField V(string name, string? value) => F(name, value) with { Volatile = true };
}
