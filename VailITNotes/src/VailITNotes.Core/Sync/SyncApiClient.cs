using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace VailITNotes.Core.Sync;

/// <summary>The server's certificate is not trusted by Windows and not the one this PC pinned.</summary>
public sealed class UntrustedCertificateException(string sha256Hex, string subject, bool pinMismatch)
    : Exception(pinMismatch
        ? "The sync service's certificate has changed since this PC last connected."
        : "The sync service uses a certificate this PC does not trust yet.")
{
    public string Sha256Hex { get; } = sha256Hex;
    public string Subject { get; } = subject;
    /// <summary>True if this PC had pinned a different certificate (possible interception).</summary>
    public bool PinMismatch { get; } = pinMismatch;
}

/// <summary>The service said no (wrong passphrase, bad setup code, revoked PC, ...).</summary>
public sealed class SyncServiceException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Another PC changed the note first. <see cref="Current"/> is the service's version.</summary>
public sealed class SyncConflictException(RemoteNote current) : Exception("The note was changed on another PC.")
{
    public RemoteNote Current { get; } = current;
}

/// <summary>
/// Talks to VailITNotes Sync Service over HTTPS. A certificate that Windows trusts is accepted;
/// otherwise only the certificate whose SHA-256 fingerprint was pinned (self-signed LAN setup).
/// </summary>
public sealed class SyncApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string? _pin;
    private X509Certificate2? _lastCertificate;
    private bool _lastWasPinMismatch;

    public const int DefaultPort = 5443;

    public Uri BaseAddress { get; }

    public SyncApiClient(Uri baseAddress, string? pinnedSha256, string? deviceToken = null)
    {
        BaseAddress = baseAddress;
        _pin = pinnedSha256;
        var handler = new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = Validate },
        };
        _http = new HttpClient(handler) { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VailITNotes", "1"));
        if (deviceToken is not null)
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", deviceToken);
    }

    /// <summary>Normalises what the user typed ("server", "server:5443", "https://...") to a base address.</summary>
    public static Uri ParseAddress(string text)
    {
        text = text.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        var b = new UriBuilder(text);
        if (b.Scheme != Uri.UriSchemeHttps)
            throw new FormatException("The sync service address must use https://.");
        // No port typed: use the service's default port rather than 443.
        string authority = text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/')[0];
        bool hasPort = authority.StartsWith('[') ? authority.Contains("]:", StringComparison.Ordinal) : authority.Contains(':');
        if (!hasPort)
            b.Port = DefaultPort;
        b.Path = "/";
        return b.Uri;
    }

    private bool Validate(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
    {
        if (cert is null)
            return false;
        _lastCertificate = new X509Certificate2(cert);
        string hash = _lastCertificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
        if (_pin is not null)
        {
            // A pinned certificate must match exactly, even if Windows would trust another one.
            _lastWasPinMismatch = !string.Equals(hash, _pin, StringComparison.OrdinalIgnoreCase);
            return !_lastWasPinMismatch;
        }
        _lastWasPinMismatch = false;
        return errors == SslPolicyErrors.None;
    }

    private async Task<T> Send<T>(Func<Task<HttpResponseMessage>> request, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await request();
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Security.Authentication.AuthenticationException && _lastCertificate is not null)
        {
            throw new UntrustedCertificateException(
                _lastCertificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256),
                _lastCertificate.Subject, _lastWasPinMismatch);
        }

        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.Conflict)
            {
                var current = await resp.Content.ReadFromJsonAsync<RemoteNote>(SyncJson.Options, ct);
                throw new SyncConflictException(current!);
            }
            if (!resp.IsSuccessStatusCode)
            {
                string message = resp.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "This PC is not (or no longer) allowed to use the sync service.",
                    HttpStatusCode.TooManyRequests => "Too many attempts. Wait a minute and try again.",
                    _ => $"The sync service returned {(int)resp.StatusCode} {resp.ReasonPhrase}.",
                };
                try
                {
                    if (await resp.Content.ReadFromJsonAsync<ErrorResponse>(SyncJson.Options, ct) is { Error: { Length: > 0 } e })
                        message = e;
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException)
                {
                }
                throw new SyncServiceException(resp.StatusCode, message);
            }
            if (typeof(T) == typeof(bool))
                return (T)(object)true;
            return (await resp.Content.ReadFromJsonAsync<T>(SyncJson.Options, ct))!;
        }
    }

    public Task<ServerInfo> GetInfoAsync(CancellationToken ct = default) =>
        Send<ServerInfo>(() => _http.GetAsync("api/v1/info", ct), ct);

    public Task<JoinResponse> SetupAsync(SetupRequest req, CancellationToken ct = default) =>
        Send<JoinResponse>(() => _http.PostAsJsonAsync("api/v1/setup", req, SyncJson.Options, ct), ct);

    public Task<JoinParams> GetJoinParamsAsync(CancellationToken ct = default) =>
        Send<JoinParams>(() => _http.GetAsync("api/v1/join-params", ct), ct);

    public Task<JoinResponse> JoinAsync(JoinRequest req, CancellationToken ct = default) =>
        Send<JoinResponse>(() => _http.PostAsJsonAsync("api/v1/devices", req, SyncJson.Options, ct), ct);

    public Task<ChangesResponse> GetChangesAsync(long since, CancellationToken ct = default) =>
        Send<ChangesResponse>(() => _http.GetAsync($"api/v1/changes?since={since}", ct), ct);

    /// <exception cref="SyncConflictException">The note changed on the service since <paramref name="baseRevision"/>.</exception>
    public Task<PutNoteResponse> PutNoteAsync(Guid id, long baseRevision, string data, CancellationToken ct = default) =>
        Send<PutNoteResponse>(() => _http.PutAsJsonAsync($"api/v1/notes/{id}", new PutNoteRequest(baseRevision, data), SyncJson.Options, ct), ct);

    /// <exception cref="SyncConflictException">The note changed on the service since <paramref name="baseRevision"/>.</exception>
    public async Task DeleteNoteAsync(Guid id, long baseRevision, CancellationToken ct = default)
    {
        try
        {
            await Send<bool>(() => _http.DeleteAsync($"api/v1/notes/{id}?baseRevision={baseRevision}", ct), ct);
        }
        catch (SyncServiceException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            // Already gone.
        }
    }

    public Task<List<RevisionInfo>> GetRevisionsAsync(Guid id, CancellationToken ct = default) =>
        Send<List<RevisionInfo>>(() => _http.GetAsync($"api/v1/notes/{id}/revisions", ct), ct);

    public Task<RemoteNote> GetRevisionAsync(Guid id, long revision, CancellationToken ct = default) =>
        Send<RemoteNote>(() => _http.GetAsync($"api/v1/notes/{id}/revisions/{revision}", ct), ct);

    public Task<List<DeviceInfo>> GetDevicesAsync(CancellationToken ct = default) =>
        Send<List<DeviceInfo>>(() => _http.GetAsync("api/v1/devices", ct), ct);

    public Task RevokeDeviceAsync(string deviceId, CancellationToken ct = default) =>
        Send<bool>(() => _http.DeleteAsync($"api/v1/devices/{Uri.EscapeDataString(deviceId)}", ct), ct);

    /// <summary>
    /// Listens for change notices until cancelled, reconnecting after network drops.
    /// <paramref name="onNotice"/> runs on a background thread.
    /// </summary>
    public async Task ListenAsync(string deviceToken, Action<ChangeNotice> onNotice, Action<bool> onConnectedChanged, CancellationToken ct)
    {
        var wsUri = new UriBuilder(BaseAddress) { Scheme = "wss", Path = "/api/v1/ws" }.Uri;
        TimeSpan delay = TimeSpan.FromSeconds(2);
        byte[] buffer = new byte[4096];
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.RemoteCertificateValidationCallback = Validate;
            ws.Options.SetRequestHeader("Authorization", "Bearer " + deviceToken);
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            try
            {
                await ws.ConnectAsync(wsUri, ct);
                onConnectedChanged(true);
                delay = TimeSpan.FromSeconds(2);
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(buffer, ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                            break;
                        sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    }
                    while (!result.EndOfMessage && sb.Length < 65536);
                    if (result.MessageType == WebSocketMessageType.Close)
                        break;
                    ChangeNotice? notice = null;
                    try
                    {
                        notice = JsonSerializer.Deserialize<ChangeNotice>(sb.ToString(), SyncJson.Options);
                    }
                    catch (JsonException)
                    {
                    }
                    if (notice is not null)
                        onNotice(notice);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException
                                           or System.Security.Authentication.AuthenticationException)
            {
                // Service unreachable or restarting: retry below.
            }
            onConnectedChanged(false);
            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _lastCertificate?.Dispose();
    }
}
