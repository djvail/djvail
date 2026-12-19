using System.Collections.Generic;

namespace VailITQuickDeploy.Core.Network
{
    /// <summary>Everything collected about the computer's network configuration.</summary>
    public sealed class NetworkSnapshot
    {
        public NetworkSnapshot()
        {
            ComputerName = HostName = DomainName = OsVersion = CollectedAt = CollectedBy = "";
            Adapters = new List<AdapterInfo>();
        }

        public string ComputerName { get; set; }
        public string HostName { get; set; }
        public string DomainName { get; set; }
        public string OsVersion { get; set; }
        public string CollectedAt { get; set; }       // local time, ISO 8601
        public string CollectedBy { get; set; }
        public List<AdapterInfo> Adapters { get; set; }
        public string IpconfigAll { get; set; }
    }

    public sealed class AdapterInfo
    {
        public AdapterInfo()
        {
            Name = Description = Id = Type = Status = MacAddress = DnsSuffix = "";
            IPv4Addresses = new List<string>();
            IPv6Addresses = new List<string>();
            Gateways = new List<string>();
            DnsServers = new List<string>();
            DhcpServers = new List<string>();
            WinsServers = new List<string>();
        }

        public string Name { get; set; }
        public string Description { get; set; }
        public string Id { get; set; }
        public string Type { get; set; }
        public string Status { get; set; }
        public long SpeedMbps { get; set; }
        public string MacAddress { get; set; }
        public int? Mtu { get; set; }
        public bool? DhcpEnabled { get; set; }
        public string DnsSuffix { get; set; }
        public bool DynamicDnsRegistration { get; set; }
        public List<string> IPv4Addresses { get; set; }
        public List<string> IPv6Addresses { get; set; }
        public List<string> Gateways { get; set; }
        public List<string> DnsServers { get; set; }
        public List<string> DhcpServers { get; set; }
        public List<string> WinsServers { get; set; }
    }
}
