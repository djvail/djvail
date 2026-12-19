using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace VailITNetInfo.Collection
{
    /// <summary>
    /// Reads the computer's current network settings. One call to <see cref="Collect"/> takes a few
    /// tens of milliseconds and touches nothing on the network: it only asks Windows what it knows.
    /// </summary>
    /// <remarks>
    /// Most of the data comes from System.Net.NetworkInformation, which is the same in both editions.
    /// Every individual read is wrapped in <see cref="Try{T}"/> so one unsupported property (or one odd
    /// virtual adapter) never stops the whole report.
    /// </remarks>
    public static class NetworkCollector
    {
        public const string Edition = ".NET Framework 4.8";

        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public static NetworkSnapshot Collect()
        {
            var warnings = new List<string>();

            var nics = Try(() => NetworkInterface.GetAllNetworkInterfaces(), new NetworkInterface[0])
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var profiles = ReadNetworkProfiles(warnings);
            var adapters = nics.Select(n => ReadAdapter(n, profiles)).ToList();

            // Route table rows only carry an interface number; show the adapter name instead.
            var interfaceNames = new Dictionary<int, string>();
            foreach (var a in adapters)
                if (a.IPv4InterfaceIndex.HasValue && !interfaceNames.ContainsKey(a.IPv4InterfaceIndex.Value))
                    interfaceNames.Add(a.IPv4InterfaceIndex.Value, a.Name);

            return new NetworkSnapshot
            {
                ComputerName = Environment.MachineName,
                CollectedAt = DateTimeOffset.Now,
                Tool = "VailITNetInfo " + Version + " (" + Edition + " edition)",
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
        }

        // ------------------------------------------------------------ computer

        private static ComputerInfo ReadComputer()
        {
            var global = Try(() => IPGlobalProperties.GetIPGlobalProperties(), null);
            const string tcpip = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
            const string dnsPolicy = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";

            // A search list set by Group Policy wins over the local one.
            var searchList = ReadString(Registry.LocalMachine, dnsPolicy, "SearchList");
            if (string.IsNullOrWhiteSpace(searchList))
                searchList = ReadString(Registry.LocalMachine, tcpip, "SearchList");

            var primarySuffix = ReadString(Registry.LocalMachine, dnsPolicy, "PrimaryDnsSuffix");
            if (string.IsNullOrWhiteSpace(primarySuffix))
                primarySuffix = ReadString(Registry.LocalMachine, tcpip, "NV Domain");

            var routing = ReadInt(Registry.LocalMachine, tcpip, "IPEnableRouter");

            return new ComputerInfo
            {
                ComputerName = Environment.MachineName,
                HostName = Try(() => global == null ? null : global.HostName, null),
                DomainName = Try(() => global == null ? null : global.DomainName, null),
                PrimaryDnsSuffix = primarySuffix,
                DnsSuffixSearchList = SplitList(searchList),
                NetBiosNodeType = Try(() => global == null ? null : global.NodeType.ToString(), null),
                IsWinsProxy = Try(() => global == null ? (bool?)null : global.IsWinsProxy, null),
                IpRoutingEnabled = routing.HasValue ? routing.Value != 0 : (bool?)null,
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
            int b;
            if (name != null && int.TryParse(build, out b) && b >= 22000)
                name = name.Replace("Windows 10", "Windows 11");

            if (name == null)
                return RuntimeInformation.OSDescription;
            return (name + " " + display + " (build " + build + (ubr.HasValue ? "." + ubr.Value : "") + ")").Replace("  ", " ");
        }

        // ------------------------------------------------------------ adapters

        private static AdapterInfo ReadAdapter(NetworkInterface nic, Dictionary<int, ProfileInfo> profiles)
        {
            var ip = Try(() => nic.GetIPProperties(), null);
            var v4 = Try(() => ip == null ? null : ip.GetIPv4Properties(), null);
            var v6 = Try(() => ip == null ? null : ip.GetIPv6Properties(), null);

            var ipv4 = new List<string>();
            var ipv6 = new List<string>();
            var ipv6Auto = new List<string>();
            var unicast = Try(() => ip == null ? null : ip.UnicastAddresses.ToList(), null) ?? new List<UnicastIPAddressInformation>();
            foreach (var u in unicast)
            {
                var origin = Try(() => u.PrefixOrigin, PrefixOrigin.Other);
                string originText;
                switch (origin)
                {
                    case PrefixOrigin.Dhcp: originText = "DHCP"; break;
                    case PrefixOrigin.Manual: originText = "Manual"; break;
                    case PrefixOrigin.WellKnown: originText = "Link-local"; break;
                    case PrefixOrigin.RouterAdvertisement: originText = "Router advertisement"; break;
                    default: originText = "Other"; break;
                }

                var prefix = Try(() => u.PrefixLength, -1);
                var address = prefix >= 0 ? u.Address + "/" + prefix : u.Address.ToString();

                if (u.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    var mask = Try(() => u.IPv4Mask == null ? null : u.IPv4Mask.ToString(), null);
                    ipv4.Add(address + (mask == null ? "" : " (mask " + mask + ")") + " [" + originText + "]");
                }
                else if (u.Address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    // Addresses built from router adverts include privacy addresses that Windows
                    // replaces every day, and tunnel (Teredo) addresses contain the public IP, so they
                    // are kept apart and not used to detect changes.
                    var text = address + " [" + originText + "]";
                    var changesOnItsOwn = origin == PrefixOrigin.RouterAdvertisement || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel;
                    (changesOnItsOwn ? ipv6Auto : ipv6).Add(text);
                }
            }

            ProfileInfo profile;
            profiles.TryGetValue(v4 == null ? -1 : Try(() => v4.Index, -1), out profile);

            return new AdapterInfo
            {
                Name = nic.Name,
                Description = nic.Description,
                Id = nic.Id,
                Type = nic.NetworkInterfaceType.ToString(),
                Status = nic.OperationalStatus.ToString(),
                LinkSpeed = FormatSpeed(Try(() => nic.Speed, -1L)),
                MacAddress = FormatMac(Try(() => nic.GetPhysicalAddress(), null)),
                NetworkProfile = profile == null ? null : profile.Name,
                NetworkCategory = profile == null ? null : profile.Category,
                Connectivity = profile == null ? null : profile.Connectivity,
                DhcpEnabled = Try(() => v4 == null ? (bool?)null : v4.IsDhcpEnabled, null),
                AutoconfigurationActive = Try(() => v4 == null ? (bool?)null : v4.IsAutomaticPrivateAddressingActive, null),
                IPv4Addresses = ipv4,
                IPv6Addresses = ipv6,
                IPv6AutoAddresses = ipv6Auto,
                DefaultGateways = Addresses(() => ip == null ? null : ip.GatewayAddresses.Select(g => g.Address)),
                DhcpServers = Addresses(() => ip == null ? null : ip.DhcpServerAddresses),
                DnsServers = Addresses(() => ip == null ? null : ip.DnsAddresses),
                DnsSuffix = Try(() => ip == null ? null : ip.DnsSuffix, null),
                RegisterInDns = Try(() => ip == null ? (bool?)null : ip.IsDynamicDnsEnabled, null),
                WinsServers = Addresses(() => ip == null ? null : ip.WinsServersAddresses),
                UsesWins = Try(() => v4 == null ? (bool?)null : v4.UsesWins, null),
                IPv4InterfaceIndex = Try(() => v4 == null ? (int?)null : v4.Index, null),
                IPv4Mtu = Try(() => v4 == null ? (int?)null : v4.Mtu, null),
                IPv4Forwarding = Try(() => v4 == null ? (bool?)null : v4.IsForwardingEnabled, null),
                IPv6InterfaceIndex = Try(() => v6 == null ? (int?)null : v6.Index, null),
                IPv6Mtu = Try(() => v6 == null ? (int?)null : v6.Mtu, null),
            };
        }

        private static List<string> Addresses(Func<IEnumerable<IPAddress>> read)
        {
            return Try(() =>
            {
                var addresses = read();
                return addresses == null ? null : addresses.Select(a => a.ToString()).Distinct().ToList();
            }, null) ?? new List<string>();
        }

        private static string FormatSpeed(long bitsPerSecond)
        {
            if (bitsPerSecond <= 0) return null;
            if (bitsPerSecond >= 1000000000) return (bitsPerSecond / 1000000000.0).ToString("0.#") + " Gbps";
            if (bitsPerSecond >= 1000000) return (bitsPerSecond / 1000000.0).ToString("0.#") + " Mbps";
            return (bitsPerSecond / 1000.0).ToString("0.#") + " Kbps";
        }

        private static string FormatMac(PhysicalAddress mac)
        {
            var bytes = mac == null ? null : mac.GetAddressBytes();
            return bytes == null || bytes.Length == 0 ? null : string.Join("-", bytes.Select(b => b.ToString("X2")));
        }

        // ------------------------------------------------------------ network profiles (WMI)

        private sealed class ProfileInfo
        {
            public string Name;
            public string Category;
            public string Connectivity;
        }

        /// <summary>
        /// The network "location" Windows assigned to each connected adapter (Domain / Private / Public),
        /// keyed by interface index. This is the one place a WMI query is worth its cost.
        /// </summary>
        private static Dictionary<int, ProfileInfo> ReadNetworkProfiles(List<string> warnings)
        {
            var result = new Dictionary<int, ProfileInfo>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    new ManagementScope(@"root\StandardCimv2"),
                    new ObjectQuery("SELECT InterfaceIndex, Name, NetworkCategory, IPv4Connectivity FROM MSFT_NetConnectionProfile")))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject item in results)
                    {
                        using (item)
                        {
                            var index = Convert.ToInt32(item["InterfaceIndex"]);
                            string category;
                            switch (Convert.ToInt32(item["NetworkCategory"]))
                            {
                                case 0: category = "Public"; break;
                                case 1: category = "Private"; break;
                                case 2: category = "Domain"; break;
                                default: category = Convert.ToString(item["NetworkCategory"]); break;
                            }
                            string connectivity;
                            switch (Convert.ToInt32(item["IPv4Connectivity"]))
                            {
                                case 0: connectivity = "Disconnected"; break;
                                case 1: connectivity = "No traffic"; break;
                                case 2: connectivity = "Subnet"; break;
                                case 3: connectivity = "Local network"; break;
                                case 4: connectivity = "Internet"; break;
                                default: connectivity = Convert.ToString(item["IPv4Connectivity"]); break;
                            }
                            if (!result.ContainsKey(index))
                                result.Add(index, new ProfileInfo { Name = item["Name"] as string, Category = category, Connectivity = connectivity });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add("Network profiles could not be read: " + ex.Message);
            }
            return result;
        }

        // ------------------------------------------------------------ routes

        private sealed class RouteRow
        {
            public uint Dest;
            public int Prefix;
            public RouteInfo Route;
        }

        private static List<RouteInfo> ReadRoutes(Dictionary<int, string> interfaceNames, List<string> warnings)
        {
            var routes = new List<RouteRow>();
            var size = 0;
            var buffer = IntPtr.Zero;
            try
            {
                // Ask for the size first, then read. Retry in case the table grew in between.
                var error = NativeMethods.GetIpForwardTable(IntPtr.Zero, ref size, true);
                for (var attempt = 0; attempt < 3 && error == NativeMethods.ErrorInsufficientBuffer; attempt++)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = Marshal.AllocHGlobal(size);
                    error = NativeMethods.GetIpForwardTable(buffer, ref size, true);
                }
                if (error != NativeMethods.ErrorSuccess)
                {
                    warnings.Add("The routing table could not be read (error " + error + ").");
                    return new List<RouteInfo>();
                }

                // MIB_IPFORWARDTABLE: a count, then rows of 14 DWORDs (MIB_IPFORWARDROW).
                var count = Marshal.ReadInt32(buffer);
                const int rowSize = 14 * 4;
                for (var i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(buffer, 4 + i * rowSize);
                    var dest = (uint)Marshal.ReadInt32(row, 0);
                    var mask = (uint)Marshal.ReadInt32(row, 4);
                    var nextHop = (uint)Marshal.ReadInt32(row, 12);
                    var ifIndex = Marshal.ReadInt32(row, 16);
                    var type = Marshal.ReadInt32(row, 20);
                    var proto = Marshal.ReadInt32(row, 24);

                    var destIp = new IPAddress(dest);
                    var prefix = CountBits(mask);
                    var firstByte = destIp.GetAddressBytes()[0];

                    // Leave out the noise: loopback, multicast, broadcast and the /32 host routes
                    // Windows adds for each local address (those are already in the adapter list).
                    if (firstByte == 127 || firstByte >= 224 || (prefix == 32 && type == 3))
                        continue;

                    string name;
                    if (!interfaceNames.TryGetValue(ifIndex, out name))
                        name = "interface " + ifIndex;
                    var gateway = type == 3 ? "on-link" : new IPAddress(nextHop).ToString();
                    routes.Add(new RouteRow
                    {
                        Dest = (uint)IPAddress.NetworkToHostOrder((int)dest),
                        Prefix = prefix,
                        Route = new RouteInfo(destIp + "/" + prefix, gateway, name, ProtocolName(proto)),
                    });
                }
            }
            catch (Exception ex)
            {
                warnings.Add("The routing table could not be read: " + ex.Message);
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

        /// <summary>Number of 1 bits in a subnet mask. (.NET Core 3.0+ has BitOperations.PopCount.)</summary>
        private static int CountBits(uint value)
        {
            var count = 0;
            for (; value != 0; value &= value - 1)
                count++;
            return count;
        }

        private static string ProtocolName(int proto)
        {
            switch (proto)
            {
                case 2: return "Local";
                case 3: return "Network management";
                case 4: return "ICMP redirect";
                case 8: return "RIP";
                case 13: return "OSPF";
                case 14: return "BGP";
                case 10002: return "Auto static";
                case 10006:
                case 10007: return "Static";
                default: return "Protocol " + proto;
            }
        }

        private static List<string> ReadPersistentRoutes()
        {
            return Try(() =>
            {
                // "route -p add" stores each route as a value name: "destination,mask,gateway,metric".
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\PersistentRoutes"))
                {
                    if (key == null)
                        return new List<string>();
                    return key.GetValueNames()
                        .Select(v => v.Split(','))
                        .Select(p => p.Length >= 4 ? p[0] + " mask " + p[1] + " via " + p[2] + " metric " + p[3] : string.Join(",", p))
                        .OrderBy(s => s, StringComparer.Ordinal)
                        .ToList();
                }
            }, new List<string>());
        }

        // ------------------------------------------------------------ proxy

        private static ProxyInfo ReadProxy()
        {
            const string ie = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
            var userBlob = ReadBlob(Registry.CurrentUser, ie + @"\Connections", "DefaultConnectionSettings");
            string winHttpProxy, winHttpBypass;
            ParseConnectionBlob(ReadBlob(Registry.LocalMachine, ie + @"\Connections", "WinHttpSettings"), out winHttpProxy, out winHttpBypass);
            var enabled = ReadInt(Registry.CurrentUser, ie, "ProxyEnable");

            return new ProxyInfo
            {
                UserProxyEnabled = enabled.HasValue ? enabled.Value != 0 : (bool?)null,
                UserProxyServer = ReadString(Registry.CurrentUser, ie, "ProxyServer"),
                UserProxyBypass = ReadString(Registry.CurrentUser, ie, "ProxyOverride"),
                UserAutoConfigScript = ReadString(Registry.CurrentUser, ie, "AutoConfigURL"),
                UserAutoDetect = userBlob != null && userBlob.Length > 8 ? (userBlob[8] & 0x08) != 0 : (bool?)null,
                WinHttpProxy = winHttpProxy ?? "Direct access (no proxy server)",
                WinHttpBypass = winHttpBypass,
            };
        }

        /// <summary>
        /// Reads the binary "connection settings" format used by WinINet and WinHTTP:
        /// version, counter, flags (DWORDs), then length-prefixed proxy and bypass strings.
        /// </summary>
        private static void ParseConnectionBlob(byte[] blob, out string proxy, out string bypass)
        {
            proxy = null;
            bypass = null;
            try
            {
                if (blob == null || blob.Length < 16)
                    return;
                var flags = BitConverter.ToInt32(blob, 8);
                var proxyLength = BitConverter.ToInt32(blob, 12);
                var proxyText = Encoding.ASCII.GetString(blob, 16, proxyLength);
                var bypassLength = BitConverter.ToInt32(blob, 16 + proxyLength);
                var bypassText = Encoding.ASCII.GetString(blob, 20 + proxyLength, bypassLength);
                if ((flags & 0x02) != 0 && proxyText.Length > 0)
                {
                    proxy = proxyText;
                    bypass = bypassText.Length > 0 ? bypassText : null;
                }
            }
            catch (ArgumentException)
            {
                // Unexpected layout: report no proxy rather than fail.
            }
        }

        // ------------------------------------------------------------ hosts file

        private static List<string> ReadHostsFile(List<string> warnings)
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
            try
            {
                if (!File.Exists(path))
                    return new List<string>();
                return File.ReadLines(path)
                    .Select(line => line.Split('#')[0].Trim())
                    .Where(line => line.Length > 0)
                    .Select(line => string.Join(" ", line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)))
                    .ToList();
            }
            catch (Exception ex)
            {
                warnings.Add("The hosts file could not be read: " + ex.Message);
                return new List<string>();
            }
        }

        // ------------------------------------------------------------ helpers

        /// <summary>Runs <paramref name="read"/>, returning <paramref name="fallback"/> if it throws.</summary>
        private static T Try<T>(Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception) { return fallback; }
        }

        private static string ReadString(RegistryKey root, string path, string name)
        {
            return Try(() =>
            {
                using (var key = root.OpenSubKey(path))
                    return key == null ? null : key.GetValue(name) as string;
            }, null);
        }

        private static int? ReadInt(RegistryKey root, string path, string name)
        {
            return Try(() =>
            {
                using (var key = root.OpenSubKey(path))
                {
                    var value = key == null ? null : key.GetValue(name);
                    return value is int ? (int)value : (int?)null;
                }
            }, null);
        }

        private static byte[] ReadBlob(RegistryKey root, string path, string name)
        {
            return Try(() =>
            {
                using (var key = root.OpenSubKey(path))
                    return key == null ? null : key.GetValue(name) as byte[];
            }, null);
        }

        private static List<string> SplitList(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return new List<string>();
            return text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToList();
        }
    }
}
