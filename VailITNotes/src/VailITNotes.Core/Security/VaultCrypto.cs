using System.Security.Cryptography;
using System.Text;

namespace VailITNotes.Core.Security;

/// <summary>
/// Low-level cryptography used by the vault.
///
/// Design:
///  * A random 256-bit data key (DEK) encrypts every note title, body and history version.
///  * The DEK is stored "wrapped" (encrypted) with a key-encryption key (KEK) that is derived
///    from the user's password with PBKDF2-HMAC-SHA256. Changing the password only re-wraps the DEK.
///  * All encryption is AES-256-GCM (authenticated), so tampering or a wrong password is detected.
///  * Each encrypted value is bound to its row with "associated data" (for example "note:{id}:body"),
///    so ciphertext cannot be swapped between notes without detection.
///
/// Blob layout: [12-byte nonce][16-byte tag][ciphertext].
/// </summary>
public static class VaultCrypto
{
    public const int KeySize = 32;
    public const int SaltSize = 16;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    /// <summary>OWASP (2023+) recommendation for PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 600_000;

    public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

    public static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        byte[] pwd = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(pwd, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwd);
        }
    }

    public static byte[] Seal(byte[] key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData)
    {
        byte[] blob = new byte[NonceSize + TagSize + plaintext.Length];
        Span<byte> nonce = blob.AsSpan(0, NonceSize);
        Span<byte> tag = blob.AsSpan(NonceSize, TagSize);
        Span<byte> cipher = blob.AsSpan(NonceSize + TagSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, cipher, tag, associatedData);
        return blob;
    }

    /// <exception cref="CryptographicException">Wrong key or the data was altered.</exception>
    public static byte[] Open(byte[] key, ReadOnlySpan<byte> blob, ReadOnlySpan<byte> associatedData)
    {
        if (blob.Length < NonceSize + TagSize)
            throw new CryptographicException("Encrypted value is too short.");
        ReadOnlySpan<byte> nonce = blob[..NonceSize];
        ReadOnlySpan<byte> tag = blob.Slice(NonceSize, TagSize);
        ReadOnlySpan<byte> cipher = blob[(NonceSize + TagSize)..];
        byte[] plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, associatedData);
        return plain;
    }
}

/// <summary>
/// The unlocked data key. Disposing it wipes the key from memory.
/// </summary>
public sealed class VaultKey : IDisposable
{
    private byte[]? _key;

    internal VaultKey(byte[] key) => _key = key;

    public bool IsDisposed => _key is null;

    private byte[] Key => _key ?? throw new InvalidOperationException("The vault is locked.");

    public byte[] EncryptString(string text, string context)
    {
        byte[] plain = Encoding.UTF8.GetBytes(text);
        try
        {
            return VaultCrypto.Seal(Key, plain, Encoding.UTF8.GetBytes(context));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public string DecryptString(byte[] blob, string context)
    {
        byte[] plain = VaultCrypto.Open(Key, blob, Encoding.UTF8.GetBytes(context));
        try
        {
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    internal byte[] WrapWith(byte[] kek) => VaultCrypto.Seal(kek, Key, NoteVaultContexts.DataKey);

    public void Dispose()
    {
        if (_key is not null)
        {
            CryptographicOperations.ZeroMemory(_key);
            _key = null;
        }
    }
}

internal static class NoteVaultContexts
{
    public static ReadOnlySpan<byte> DataKey => "VailITNotes:data-key:v1"u8;
}
