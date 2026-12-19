using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace VailITNetInfo.Collection
{
    // The data the collector produces. These classes are also what the JSON report contains.
    //
    // .NET Framework has no records, so these are ordinary classes with get/set properties.
    // [DataContract]/[DataMember] tell DataContractJsonSerializer (the JSON serialiser built into
    // the Framework) which properties to write, under which names and in which order.
    // EmitDefaultValue = false leaves out properties that are null.

    /// <summary>Everything collected in one run.</summary>
    [DataContract]
    public sealed class NetworkSnapshot
    {
        [DataMember(Name = "computerName", Order = 1)]
        public string ComputerName { get; set; }

        /// <summary>DataContractJsonSerializer writes DateTimeOffset as "\/Date(...)\/", so store text instead.</summary>
        [IgnoreDataMember]
        public DateTimeOffset CollectedAt { get; set; }

        [DataMember(Name = "collectedAt", Order = 2)]
        private string CollectedAtText
        {
            get { return CollectedAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture); }
            set { CollectedAt = DateTimeOffset.Parse(value, CultureInfo.InvariantCulture); }
        }

        [DataMember(Name = "tool", Order = 3)]
        public string Tool { get; set; }

        /// <summary>A hash of all the settings (not the time stamp). Equal fingerprints mean nothing changed.</summary>
        [DataMember(Name = "fingerprint", Order = 4)]
        public string Fingerprint { get; set; }

        [DataMember(Name = "computer", Order = 5)]
        public ComputerInfo Computer { get; set; }

        [DataMember(Name = "adapters", Order = 6)]
        public List<AdapterInfo> Adapters { get; set; }

        [DataMember(Name = "routing", Order = 7)]
        public RoutingInfo Routing { get; set; }

        [DataMember(Name = "proxy", Order = 8)]
        public ProxyInfo Proxy { get; set; }

        [DataMember(Name = "hostsFileEntries", Order = 9)]
        public List<string> HostsFileEntries { get; set; }

        [DataMember(Name = "warnings", Order = 10)]
        public List<string> Warnings { get; set; }

        public NetworkSnapshot()
        {
            Fingerprint = "";
            Adapters = new List<AdapterInfo>();
            HostsFileEntries = new List<string>();
            Warnings = new List<string>();
        }
    }

    [DataContract]
    public sealed class ComputerInfo
    {
        [DataMember(Name = "computerName", Order = 1)] public string ComputerName { get; set; }
        [DataMember(Name = "hostName", Order = 2, EmitDefaultValue = false)] public string HostName { get; set; }
        [DataMember(Name = "domainName", Order = 3, EmitDefaultValue = false)] public string DomainName { get; set; }
        [DataMember(Name = "primaryDnsSuffix", Order = 4, EmitDefaultValue = false)] public string PrimaryDnsSuffix { get; set; }
        [DataMember(Name = "dnsSuffixSearchList", Order = 5)] public List<string> DnsSuffixSearchList { get; set; }
        [DataMember(Name = "netBiosNodeType", Order = 6, EmitDefaultValue = false)] public string NetBiosNodeType { get; set; }
        [DataMember(Name = "isWinsProxy", Order = 7, EmitDefaultValue = false)] public bool? IsWinsProxy { get; set; }
        [DataMember(Name = "ipRoutingEnabled", Order = 8, EmitDefaultValue = false)] public bool? IpRoutingEnabled { get; set; }
        [DataMember(Name = "operatingSystem", Order = 9, EmitDefaultValue = false)] public string OperatingSystem { get; set; }
        [DataMember(Name = "runAsUser", Order = 10, EmitDefaultValue = false)] public string RunAsUser { get; set; }

        public ComputerInfo()
        {
            DnsSuffixSearchList = new List<string>();
        }
    }

    [DataContract]
    public sealed class AdapterInfo
    {
        [DataMember(Name = "name", Order = 1)] public string Name { get; set; }
        [DataMember(Name = "description", Order = 2, EmitDefaultValue = false)] public string Description { get; set; }
        [DataMember(Name = "id", Order = 3, EmitDefaultValue = false)] public string Id { get; set; }
        [DataMember(Name = "type", Order = 4, EmitDefaultValue = false)] public string Type { get; set; }
        [DataMember(Name = "status", Order = 5, EmitDefaultValue = false)] public string Status { get; set; }
        [DataMember(Name = "linkSpeed", Order = 6, EmitDefaultValue = false)] public string LinkSpeed { get; set; }
        [DataMember(Name = "macAddress", Order = 7, EmitDefaultValue = false)] public string MacAddress { get; set; }

        [DataMember(Name = "networkProfile", Order = 8, EmitDefaultValue = false)] public string NetworkProfile { get; set; }
        [DataMember(Name = "networkCategory", Order = 9, EmitDefaultValue = false)] public string NetworkCategory { get; set; }
        [DataMember(Name = "connectivity", Order = 10, EmitDefaultValue = false)] public string Connectivity { get; set; }

        [DataMember(Name = "dhcpEnabled", Order = 11, EmitDefaultValue = false)] public bool? DhcpEnabled { get; set; }
        [DataMember(Name = "autoconfigurationActive", Order = 12, EmitDefaultValue = false)] public bool? AutoconfigurationActive { get; set; }
        [DataMember(Name = "iPv4Addresses", Order = 13)] public List<string> IPv4Addresses { get; set; }
        [DataMember(Name = "iPv6Addresses", Order = 14)] public List<string> IPv6Addresses { get; set; }
        [DataMember(Name = "iPv6AutoAddresses", Order = 15)] public List<string> IPv6AutoAddresses { get; set; }
        [DataMember(Name = "defaultGateways", Order = 16)] public List<string> DefaultGateways { get; set; }
        [DataMember(Name = "dhcpServers", Order = 17)] public List<string> DhcpServers { get; set; }
        [DataMember(Name = "dnsServers", Order = 18)] public List<string> DnsServers { get; set; }
        [DataMember(Name = "dnsSuffix", Order = 19, EmitDefaultValue = false)] public string DnsSuffix { get; set; }
        [DataMember(Name = "registerInDns", Order = 20, EmitDefaultValue = false)] public bool? RegisterInDns { get; set; }
        [DataMember(Name = "winsServers", Order = 21)] public List<string> WinsServers { get; set; }
        [DataMember(Name = "usesWins", Order = 22, EmitDefaultValue = false)] public bool? UsesWins { get; set; }

        [DataMember(Name = "iPv4InterfaceIndex", Order = 23, EmitDefaultValue = false)] public int? IPv4InterfaceIndex { get; set; }
        [DataMember(Name = "iPv4Mtu", Order = 24, EmitDefaultValue = false)] public int? IPv4Mtu { get; set; }
        [DataMember(Name = "iPv4Forwarding", Order = 25, EmitDefaultValue = false)] public bool? IPv4Forwarding { get; set; }
        [DataMember(Name = "iPv6InterfaceIndex", Order = 26, EmitDefaultValue = false)] public int? IPv6InterfaceIndex { get; set; }
        [DataMember(Name = "iPv6Mtu", Order = 27, EmitDefaultValue = false)] public int? IPv6Mtu { get; set; }

        public AdapterInfo()
        {
            IPv4Addresses = new List<string>();
            IPv6Addresses = new List<string>();
            IPv6AutoAddresses = new List<string>();
            DefaultGateways = new List<string>();
            DhcpServers = new List<string>();
            DnsServers = new List<string>();
            WinsServers = new List<string>();
        }
    }

    [DataContract]
    public sealed class RoutingInfo
    {
        [DataMember(Name = "iPv4Routes", Order = 1)] public List<RouteInfo> IPv4Routes { get; set; }
        [DataMember(Name = "persistentRoutes", Order = 2)] public List<string> PersistentRoutes { get; set; }

        public RoutingInfo()
        {
            IPv4Routes = new List<RouteInfo>();
            PersistentRoutes = new List<string>();
        }
    }

    [DataContract]
    public sealed class RouteInfo
    {
        public RouteInfo(string destination, string gateway, string networkInterface, string protocol)
        {
            Destination = destination;
            Gateway = gateway;
            Interface = networkInterface;
            Protocol = protocol;
        }

        [DataMember(Name = "destination", Order = 1)] public string Destination { get; private set; }
        [DataMember(Name = "gateway", Order = 2)] public string Gateway { get; private set; }
        [DataMember(Name = "interface", Order = 3)] public string Interface { get; private set; }
        [DataMember(Name = "protocol", Order = 4)] public string Protocol { get; private set; }
    }

    [DataContract]
    public sealed class ProxyInfo
    {
        [DataMember(Name = "userProxyEnabled", Order = 1, EmitDefaultValue = false)] public bool? UserProxyEnabled { get; set; }
        [DataMember(Name = "userProxyServer", Order = 2, EmitDefaultValue = false)] public string UserProxyServer { get; set; }
        [DataMember(Name = "userProxyBypass", Order = 3, EmitDefaultValue = false)] public string UserProxyBypass { get; set; }
        [DataMember(Name = "userAutoConfigScript", Order = 4, EmitDefaultValue = false)] public string UserAutoConfigScript { get; set; }
        [DataMember(Name = "userAutoDetect", Order = 5, EmitDefaultValue = false)] public bool? UserAutoDetect { get; set; }
        [DataMember(Name = "winHttpProxy", Order = 6, EmitDefaultValue = false)] public string WinHttpProxy { get; set; }
        [DataMember(Name = "winHttpBypass", Order = 7, EmitDefaultValue = false)] public string WinHttpBypass { get; set; }
    }
}
