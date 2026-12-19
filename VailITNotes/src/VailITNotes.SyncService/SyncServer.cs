using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Json;
using VailITNotes.Core.Sync;

namespace VailITNotes.SyncService;

/// <summary>Builds the web host: HTTPS, the JSON API, WebSocket notices and rate limits.</summary>
public static class SyncServer
{
    public const string ServiceName = "VailITNotesSync";
    public const string Version = "1.0.0";

    /// <param name="configure">Changes to the settings (used by tests).</param>
    /// <param name="listenOn">Listen on this address only (used by tests; port 0 = any free port).</param>
    public static WebApplication Build(string[] args, Action<SyncServiceOptions>? configure = null, IPAddress? listenOn = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Services.AddWindowsService(o => o.ServiceName = ServiceName);

        SyncServiceOptions options = builder.Configuration.GetSection("Sync").Get<SyncServiceOptions>() ?? new SyncServiceOptions();
        configure?.Invoke(options);
        var store = new SyncStore(options.DatabasePath);
        X509Certificate2 certificate = CertificateManager.LoadOrCreate(options);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(certificate);
        builder.Services.AddSingleton<ChangeHub>();
        builder.Services.AddHostedService<MaintenanceService>();
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = SyncJson.Options.PropertyNamingPolicy);

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = (long)options.MaxNoteKB * 1024 * 2 + 65536;
            void Https(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions lo) => lo.UseHttps(certificate);
            if (listenOn is not null)
                k.Listen(listenOn, options.Port, Https);
            else if (options.ListenAddress is "*" or "" or "0.0.0.0" or "::")
                k.ListenAnyIP(options.Port, Https);
            else
                k.Listen(IPAddress.Parse(options.ListenAddress), options.Port, Https);
        });

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Guessing the sync passphrase or setup code: a few tries per minute per address.
            o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ClientAddress(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, options.AuthAttemptsPerMinute),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
            // Everything else: generous, but stops a runaway or hostile client.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetTokenBucketLimiter(ClientAddress(ctx), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 300,
                    TokensPerPeriod = 100,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                    QueueLimit = 0,
                }));
        });

        WebApplication app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        app.UseRateLimiter();
        MapApi(app, store, options);

        ILogger log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("VailITNotes.Sync");
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            (int notes, int devices) = store.Counts();
            log.LogInformation("VailITNotes Sync Service {Version} listening on {Urls}", Version, string.Join(", ", app.Urls));
            log.LogInformation("Certificate fingerprint (SHA-256): {Fingerprint}", CertificateManager.Fingerprint(certificate));
            if (store.GetOrCreateSetupCode() is { } code)
                log.LogWarning("Not set up yet. In VailITNotes choose Tools > Sync > Create, and enter setup code {Code}", code);
            else
                log.LogInformation("{Notes} notes, {Devices} PCs connected to this sync service", notes, devices);
        });
        return app;
    }

    private static string ClientAddress(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static IResult Error(int status, string message) => Results.Json(new ErrorResponse(message), statusCode: status);

    private static DeviceRecord? Authenticate(HttpContext ctx, SyncStore store)
    {
        string? header = ctx.Request.Headers.Authorization;
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;
        return store.Authenticate(header[7..].Trim());
    }

    private static void MapApi(WebApplication app, SyncStore store, SyncServiceOptions options)
    {
        ChangeHub hub = app.Services.GetRequiredService<ChangeHub>();
        RouteGroupBuilder api = app.MapGroup("/api/v1");

        // ---------------------------------------------------------------- no sign-in needed

        api.MapGet("/info", () => new ServerInfo("VailITNotes Sync", Version, store.ServerId, store.IsInitialized, 1));

        api.MapPost("/setup", (SetupRequest req) =>
        {
            if (store.IsInitialized)
                return Error(409, "This sync service is already set up. Choose \"Join\" and use the sync passphrase.");
            if (req.KdfIterations < 100_000 || !IsBase64(req.KdfSalt, 16) || !IsBase64(req.AuthHash, 32) || !IsBase64(req.WrappedSyncKey, 60))
                return Error(400, "The setup request is not valid.");
            if (store.Initialize(req) is not { } joined)
                return Error(403, "The setup code is not right. Run \"VailITNotes.SyncService.exe setup-code\" on the server to see it.");
            app.Logger.LogInformation("Sync service set up by {Device}", joined.Device.Name);
            return Results.Ok(new JoinResponse(joined.Device.Id, joined.Token, store.WrappedSyncKey, store.ServerId));
        }).RequireRateLimiting("auth");

        api.MapGet("/join-params", () =>
            store.GetJoinParams() is { } p ? Results.Ok(p) : Error(404, "This sync service has not been set up yet."))
            .RequireRateLimiting("auth");

        api.MapPost("/devices", (JoinRequest req) =>
        {
            if (!store.IsInitialized)
                return Error(404, "This sync service has not been set up yet.");
            if (!store.VerifyAuthSecret(req.AuthSecret))
            {
                app.Logger.LogWarning("Rejected a PC with the wrong sync passphrase ({Device})", req.DeviceName);
                return Error(403, "The sync passphrase is not right.");
            }
            (DeviceRecord device, string token) = store.AddDevice(req.DeviceName);
            app.Logger.LogInformation("{Device} joined the sync service", device.Name);
            return Results.Ok(new JoinResponse(device.Id, token, store.WrappedSyncKey, store.ServerId));
        }).RequireRateLimiting("auth");

        // ---------------------------------------------------------------- signed-in PCs only

        RouteGroupBuilder authed = api.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            DeviceRecord? device = Authenticate(ctx.HttpContext, store);
            if (device is null)
                return Error(401, "This PC is not (or no longer) allowed to use the sync service.");
            ctx.HttpContext.Items["device"] = device;
            return await next(ctx);
        });
        static DeviceRecord Me(HttpContext ctx) => (DeviceRecord)ctx.Items["device"]!;

        authed.MapGet("/changes", (long since) => store.GetChanges(Math.Max(0, since)));

        authed.MapPut("/notes/{id:guid}", (Guid id, PutNoteRequest req, HttpContext ctx) =>
        {
            if (string.IsNullOrEmpty(req.Data) || req.Data.Length > options.MaxNoteKB * 1024L * 4 / 3 + 64)
                return Error(413, $"The note is larger than the service allows ({options.MaxNoteKB} KB).");
            if (!IsBase64(req.Data, 28))
                return Error(400, "The note data is not valid.");
            DeviceRecord me = Me(ctx);
            WriteResult result = store.Put(id, req.BaseRevision, req.Data, me, options.RevisionsToKeep);
            if (result.Conflict is not null)
                return Results.Conflict(result.Conflict);
            hub.Broadcast(new ChangeNotice("changed", result.Revision!.Value, me.Id));
            return Results.Ok(new PutNoteResponse(result.Revision.Value));
        });

        authed.MapDelete("/notes/{id:guid}", (Guid id, long baseRevision, HttpContext ctx) =>
        {
            DeviceRecord me = Me(ctx);
            WriteResult result = store.Put(id, baseRevision, null, me, options.RevisionsToKeep);
            if (result.NotFound)
                return Error(404, "The note is not on the sync service.");
            if (result.Conflict is not null)
                return Results.Conflict(result.Conflict);
            hub.Broadcast(new ChangeNotice("changed", result.Revision!.Value, me.Id));
            return Results.Ok(new PutNoteResponse(result.Revision.Value));
        });

        authed.MapGet("/notes/{id:guid}/revisions", (Guid id) => store.GetRevisions(id));

        authed.MapGet("/notes/{id:guid}/revisions/{revision:long}", (Guid id, long revision) =>
            store.GetRevision(id, revision) is { } r ? Results.Ok(r) : Error(404, "That version is no longer kept."));

        authed.MapGet("/devices", (HttpContext ctx) => store.ListDevices(Me(ctx).Id));

        authed.MapDelete("/devices/{deviceId}", (string deviceId, HttpContext ctx) =>
        {
            if (!store.RevokeDevice(deviceId))
                return Error(404, "No such PC.");
            hub.Disconnect(deviceId);
            app.Logger.LogInformation("{Device} removed PC {Removed} from the sync service", Me(ctx).Name, deviceId);
            return Results.Ok();
        });

        // Live change notices. (Signs in by itself: endpoint filters do not run for WebSockets.)
        api.Map("/ws", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }
            DeviceRecord? device = Authenticate(ctx, store);
            if (device is null)
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await hub.RunAsync(socket, device, ctx.RequestAborted);
        });
    }

    private static bool IsBase64(string? s, int minBytes)
    {
        if (string.IsNullOrEmpty(s))
            return false;
        Span<byte> buffer = s.Length <= 4096 ? stackalloc byte[s.Length] : new byte[s.Length];
        return Convert.TryFromBase64String(s, buffer, out int written) && written >= minBytes;
    }
}

/// <summary>Once a day, forgets notes that were deleted long ago.</summary>
public sealed class MaintenanceService(SyncStore store, SyncServiceOptions options, ILogger<MaintenanceService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int purged = store.PurgeDeleted(options.DeletedRetentionDays);
                if (purged > 0)
                    log.LogInformation("Removed {Count} notes deleted more than {Days} days ago", purged, options.DeletedRetentionDays);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Daily clean-up failed");
            }
            try
            {
                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
