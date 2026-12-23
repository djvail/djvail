using System.Security.Cryptography;
using System.Text;

namespace VailITQuickDeploy.Core.Crypto;

/// <summary>
/// Keeps the configuration password on a server, and lets the manager deliver it safely.
///
/// * The password is stored in password.dat, encrypted with Windows DPAPI (machine scope), so the file
///   is useless on any other computer. The data folder is locked down to SYSTEM and Administrators.
/// * On first start the service creates an RSA key pair. The public half is written to public.key.
///   The manager reads it over the admin share, encrypts the password with it (RSA-OAEP-SHA256) and
///   writes password.vqk. Only this server's service can open that file; it then stores the password
///   with DPAPI and deletes password.vqk. The password never crosses the network in clear text.
/// </summary>
public sealed class MachineSecrets(DataPaths paths)
{
    private static readonly byte[] Entropy = "VailITQuickDeploy.v1"u8.ToArray();
    private const int RsaKeySize = 3072;

    public bool HasStoredPassword => File.Exists(paths.PasswordFile);

    public void EnsureKeyPair()
    {
        if (File.Exists(paths.PrivateKeyFile) && File.Exists(paths.PublicKeyFile)) return;
        using var rsa = RSA.Create(RsaKeySize);
        File.WriteAllBytes(paths.PrivateKeyFile, Protect(Encoding.UTF8.GetBytes(rsa.ToXmlString(true))));
        File.WriteAllText(paths.PublicKeyFile, rsa.ToXmlString(false));
        Log.Info("Created a new key pair for password delivery (public.key).");
    }

    public void StorePassword(string password)
    {
        VaultCrypto.ValidatePassword(password);
        File.WriteAllBytes(paths.PasswordFile, Protect(Encoding.UTF8.GetBytes(password)));
    }

    public string? TryLoadPassword()
    {
        try
        {
            return File.Exists(paths.PasswordFile)
                ? Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(paths.PasswordFile)))
                : null;
        }
        catch (CryptographicException ex)
        {
            Log.Error("password.dat could not be decrypted on this machine", ex);
            return null;
        }
    }

    public void ClearPassword()
    {
        if (File.Exists(paths.PasswordFile)) File.Delete(paths.PasswordFile);
    }

    /// <summary>If the manager has delivered a password (password.vqk), store it. Returns true if a new password was accepted.</summary>
    public bool TryAcceptPendingPassword()
    {
        if (!File.Exists(paths.PendingPasswordFile)) return false;
        try
        {
            byte[] wrapped = File.ReadAllBytes(paths.PendingPasswordFile);
            using var rsa = RSA.Create();
            rsa.FromXmlString(Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(paths.PrivateKeyFile))));
            string password = Encoding.UTF8.GetString(rsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256));
            StorePassword(password);
            Log.Info("A new configuration password was delivered and stored.");
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or ArgumentException)
        {
            Log.Error("A delivered password (password.vqk) could not be read; it was discarded", ex);
            return false;
        }
        finally
        {
            try { File.Delete(paths.PendingPasswordFile); } catch (IOException) { }
        }
    }

    /// <summary>Used by the manager: encrypt a password so only the server owning <paramref name="publicKeyXml"/> can read it.</summary>
    public static byte[] WrapPasswordForServer(string publicKeyXml, string password)
    {
        VaultCrypto.ValidatePassword(password);
        using var rsa = RSA.Create();
        rsa.FromXmlString(publicKeyXml);
        return rsa.Encrypt(Encoding.UTF8.GetBytes(password), RSAEncryptionPadding.OaepSHA256);
    }

    private static byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);
    private static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);
}
