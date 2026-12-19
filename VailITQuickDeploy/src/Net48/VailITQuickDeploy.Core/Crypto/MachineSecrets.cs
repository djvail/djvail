using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VailITQuickDeploy.Core.Crypto
{
    /// <summary>
    /// Keeps the configuration password on a server, and lets the manager deliver it safely.
    /// See the .NET 10 edition for the full description; the files are the same in both editions.
    /// </summary>
    public sealed class MachineSecrets
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VailITQuickDeploy.v1");
        private const int RsaKeySize = 3072;
        private readonly DataPaths _paths;

        public MachineSecrets(DataPaths paths) { _paths = paths; }

        public bool HasStoredPassword { get { return File.Exists(_paths.PasswordFile); } }

        public void EnsureKeyPair()
        {
            if (File.Exists(_paths.PrivateKeyFile) && File.Exists(_paths.PublicKeyFile)) return;
            // RSACng (not RSACryptoServiceProvider): only CNG does OAEP with SHA-256 on .NET Framework.
            using (var rsa = new RSACng(RsaKeySize))
            {
                File.WriteAllBytes(_paths.PrivateKeyFile, Protect(Encoding.UTF8.GetBytes(rsa.ToXmlString(true))));
                File.WriteAllText(_paths.PublicKeyFile, rsa.ToXmlString(false));
            }
            Log.Info("Created a new key pair for password delivery (public.key).");
        }

        public void StorePassword(string password)
        {
            VaultCrypto.ValidatePassword(password);
            File.WriteAllBytes(_paths.PasswordFile, Protect(Encoding.UTF8.GetBytes(password)));
        }

        public string TryLoadPassword()
        {
            try
            {
                return File.Exists(_paths.PasswordFile)
                    ? Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(_paths.PasswordFile)))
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
            if (File.Exists(_paths.PasswordFile)) File.Delete(_paths.PasswordFile);
        }

        /// <summary>If the manager has delivered a password (password.vqk), store it. Returns true if a new password was accepted.</summary>
        public bool TryAcceptPendingPassword()
        {
            if (!File.Exists(_paths.PendingPasswordFile)) return false;
            try
            {
                byte[] wrapped = File.ReadAllBytes(_paths.PendingPasswordFile);
                using (var rsa = new RSACng())
                {
                    rsa.FromXmlString(Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(_paths.PrivateKeyFile))));
                    string password = Encoding.UTF8.GetString(rsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256));
                    StorePassword(password);
                }
                Log.Info("A new configuration password was delivered and stored.");
                return true;
            }
            catch (Exception ex)
            {
                // C# 6 exception filters ("when") exist in C# 7.3 too, but a plain catch-all is the classic style.
                if (!(ex is CryptographicException || ex is IOException || ex is ArgumentException)) throw;
                Log.Error("A delivered password (password.vqk) could not be read; it was discarded", ex);
                return false;
            }
            finally
            {
                try { File.Delete(_paths.PendingPasswordFile); } catch (IOException) { }
            }
        }

        /// <summary>Used by the manager: encrypt a password so only the server owning <paramref name="publicKeyXml"/> can read it.</summary>
        public static byte[] WrapPasswordForServer(string publicKeyXml, string password)
        {
            VaultCrypto.ValidatePassword(password);
            using (var rsa = new RSACng())
            {
                rsa.FromXmlString(publicKeyXml);
                return rsa.Encrypt(Encoding.UTF8.GetBytes(password), RSAEncryptionPadding.OaepSHA256);
            }
        }

        private static byte[] Protect(byte[] data) { return ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine); }
        private static byte[] Unprotect(byte[] data) { return ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine); }
    }
}
