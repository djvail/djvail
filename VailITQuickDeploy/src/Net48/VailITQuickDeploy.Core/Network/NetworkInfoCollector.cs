using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using VailITQuickDeploy.Core.Execution;

namespace VailITQuickDeploy.Core.Network
{
    /// <summary>Reads the current network settings of this computer using System.Net.NetworkInformation.</summary>
    public static class NetworkInfoCollector
    {
        public static NetworkSnapshot Collect(bool includeAllAdapters, bool includeIpconfig)
        {
            var global = IPGlobalProperties.GetIPGlobalProperties();
            var snapshot = new NetworkSnapshot
            {
                ComputerName = Environment.MachineName,
                HostName = global.HostName,
                DomainName = global.DomainName,
                OsVersion = Environment.OSVersion.VersionString,
                CollectedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
                CollectedBy = AppInfo.ProductName + " " + AppInfo.Version + " (" + AppInfo.Edition + ")",
            };

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (!includeAllAdapters && (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel))
                    continue;
                snapshot.Adapters.Add(Describe(nic));
            }

            if (includeIpconfig && Environment.OSVersion.Platform == PlatformID.Win32NT) snapshot.IpconfigAll = RunIpconfig();
            return snapshot;
        }

        private static AdapterInfo Describe(NetworkInterface nic)
        {
            var props = nic.GetIPProperties();
            var info = new AdapterInfo
            {
                Name = nic.Name,
                Description = nic.Description,
                Id = nic.Id,
                Type = nic.NetworkInterfaceType.ToString(),
                Status = nic.OperationalStatus.ToString(),
                SpeedMbps = nic.Speed > 0 ? nic.Speed / 1000000 : 0,
                MacAddress = string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                DnsSuffix = props.DnsSuffix,
                DynamicDnsRegistration = Try(() => props.IsDynamicDnsEnabled),
            };

            var v4 = Try(() => nic.Supports(NetworkInterfaceComponent.IPv4) ? props.GetIPv4Properties() : null);
            if (v4 != null)
            {
                info.Mtu = Try<int?>(() => v4.Mtu);
                info.DhcpEnabled = Try<bool?>(() => v4.IsDhcpEnabled);
            }

            foreach (var ua in props.UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    string mask = Try(() => ua.IPv4Mask == null ? null : ua.IPv4Mask.ToString()) ?? "";
                    info.IPv4Addresses.Add(ua.Address + "/" + ua.PrefixLength + (mask.Length > 0 ? " (mask " + mask + ")" : ""));
                }
                else if (ua.Address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    info.IPv6Addresses.Add(ua.Address + "/" + ua.PrefixLength);
                }
            }
            info.Gateways.AddRange(props.GatewayAddresses.Select(g => g.Address.ToString()));
            info.DnsServers.AddRange(props.DnsAddresses.Select(a => a.ToString()));
            var dhcp = Try(() => props.DhcpServerAddresses.Select(a => a.ToString()).ToList());
            if (dhcp != null) info.DhcpServers.AddRange(dhcp);
            var wins = Try(() => props.WinsServersAddresses.Select(a => a.ToString()).ToList());
            if (wins != null) info.WinsServers.AddRange(wins);
            return info;
        }

        private static T Try<T>(Func<T> read)
        {
            try { return read(); }
            catch (NetworkInformationException) { return default(T); }
            catch (PlatformNotSupportedException) { return default(T); }
            catch (NotImplementedException) { return default(T); }
        }

        private static string RunIpconfig()
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/all")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = ProcessLauncher.ConsoleEncoding,
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(30000);
                    return output.Trim();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("ipconfig /all could not be run: " + ex.Message);
                return null;
            }
        }
    }
}
