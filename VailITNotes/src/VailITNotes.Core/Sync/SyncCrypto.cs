using VailITNotes.Core.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VailITNotes.Core.Security;

namespace VailITNotes.Core.Sync;

/// <summary>The decrypted content of a synced note.</summary>
public sealed record SyncNotePayload(string Title, string Body, DateTime CreatedUtc)
{
    /// <summary>Tags and flags. Null from VailITNotes 1.1, which did not have them.</summary>
    public NoteProps? Props { get; init; }
}

/// <summary>
/// End-to-end encryption for sync. The service never sees the sync passphrase or the sync key.
///
///   sync passphrase ──PBKDF2-SHA256 (600,000 rounds, salt from the service)──▶ 64 bytes
///        first 32 bytes: key-encryption key  → unwraps the random 256-bit sync key
///        last 32 bytes:  auth secret         → proves to the service that a PC may join
///                                               (the service stores only its SHA-256)
///   sync key ──AES-256-GCM──▶ each note's title, text and created time, as one encrypted value
/// </summary>
public static class SyncCrypto
{
    private static ReadOnlySpan<byte> SyncKeyContext => "VailITNotes:sync-key:v1"u8;

    public static (byte[] Kek, byte[] AuthSecret) DeriveKeys(string passphrase, byte[] salt, int iterations)
    {
        byte[] pwd = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            byte[] both = Rfc2898DeriveBytes.Pbkdf2(pwd, salt, iterations, HashAlgorithmName.SHA256, 64);
            byte[] kek = both[..32];
            byte[] auth = both[32..];
            CryptographicOperations.ZeroMemory(both);
            return (kek, auth);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwd);
        }
    }

    public static byte[] AuthHash(byte[] authSecret) => SHA256.HashData(authSecret);

    public static byte[] WrapSyncKey(byte[] kek, byte[] syncKey) => VaultCrypto.Seal(kek, syncKey, SyncKeyContext);

    /// <exception cref="CryptographicException">Wrong passphrase.</exception>
    public static byte[] UnwrapSyncKey(byte[] kek, byte[] wrapped) => VaultCrypto.Open(kek, wrapped, SyncKeyContext);

    private static byte[] NoteContext(Guid id) => Encoding.UTF8.GetBytes($"VailITNotes:sync-note:v1:{id:N}");

    public static string EncryptNote(byte[] syncKey, Guid id, SyncNotePayload payload)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, SyncJson.Options);
        try
        {
            return Convert.ToBase64String(VaultCrypto.Seal(syncKey, json, NoteContext(id)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <exception cref="CryptographicException">Not encrypted with this sync key, or altered.</exception>
    public static SyncNotePayload DecryptNote(byte[] syncKey, Guid id, string data)
    {
        byte[] json = VaultCrypto.Open(syncKey, Convert.FromBase64String(data), NoteContext(id));
        try
        {
            return JsonSerializer.Deserialize<SyncNotePayload>(json, SyncJson.Options)
                ?? throw new CryptographicException("Empty note.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>A short code shown by the service when it is first started (no look-alike characters).</summary>
    public static string NewSetupCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> code = stackalloc char[9];
        for (int i = 0; i < code.Length; i++)
            code[i] = i == 4 ? '-' : alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return new string(code);
    }

    /// <summary>"AB:CD:..." form of a certificate's SHA-256 hash, as both sides display it.</summary>
    public static string FormatFingerprint(string hexSha256) =>
        string.Join(":", Enumerable.Range(0, hexSha256.Length / 2).Select(i => hexSha256.Substring(i * 2, 2))).ToUpperInvariant();
}
