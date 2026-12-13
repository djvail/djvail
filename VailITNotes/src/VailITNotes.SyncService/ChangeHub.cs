using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using VailITNotes.Core.Sync;

namespace VailITNotes.SyncService;

/// <summary>
/// The open WebSocket connections from PCs. Each change is announced to all of them
/// (just "something changed, up to number N"; never any note data).
/// </summary>
public sealed class ChangeHub(ILogger<ChangeHub> log)
{
    private sealed record Connection(WebSocket Socket, string DeviceId, SemaphoreSlim SendLock);

    private readonly ConcurrentDictionary<Guid, Connection> _connections = new();

    public int Count => _connections.Count;

    /// <summary>Keeps a PC's connection open until it closes (or the service stops).</summary>
    public async Task RunAsync(WebSocket socket, DeviceRecord device, CancellationToken stopping)
    {
        var id = Guid.NewGuid();
        _connections[id] = new Connection(socket, device.Id, new SemaphoreSlim(1, 1));
        log.LogInformation("{Device} connected for live updates ({Count} connected)", device.Name, _connections.Count);
        byte[] buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open && !stopping.IsCancellationRequested)
            {
                WebSocketReceiveResult r = await socket.ReceiveAsync(buffer, stopping);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    break;
                }
                // PCs do not send anything else; ignore it.
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
        }
        finally
        {
            _connections.TryRemove(id, out _);
            log.LogInformation("{Device} disconnected ({Count} connected)", device.Name, _connections.Count);
        }
    }

    public void Broadcast(ChangeNotice notice)
    {
        byte[] message = JsonSerializer.SerializeToUtf8Bytes(notice, SyncJson.Options);
        foreach ((Guid id, Connection c) in _connections)
            _ = SendAsync(id, c, message);
    }

    private async Task SendAsync(Guid id, Connection c, byte[] message)
    {
        await c.SendLock.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await c.Socket.SendAsync(message, WebSocketMessageType.Text, true, timeout.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException)
        {
            _connections.TryRemove(id, out _);
            c.Socket.Abort();
        }
        finally
        {
            c.SendLock.Release();
        }
    }

    /// <summary>Drops the live connections of a PC that was removed.</summary>
    public void Disconnect(string deviceId)
    {
        foreach ((Guid id, Connection c) in _connections)
            if (c.DeviceId == deviceId && _connections.TryRemove(id, out _))
                c.Socket.Abort();
    }
}
