using System.Text.Json;
using System.Text.Json.Serialization;

namespace VailITNotes.Core.Sync;

// The JSON messages between VailITNotes and VailITNotes Sync Service (API version 1).
// "Data" fields are base64 AES-256-GCM ciphertext that only the PCs can decrypt.

public sealed record ServerInfo(string Name, string Version, string ServerId, bool Initialized, int ApiVersion);

/// <summary>Sent by the first PC to create the sync space. Needs the setup code the service shows.</summary>
public sealed record SetupRequest(string SetupCode, string KdfSalt, int KdfIterations, string AuthHash, string WrappedSyncKey, string DeviceName);

public sealed record JoinParams(string KdfSalt, int KdfIterations);

/// <summary>Sent by another PC to join, proving it knows the sync passphrase.</summary>
public sealed record JoinRequest(string AuthSecret, string DeviceName);

public sealed record JoinResponse(string DeviceId, string DeviceToken, string WrappedSyncKey, string ServerId);

public sealed record RemoteNote(Guid Id, long Revision, string? Data, bool Deleted, DateTime UpdatedUtc, string DeviceId, string DeviceName);

public sealed record ChangesResponse(long Latest, IReadOnlyList<RemoteNote> Notes, bool HasMore);

public sealed record PutNoteRequest(long BaseRevision, string Data);

public sealed record PutNoteResponse(long Revision);

public sealed record RevisionInfo(long Revision, DateTime CreatedUtc, bool Deleted, string DeviceName);

public sealed record DeviceInfo(string Id, string Name, DateTime CreatedUtc, DateTime? LastSeenUtc, bool IsThisDevice);

/// <summary>Pushed over the WebSocket whenever any note changes.</summary>
public sealed record ChangeNotice(string Type, long Latest, string DeviceId);

public sealed record ErrorResponse(string Error);

public static class SyncJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}
