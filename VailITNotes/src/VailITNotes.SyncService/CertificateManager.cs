using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using VailITNotes.Core.Sync;

namespace VailITNotes.SyncService;

/// <summary>
/// Loads the HTTPS certificate: the one named in appsettings.json, or a self-signed one made on
/// first start and kept in the data folder (its password protected with Windows DPAPI).
/// </summary>
public static class CertificateManager
{
    /// <param name="forTls">False when only the fingerprint is needed: the private key is then not stored by Windows.</param>
    public static X509Certificate2 LoadOrCreate(SyncServiceOptions options, bool forTls = true)
    {
        // For TLS, Windows needs the key in a key store: the service account's own (LOCAL SERVICE has one).
        X509KeyStorageFlags flags = forTls ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
        if (!string.IsNullOrWhiteSpace(options.CertificatePath))
            return X509CertificateLoader.LoadPkcs12FromFile(Environment.ExpandEnvironmentVariables(options.CertificatePath),
                options.CertificatePassword, flags);

        string folder = options.ResolvedDataFolder;
        Directory.CreateDirectory(folder);
        string pfxPath = Path.Combine(folder, "server.pfx");
        string keyPath = Path.Combine(folder, "server.pfx.key");

        if (File.Exists(pfxPath) && File.Exists(keyPath))
        {
            string password = Unprotect(File.ReadAllBytes(keyPath));
            return X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password, flags);
        }

        string newPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        byte[] pfx = CreateSelfSigned(newPassword);
        File.WriteAllBytes(pfxPath, pfx);
        File.WriteAllBytes(keyPath, Protect(newPassword));
        return X509CertificateLoader.LoadPkcs12(pfx, newPassword, flags);
    }

    public static string Fingerprint(X509Certificate2 cert) =>
        SyncCrypto.FormatFingerprint(cert.GetCertHashString(HashAlgorithmName.SHA256));

    private static byte[] CreateSelfSigned(string password)
    {
        string host = Environment.MachineName;
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN=VailITNotes Sync ({host})", key, HashAlgorithmName.SHA256);

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName(host);
        try
        {
            string fqdn = Dns.GetHostEntry(host).HostName;
            if (!string.Equals(fqdn, host, StringComparison.OrdinalIgnoreCase))
                san.AddDnsName(fqdn);
        }
        catch (SocketException)
        {
        }
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        foreach (IPAddress ip in LocalAddresses())
            san.AddIpAddress(ip);

        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return cert.Export(X509ContentType.Pfx, password);
    }

    private static IEnumerable<IPAddress> LocalAddresses()
    {
        NetworkInterface[] nics;
        try
        {
            nics = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            yield break;
        }
        foreach (NetworkInterface nic in nics)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork
                    || (a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal))
                    yield return a.Address;
        }
    }

    private static byte[] Protect(string text)
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes(text);
        return OperatingSystem.IsWindows() ? ProtectedData.Protect(data, null, DataProtectionScope.LocalMachine) : data;
    }

    private static string Unprotect(byte[] data) =>
        System.Text.Encoding.UTF8.GetString(OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(data, null, DataProtectionScope.LocalMachine)
            : data);
}
