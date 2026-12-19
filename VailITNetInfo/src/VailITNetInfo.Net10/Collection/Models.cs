namespace VailITNetInfo.Collection;

// The data the collector produces. These records are also what the JSON report contains.
//
// Records (C# 9+) give value equality and a readable ToString() for free. "required" (C# 11)
// makes the compiler insist every important property is set when an object is created.
// The .NET Framework edition writes the same shapes as plain classes with [DataContract] attributes.

/// <summary>Everything collected in one run.</summary>
public sealed record NetworkSnapshot
{
    public required string ComputerName { get; init; }
    public required DateTimeOffset CollectedAt { get; init; }
    public required string Tool { get; init; }

    /// <summary>A hash of all the settings (not the time stamp). Equal fingerprints mean nothing changed.</summary>
    public string Fingerprint { get; set; } = "";

    public required ComputerInfo Computer { get; init; }
    public required List<AdapterInfo> Adapters { get; init; }
    public required RoutingInfo Routing { get; init; }
    public required ProxyInfo Proxy { get; init; }
    public required List<string> HostsFileEntries { get; init; }
    public List<string> Warnings { get; init; } = [];
}

public sealed record ComputerInfo
{
    public required string ComputerName { get; init; }
    public string? HostName { get; init; }
    public string? DomainName { get; init; }
    public string? PrimaryDnsSuffix { get; init; }
    public List<string> DnsSuffixSearchList { get; init; } = [];
    public string? NetBiosNodeType { get; init; }
    public bool? IsWinsProxy { get; init; }
    public bool? IpRoutingEnabled { get; init; }
    public string? OperatingSystem { get; init; }
    public string? RunAsUser { get; init; }
}

public sealed record AdapterInfo
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? Id { get; init; }
    public string? Type { get; init; }
    public string? Status { get; init; }
    public string? LinkSpeed { get; init; }
    public string? MacAddress { get; init; }

    public string? NetworkProfile { get; init; }
    public string? NetworkCategory { get; init; }
    public string? Connectivity { get; init; }

    public bool? DhcpEnabled { get; init; }
    public bool? AutoconfigurationActive { get; init; }
    public List<string> IPv4Addresses { get; init; } = [];
    public List<string> IPv6Addresses { get; init; } = [];
    public List<string> IPv6AutoAddresses { get; init; } = [];
    public List<string> DefaultGateways { get; init; } = [];
    public List<string> DhcpServers { get; init; } = [];
    public List<string> DnsServers { get; init; } = [];
    public string? DnsSuffix { get; init; }
    public bool? RegisterInDns { get; init; }
    public List<string> WinsServers { get; init; } = [];
    public bool? UsesWins { get; init; }

    public int? IPv4InterfaceIndex { get; init; }
    public int? IPv4Mtu { get; init; }
    public bool? IPv4Forwarding { get; init; }
    public int? IPv6InterfaceIndex { get; init; }
    public int? IPv6Mtu { get; init; }
}

public sealed record RoutingInfo
{
    public List<RouteInfo> IPv4Routes { get; init; } = [];
    public List<string> PersistentRoutes { get; init; } = [];
}

public sealed record RouteInfo(string Destination, string Gateway, string Interface, string Protocol);

public sealed record ProxyInfo
{
    public bool? UserProxyEnabled { get; init; }
    public string? UserProxyServer { get; init; }
    public string? UserProxyBypass { get; init; }
    public string? UserAutoConfigScript { get; init; }
    public bool? UserAutoDetect { get; init; }
    public string? WinHttpProxy { get; init; }
    public string? WinHttpBypass { get; init; }
}
