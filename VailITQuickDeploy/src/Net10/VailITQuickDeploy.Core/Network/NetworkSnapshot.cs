namespace VailITQuickDeploy.Core.Network;

/// <summary>Everything collected about the computer's network configuration.</summary>
public sealed class NetworkSnapshot
{
    public string ComputerName { get; set; } = "";
    public string HostName { get; set; } = "";
    public string DomainName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string CollectedAt { get; set; } = "";       // local time, ISO 8601
    public string CollectedBy { get; set; } = "";
    public List<AdapterInfo> Adapters { get; set; } = [];
    public string? IpconfigAll { get; set; }
}

public sealed class AdapterInfo
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Status { get; set; } = "";
    public long SpeedMbps { get; set; }
    public string MacAddress { get; set; } = "";
    public int? Mtu { get; set; }
    public bool? DhcpEnabled { get; set; }
    public string DnsSuffix { get; set; } = "";
    public bool DynamicDnsRegistration { get; set; }
    public List<string> IPv4Addresses { get; set; } = [];
    public List<string> IPv6Addresses { get; set; } = [];
    public List<string> Gateways { get; set; } = [];
    public List<string> DnsServers { get; set; } = [];
    public List<string> DhcpServers { get; set; } = [];
    public List<string> WinsServers { get; set; } = [];
}
