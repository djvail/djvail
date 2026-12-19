using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace VailITQuickDeploy.Core.Crypto;

/// <summary>
/// Password-based encryption for configuration files (.vqd) and commands (.vqc).
///
/// File layout - identical in the .NET 10 and .NET Framework 4.8 editions, so a file written by one
/// opens in the other:
/// <code>
///  [4]  "VQD1"                      magic / format version
///  [4]  PBKDF2 iteration count       Int32, little-endian
///  [16] salt                        random per file
///  [16] IV                          random per file
///  [n]  AES-256-CBC ciphertext      PKCS#7 padding
///  [32] HMAC-SHA256                 over every byte above (encrypt-then-MAC)
/// </code>
/// The password goes through PBKDF2-HMAC-SHA256 to give 64 bytes: 32 for AES, 32 for the HMAC.
/// (AES-GCM would be the modern choice, but .NET Framework 4.8 has no AesGcm class, and both editions
/// must read the same files.)
/// </summary>
public static class VaultCrypto
{
    public const int DefaultIterations = 210_000;
    public const int MinimumPasswordLength = 8;

    private static ReadOnlySpan<byte> Magic => "VQD1"u8;   // C# 11 UTF-8 string literal
    private const int SaltSize = 16, IvSize = 16, MacSize = 32;
    private const int HeaderSize = 4 + 4 + SaltSize + IvSize;

    public static bool LooksEncrypted(ReadOnlySpan<byte> data) => data.Length >= 4 && data[..4].SequenceEqual(Magic);

    public static byte[] EncryptString(string plainText, string password) =>
        Encrypt(Encoding.UTF8.GetBytes(plainText), password);

    public static string DecryptString(byte[] data, string password) =>
        Encoding.UTF8.GetString(Decrypt(data, password));

    public static byte[] Encrypt(byte[] plain, string password, int iterations = DefaultIterations)
    {
        ArgumentNullException.ThrowIfNull(plain);
        ValidatePassword(password);

        Span<byte> salt = stackalloc byte[SaltSize];
        RandomNumberGenerator.Fill(salt);
        var (encKey, macKey) = DeriveKeys(password, salt, iterations);
        try
        {
            using var aes = Aes.Create();
            aes.Key = encKey;
            byte[] iv = RandomNumberGenerator.GetBytes(IvSize);
            byte[] cipher = aes.EncryptCbc(plain, iv, PaddingMode.PKCS7);   // one-shot API (.NET 6+)

            var output = new byte[HeaderSize + cipher.Length + MacSize];
            Magic.CopyTo(output);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(4), iterations);
            salt.CopyTo(output.AsSpan(8));
            iv.CopyTo(output.AsSpan(8 + SaltSize));
            cipher.CopyTo(output.AsSpan(HeaderSize));
            int macOffset = HeaderSize + cipher.Length;
            HMACSHA256.HashData(macKey, output.AsSpan(0, macOffset), output.AsSpan(macOffset));
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
            CryptographicOperations.ZeroMemory(macKey);
        }
    }

    public static byte[] Decrypt(byte[] data, string password)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrEmpty(password)) throw new WrongPasswordException();
        if (data.Length < HeaderSize + 16 + MacSize || !LooksEncrypted(data))
            throw new InvalidDataException("This is not a VailITQuickDeploy encrypted file.");

        int iterations = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (iterations is < 10_000 or > 10_000_000)
            throw new InvalidDataException("The encrypted file header is damaged.");

        var salt = data.AsSpan(8, SaltSize);
        var iv = data.AsSpan(8 + SaltSize, IvSize);
        int macOffset = data.Length - MacSize;
        var (encKey, macKey) = DeriveKeys(password, salt, iterations);
        try
        {
            Span<byte> expected = stackalloc byte[MacSize];
            HMACSHA256.HashData(macKey, data.AsSpan(0, macOffset), expected);
            if (!CryptographicOperations.FixedTimeEquals(expected, data.AsSpan(macOffset)))
                throw new WrongPasswordException();

            using var aes = Aes.Create();
            aes.Key = encKey;
            return aes.DecryptCbc(data.AsSpan(HeaderSize, macOffset - HeaderSize), iv, PaddingMode.PKCS7);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
            CryptographicOperations.ZeroMemory(macKey);
        }
    }

    public static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
            throw new ArgumentException($"The password must be at least {MinimumPasswordLength} characters.", nameof(password));
    }

    private static (byte[] EncKey, byte[] MacKey) DeriveKeys(string password, ReadOnlySpan<byte> salt, int iterations)
    {
        byte[] keys = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 64);
        var result = (keys[..32], keys[32..]);
        CryptographicOperations.ZeroMemory(keys);
        return result;
    }
}

/// <summary>Thrown when the password is wrong (or the file was changed after it was encrypted).</summary>
public sealed class WrongPasswordException()
    : CryptographicException("The password is incorrect, or the file has been altered.");
