using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using VailITQuickDeploy.Core.Execution;

namespace VailITQuickDeploy.Core.Network;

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
            OsVersion = RuntimeInformation.OSDescription,
            CollectedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
            CollectedBy = $"{AppInfo.ProductName} {AppInfo.Version} ({AppInfo.Edition})",
        };

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!includeAllAdapters && nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            snapshot.Adapters.Add(Describe(nic));
        }

        if (includeIpconfig && OperatingSystem.IsWindows()) snapshot.IpconfigAll = RunIpconfig();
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
            SpeedMbps = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0,
            MacAddress = FormatMac(nic.GetPhysicalAddress()),
            DnsSuffix = props.DnsSuffix,
            DynamicDnsRegistration = Try(() => props.IsDynamicDnsEnabled),
        };

        // Each property is read on its own: some are not supported on every adapter type.
        var v4 = Try(() => nic.Supports(NetworkInterfaceComponent.IPv4) ? props.GetIPv4Properties() : null);
        if (v4 is not null)
        {
            info.Mtu = Try<int?>(() => v4.Mtu);
            info.DhcpEnabled = Try<bool?>(() => v4.IsDhcpEnabled);
        }

        foreach (var ua in props.UnicastAddresses)
        {
            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                string mask = Try(() => ua.IPv4Mask?.ToString()) ?? "";
                info.IPv4Addresses.Add($"{ua.Address}/{ua.PrefixLength}" + (mask.Length > 0 ? $" (mask {mask})" : ""));
            }
            else if (ua.Address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                info.IPv6Addresses.Add($"{ua.Address}/{ua.PrefixLength}");
            }
        }
        info.Gateways.AddRange(props.GatewayAddresses.Select(g => g.Address.ToString()));
        info.DnsServers.AddRange(props.DnsAddresses.Select(a => a.ToString()));
        info.DhcpServers.AddRange(Try(() => props.DhcpServerAddresses.Select(a => a.ToString()).ToList()) ?? []);
        info.WinsServers.AddRange(Try(() => props.WinsServersAddresses.Select(a => a.ToString()).ToList()) ?? []);
        return info;
    }

    private static string FormatMac(PhysicalAddress mac)
    {
        var bytes = mac.GetAddressBytes();
        return bytes.Length == 0 ? "" : string.Join("-", bytes.Select(b => b.ToString("X2")));
    }

    private static T? Try<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotImplementedException) { return default; }
    }

    private static string? RunIpconfig()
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
            using var p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return output.Trim();
        }
        catch (Exception ex)
        {
            Log.Warn($"ipconfig /all could not be run: {ex.Message}");
            return null;
        }
    }
}
