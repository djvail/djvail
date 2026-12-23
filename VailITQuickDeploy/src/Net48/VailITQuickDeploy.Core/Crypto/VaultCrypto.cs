using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VailITQuickDeploy.Core.Crypto
{
    /// <summary>
    /// Password-based encryption for configuration files (.vqd) and commands (.vqc).
    ///
    /// File layout - identical in the .NET 10 and .NET Framework 4.8 editions:
    /// <code>
    ///  [4]  "VQD1"                      magic / format version
    ///  [4]  PBKDF2 iteration count       Int32, little-endian
    ///  [16] salt                        random per file
    ///  [16] IV                          random per file
    ///  [n]  AES-256-CBC ciphertext      PKCS#7 padding
    ///  [32] HMAC-SHA256                 over every byte above (encrypt-then-MAC)
    /// </code>
    /// .NET Framework has no one-shot crypto helpers (EncryptCbc, HashData, Pbkdf2...), so this file uses
    /// the classic transform / instance APIs. Compare with src\Net10\...\Crypto\VaultCrypto.cs.
    /// </summary>
    public static class VaultCrypto
    {
        public const int DefaultIterations = 210000;
        public const int MinimumPasswordLength = 8;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("VQD1");
        private const int SaltSize = 16, IvSize = 16, MacSize = 32;
        private const int HeaderSize = 4 + 4 + SaltSize + IvSize;

        public static bool LooksEncrypted(byte[] data)
        {
            return data != null && data.Length >= 4 && data[0] == Magic[0] && data[1] == Magic[1] && data[2] == Magic[2] && data[3] == Magic[3];
        }

        public static byte[] EncryptString(string plainText, string password)
        {
            return Encrypt(Encoding.UTF8.GetBytes(plainText), password);
        }

        public static string DecryptString(byte[] data, string password)
        {
            return Encoding.UTF8.GetString(Decrypt(data, password));
        }

        public static byte[] Encrypt(byte[] plain, string password, int iterations = DefaultIterations)
        {
            if (plain == null) throw new ArgumentNullException("plain");
            ValidatePassword(password);

            byte[] salt = RandomBytes(SaltSize);
            byte[] iv = RandomBytes(IvSize);
            byte[] encKey, macKey;
            DeriveKeys(password, salt, iterations, out encKey, out macKey);
            try
            {
                byte[] cipher;
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    using (var encryptor = aes.CreateEncryptor(encKey, iv))
                        cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
                }

                var output = new byte[HeaderSize + cipher.Length + MacSize];
                Buffer.BlockCopy(Magic, 0, output, 0, 4);
                WriteInt32LittleEndian(output, 4, iterations);
                Buffer.BlockCopy(salt, 0, output, 8, SaltSize);
                Buffer.BlockCopy(iv, 0, output, 8 + SaltSize, IvSize);
                Buffer.BlockCopy(cipher, 0, output, HeaderSize, cipher.Length);
                int macOffset = HeaderSize + cipher.Length;
                using (var hmac = new HMACSHA256(macKey))
                {
                    byte[] mac = hmac.ComputeHash(output, 0, macOffset);
                    Buffer.BlockCopy(mac, 0, output, macOffset, MacSize);
                }
                return output;
            }
            finally
            {
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        public static byte[] Decrypt(byte[] data, string password)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (string.IsNullOrEmpty(password)) throw new WrongPasswordException();
            if (data.Length < HeaderSize + 16 + MacSize || !LooksEncrypted(data))
                throw new InvalidDataException("This is not a VailITQuickDeploy encrypted file.");

            int iterations = ReadInt32LittleEndian(data, 4);
            if (iterations < 10000 || iterations > 10000000)
                throw new InvalidDataException("The encrypted file header is damaged.");

            var salt = new byte[SaltSize];
            var iv = new byte[IvSize];
            Buffer.BlockCopy(data, 8, salt, 0, SaltSize);
            Buffer.BlockCopy(data, 8 + SaltSize, iv, 0, IvSize);
            int macOffset = data.Length - MacSize;

            byte[] encKey, macKey;
            DeriveKeys(password, salt, iterations, out encKey, out macKey);
            try
            {
                byte[] expected;
                using (var hmac = new HMACSHA256(macKey))
                    expected = hmac.ComputeHash(data, 0, macOffset);
                if (!FixedTimeEquals(expected, data, macOffset))
                    throw new WrongPasswordException();

                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    using (var decryptor = aes.CreateDecryptor(encKey, iv))
                        return decryptor.TransformFinalBlock(data, HeaderSize, macOffset - HeaderSize);
                }
            }
            finally
            {
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        public static void ValidatePassword(string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
                throw new ArgumentException("The password must be at least " + MinimumPasswordLength + " characters.", "password");
        }

        private static void DeriveKeys(string password, byte[] salt, int iterations, out byte[] encKey, out byte[] macKey)
        {
            // The HashAlgorithmName overload exists from .NET Framework 4.7.2 (older versions only do SHA-1).
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256))
            {
                byte[] keys = kdf.GetBytes(64);
                encKey = new byte[32];
                macKey = new byte[32];
                Buffer.BlockCopy(keys, 0, encKey, 0, 32);
                Buffer.BlockCopy(keys, 32, macKey, 0, 32);
                Array.Clear(keys, 0, keys.Length);
            }
        }

        private static byte[] RandomBytes(int count)
        {
            var bytes = new byte[count];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return bytes;
        }

        /// <summary>Compares in constant time, so the time taken does not reveal how many bytes matched.</summary>
        private static bool FixedTimeEquals(byte[] expected, byte[] data, int offset)
        {
            int diff = 0;
            for (int i = 0; i < expected.Length; i++) diff |= expected[i] ^ data[offset + i];
            return diff == 0;
        }

        private static void WriteInt32LittleEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static int ReadInt32LittleEndian(byte[] buffer, int offset)
        {
            return buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
        }
    }

    /// <summary>Thrown when the password is wrong (or the file was changed after it was encrypted).</summary>
    [Serializable]
    public sealed class WrongPasswordException : CryptographicException
    {
        public WrongPasswordException() : base("The password is incorrect, or the file has been altered.") { }
    }
}
