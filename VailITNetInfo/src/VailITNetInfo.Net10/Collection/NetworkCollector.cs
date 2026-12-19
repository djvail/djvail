using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace VailITNetInfo.Collection;

/// <summary>
/// Reads the computer's current network settings. One call to <see cref="Collect"/> takes a few
/// tens of milliseconds and touches nothing on the network: it only asks Windows what it knows.
/// </summary>
/// <remarks>
/// Most of the data comes from System.Net.NetworkInformation, which is the same in both editions.
/// Every individual read is wrapped in <see cref="Try{T}"/> so one unsupported property (or one odd
/// virtual adapter) never stops the whole report.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class NetworkCollector
{
    public const string Edition = ".NET 10";

    public static NetworkSnapshot Collect()
    {
        var stopwatch = Stopwatch.StartNew();
        var warnings = new List<string>();

        var nics = Try(NetworkInterface.GetAllNetworkInterfaces, [])
            .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var profiles = ReadNetworkProfiles(warnings);
        var adapters = nics.Select(n => ReadAdapter(n, profiles)).ToList();

        // Route table rows only carry an interface number; show the adapter name instead.
        var interfaceNames = new Dictionary<int, string>();
        foreach (var a in adapters)
            if (a.IPv4InterfaceIndex is int index)
                interfaceNames.TryAdd(index, a.Name);

        var snapshot = new NetworkSnapshot
        {
            ComputerName = Environment.MachineName,
            CollectedAt = DateTimeOffset.Now,
            Tool = $"VailITNetInfo {Version} ({Edition} edition)",
            Computer = ReadComputer(),
            Adapters = adapters,
            Routing = new RoutingInfo
            {
                IPv4Routes = ReadRoutes(interfaceNames, warnings),
                PersistentRoutes = ReadPersistentRoutes(),
            },
            Proxy = ReadProxy(),
            HostsFileEntries = ReadHostsFile(warnings),
            Warnings = warnings,
        };

        Debug.WriteLine($"Collected in {stopwatch.ElapsedMilliseconds} ms");
        return snapshot;
    }

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    // ---------------------------------------------------------------- computer

    private static ComputerInfo ReadComputer()
    {
        var global = Try(IPGlobalProperties.GetIPGlobalProperties, null);
        const string tcpip = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
        const string dnsPolicy = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";

        // A search list set by Group Policy wins over the local one.
        var searchList = ReadString(Registry.LocalMachine, dnsPolicy, "SearchList");
        if (string.IsNullOrWhiteSpace(searchList))
            searchList = ReadString(Registry.LocalMachine, tcpip, "SearchList");

        var primarySuffix = ReadString(Registry.LocalMachine, dnsPolicy, "PrimaryDnsSuffix");
        if (string.IsNullOrWhiteSpace(primarySuffix))
            primarySuffix = ReadString(Registry.LocalMachine, tcpip, "NV Domain");

        return new ComputerInfo
        {
            ComputerName = Environment.MachineName,
            HostName = Try(() => global?.HostName, null),
            DomainName = Try(() => global?.DomainName, null),
            PrimaryDnsSuffix = primarySuffix,
            DnsSuffixSearchList = SplitList(searchList),
            NetBiosNodeType = Try(() => global?.NodeType.ToString(), null),
            IsWinsProxy = Try(() => global?.IsWinsProxy, null),
            IpRoutingEnabled = ReadInt(Registry.LocalMachine, tcpip, "IPEnableRouter") is int r ? r != 0 : null,
            OperatingSystem = ReadOperatingSystem(),
            RunAsUser = Try(() => WindowsIdentity.GetCurrent().Name, Environment.UserName),
        };
    }

    private static string ReadOperatingSystem()
    {
        const string key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var name = ReadString(Registry.LocalMachine, key, "ProductName");
        var build = ReadString(Registry.LocalMachine, key, "CurrentBuild");
        var ubr = ReadInt(Registry.LocalMachine, key, "UBR");
        var display = ReadString(Registry.LocalMachine, key, "DisplayVersion");

        // ProductName still says "Windows 10" on Windows 11; build 22000+ is Windows 11.
        if (name is not null && int.TryParse(build, out var b) && b >= 22000)
            name = name.Replace("Windows 10", "Windows 11");

        return name is null
            ? RuntimeInformation.OSDescription
            : $"{name} {display} (build {build}{(ubr is null ? "" : "." + ubr)})".Replace("  ", " ");
    }

    // ---------------------------------------------------------------- adapters

    private static AdapterInfo ReadAdapter(NetworkInterface nic, Dictionary<int, ProfileInfo> profiles)
    {
        var ip = Try(nic.GetIPProperties, null);
        var v4 = Try(() => ip?.GetIPv4Properties(), null);
        var v6 = Try(() => ip?.GetIPv6Properties(), null);

        List<string> ipv4 = [], ipv6 = [], ipv6Auto = [];
        foreach (var u in Try(() => ip?.UnicastAddresses.ToList(), null) ?? [])
        {
            var origin = Try(() => u.PrefixOrigin, PrefixOrigin.Other);
            var originText = origin switch
            {
                PrefixOrigin.Dhcp => "DHCP",
                PrefixOrigin.Manual => "Manual",
                PrefixOrigin.WellKnown => "Link-local",
                PrefixOrigin.RouterAdvertisement => "Router advertisement",
                _ => "Other",
            };

            var prefix = Try(() => u.PrefixLength, -1);
            var address = prefix >= 0 ? $"{u.Address}/{prefix}" : u.Address.ToString();

            if (u.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                var mask = Try(() => u.IPv4Mask?.ToString(), null);
                ipv4.Add($"{address}{(mask is null ? "" : $" (mask {mask})")} [{originText}]");
            }
            else if (u.Address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                // Addresses built from router adverts include privacy addresses that Windows
                // replaces every day, and tunnel (Teredo) addresses contain the public IP, so they
                // are kept apart and not used to detect changes.
                var text = $"{address} [{originText}]";
                var changesOnItsOwn = origin == PrefixOrigin.RouterAdvertisement || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel;
                (changesOnItsOwn ? ipv6Auto : ipv6).Add(text);
            }
        }

        profiles.TryGetValue(v4?.Index ?? -1, out var profile);

        return new AdapterInfo
        {
            Name = nic.Name,
            Description = nic.Description,
            Id = nic.Id,
            Type = nic.NetworkInterfaceType.ToString(),
            Status = nic.OperationalStatus.ToString(),
            LinkSpeed = FormatSpeed(Try(() => nic.Speed, -1)),
            MacAddress = FormatMac(Try(nic.GetPhysicalAddress, null)),
            NetworkProfile = profile?.Name,
            NetworkCategory = profile?.Category,
            Connectivity = profile?.Connectivity,
            DhcpEnabled = Try(() => v4?.IsDhcpEnabled, null),
            AutoconfigurationActive = Try(() => v4?.IsAutomaticPrivateAddressingActive, null),
            IPv4Addresses = ipv4,
            IPv6Addresses = ipv6,
            IPv6AutoAddresses = ipv6Auto,
            DefaultGateways = Addresses(() => ip?.GatewayAddresses.Select(g => g.Address)),
            DhcpServers = Addresses(() => ip?.DhcpServerAddresses),
            DnsServers = Addresses(() => ip?.DnsAddresses),
            DnsSuffix = Try(() => ip?.DnsSuffix, null),
            RegisterInDns = Try(() => ip?.IsDynamicDnsEnabled, null),
            WinsServers = Addresses(() => ip?.WinsServersAddresses),
            UsesWins = Try(() => v4?.UsesWins, null),
            IPv4InterfaceIndex = Try(() => v4?.Index, null),
            IPv4Mtu = Try(() => v4?.Mtu, null),
            IPv4Forwarding = Try(() => v4?.IsForwardingEnabled, null),
            IPv6InterfaceIndex = Try(() => v6?.Index, null),
            IPv6Mtu = Try(() => v6?.Mtu, null),
        };
    }

    private static List<string> Addresses(Func<IEnumerable<IPAddress>?> read) =>
        Try(() => read()?.Select(a => a.ToString()).Distinct().ToList(), null) ?? [];

    private static string? FormatSpeed(long bitsPerSecond) => bitsPerSecond switch
    {
        <= 0 => null,
        >= 1_000_000_000 => $"{bitsPerSecond / 1_000_000_000.0:0.#} Gbps",
        >= 1_000_000 => $"{bitsPerSecond / 1_000_000.0:0.#} Mbps",
        _ => $"{bitsPerSecond / 1000.0:0.#} Kbps",
    };

    private static string? FormatMac(PhysicalAddress? mac)
    {
        var bytes = mac?.GetAddressBytes();
        return bytes is null or { Length: 0 } ? null : string.Join("-", bytes.Select(b => b.ToString("X2")));
    }

    // ---------------------------------------------------------------- network profiles (WMI)

    private sealed record ProfileInfo(string? Name, string? Category, string? Connectivity);

    /// <summary>
    /// The network "location" Windows assigned to each connected adapter (Domain / Private / Public),
    /// keyed by interface index. This is the one place a WMI query is worth its cost.
    /// </summary>
    private static Dictionary<int, ProfileInfo> ReadNetworkProfiles(List<string> warnings)
    {
        var result = new Dictionary<int, ProfileInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ManagementScope(@"root\StandardCimv2"),
                new ObjectQuery("SELECT InterfaceIndex, Name, NetworkCategory, IPv4Connectivity FROM MSFT_NetConnectionProfile"));
            using var results = searcher.Get();
            foreach (var item in results.Cast<ManagementObject>())
            {
                using (item)
                {
                    var index = Convert.ToInt32(item["InterfaceIndex"]);
                    var category = Convert.ToInt32(item["NetworkCategory"]) switch
                    {
                        0 => "Public",
                        1 => "Private",
                        2 => "Domain",
                        var n => n.ToString(),
                    };
                    var connectivity = Convert.ToInt32(item["IPv4Connectivity"]) switch
                    {
                        0 => "Disconnected",
                        1 => "No traffic",
                        2 => "Subnet",
                        3 => "Local network",
                        4 => "Internet",
                        var n => n.ToString(),
                    };
                    result.TryAdd(index, new ProfileInfo(item["Name"] as string, category, connectivity));
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Network profiles could not be read: {ex.Message}");
        }
        return result;
    }

    // ---------------------------------------------------------------- routes

    private static List<RouteInfo> ReadRoutes(Dictionary<int, string> interfaceNames, List<string> warnings)
    {
        var routes = new List<(uint Dest, int Prefix, RouteInfo Route)>();
        var size = 0;
        var buffer = IntPtr.Zero;
        try
        {
            // Ask for the size first, then read. Retry once in case the table grew in between.
            var error = NativeMethods.GetIpForwardTable(IntPtr.Zero, ref size, true);
            for (var attempt = 0; attempt < 3 && error == NativeMethods.ErrorInsufficientBuffer; attempt++)
            {
                Marshal.FreeHGlobal(buffer);
                buffer = Marshal.AllocHGlobal(size);
                error = NativeMethods.GetIpForwardTable(buffer, ref size, true);
            }
            if (error != NativeMethods.ErrorSuccess)
            {
                warnings.Add($"The routing table could not be read (error {error}).");
                return [];
            }

            // MIB_IPFORWARDTABLE: a count, then rows of 14 DWORDs (MIB_IPFORWARDROW).
            var count = Marshal.ReadInt32(buffer);
            const int rowSize = 14 * 4;
            for (var i = 0; i < count; i++)
            {
                var row = buffer + 4 + i * rowSize;
                var dest = (uint)Marshal.ReadInt32(row, 0);
                var mask = (uint)Marshal.ReadInt32(row, 4);
                var nextHop = (uint)Marshal.ReadInt32(row, 12);
                var ifIndex = Marshal.ReadInt32(row, 16);
                var type = Marshal.ReadInt32(row, 20);
                var proto = Marshal.ReadInt32(row, 24);

                var destIp = new IPAddress(dest);
                var prefix = System.Numerics.BitOperations.PopCount(mask);
                var firstByte = destIp.GetAddressBytes()[0];

                // Leave out the noise: loopback, multicast, broadcast and the /32 host routes
                // Windows adds for each local address (those are already in the adapter list).
                if (firstByte == 127 || firstByte >= 224 || (prefix == 32 && type == 3))
                    continue;

                var name = interfaceNames.TryGetValue(ifIndex, out var n) ? n : $"interface {ifIndex}";
                var gateway = type == 3 ? "on-link" : new IPAddress(nextHop).ToString();
                routes.Add((ToHostOrder(dest), prefix,
                    new RouteInfo($"{destIp}/{prefix}", gateway, name, ProtocolName(proto))));
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"The routing table could not be read: {ex.Message}");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return routes
            .OrderBy(r => r.Dest).ThenBy(r => r.Prefix)
            .ThenBy(r => r.Route.Interface, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Route.Gateway, StringComparer.Ordinal)
            .Select(r => r.Route)
            .ToList();
    }

    private static uint ToHostOrder(uint networkOrder) =>
        BitConverter.IsLittleEndian ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(networkOrder) : networkOrder;

    private static string ProtocolName(int proto) => proto switch
    {
        2 => "Local",
        3 => "Network management",
        4 => "ICMP redirect",
        8 => "RIP",
        13 => "OSPF",
        14 => "BGP",
        10002 => "Auto static",
        10006 or 10007 => "Static",
        _ => $"Protocol {proto}",
    };

    private static List<string> ReadPersistentRoutes() => Try(() =>
    {
        // "route -p add" stores each route as a value name: "destination,mask,gateway,metric".
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\PersistentRoutes");
        return key?.GetValueNames()
            .Select(v => v.Split(','))
            .Select(p => p.Length >= 4 ? $"{p[0]} mask {p[1]} via {p[2]} metric {p[3]}" : string.Join(",", p))
            .Order(StringComparer.Ordinal)
            .ToList() ?? [];
    }, []);

    // ---------------------------------------------------------------- proxy

    private static ProxyInfo ReadProxy()
    {
        const string ie = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var userBlob = ReadBlob(Registry.CurrentUser, ie + @"\Connections", "DefaultConnectionSettings");
        var winHttp = ParseConnectionBlob(ReadBlob(Registry.LocalMachine, ie + @"\Connections", "WinHttpSettings"));

        return new ProxyInfo
        {
            UserProxyEnabled = ReadInt(Registry.CurrentUser, ie, "ProxyEnable") is int e ? e != 0 : null,
            UserProxyServer = ReadString(Registry.CurrentUser, ie, "ProxyServer"),
            UserProxyBypass = ReadString(Registry.CurrentUser, ie, "ProxyOverride"),
            UserAutoConfigScript = ReadString(Registry.CurrentUser, ie, "AutoConfigURL"),
            UserAutoDetect = userBlob is { Length: > 8 } ? (userBlob[8] & 0x08) != 0 : null,
            WinHttpProxy = winHttp.Proxy ?? "Direct access (no proxy server)",
            WinHttpBypass = winHttp.Bypass,
        };
    }

    /// <summary>
    /// Reads the binary "connection settings" format used by WinINet and WinHTTP:
    /// version, counter, flags (DWORDs), then length-prefixed proxy and bypass strings.
    /// </summary>
    private static (string? Proxy, string? Bypass) ParseConnectionBlob(byte[]? blob)
    {
        try
        {
            if (blob is not { Length: >= 16 })
                return (null, null);
            var flags = BitConverter.ToInt32(blob, 8);
            var proxyLength = BitConverter.ToInt32(blob, 12);
            var proxy = Encoding.ASCII.GetString(blob, 16, proxyLength);
            var bypassLength = BitConverter.ToInt32(blob, 16 + proxyLength);
            var bypass = Encoding.ASCII.GetString(blob, 20 + proxyLength, bypassLength);
            return (flags & 0x02) != 0 && proxy.Length > 0
                ? (proxy, bypass.Length > 0 ? bypass : null)
                : (null, null);
        }
        catch (ArgumentException)
        {
            return (null, null);
        }
    }

    // ---------------------------------------------------------------- hosts file

    private static List<string> ReadHostsFile(List<string> warnings)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        try
        {
            if (!File.Exists(path))
                return [];
            return File.ReadLines(path)
                .Select(line => line.Split('#')[0].Trim())
                .Where(line => line.Length > 0)
                .Select(line => string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .ToList();
        }
        catch (Exception ex)
        {
            warnings.Add($"The hosts file could not be read: {ex.Message}");
            return [];
        }
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Runs <paramref name="read"/>, returning <paramref name="fallback"/> if it throws.</summary>
    private static T Try<T>(Func<T> read, T fallback)
    {
        try { return read(); }
        catch (Exception) { return fallback; }
    }

    private static string? ReadString(RegistryKey root, string path, string name)
    {
        using var key = Try(() => root.OpenSubKey(path), null);
        return Try(() => key?.GetValue(name) as string, null);
    }

    private static int? ReadInt(RegistryKey root, string path, string name)
    {
        using var key = Try(() => root.OpenSubKey(path), null);
        return Try(() => key?.GetValue(name) is int i ? i : (int?)null, null);
    }

    private static byte[]? ReadBlob(RegistryKey root, string path, string name)
    {
        using var key = Try(() => root.OpenSubKey(path), null);
        return Try(() => key?.GetValue(name) as byte[], null);
    }

    private static List<string> SplitList(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
