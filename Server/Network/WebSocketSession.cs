using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DontBoomMe.Server.Protocol;

namespace DontBoomMe.Server.Network;

/// <summary>
/// 单个 WebSocket 连接的线程安全发送与会话元数据封装。
/// </summary>
public sealed class WebSocketSession
{
    private readonly WebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public string ConnectionId { get; } = Guid.NewGuid().ToString("N")[..10];
    public string? PlayerId { get; set; }
    public string RemoteIp { get; }
    public bool IsOpen => _socket.State == WebSocketState.Open;

    public WebSocketSession(WebSocket socket, string remoteIp)
    {
        _socket = socket;
        RemoteIp = remoteIp;
    }

    public async Task SendAsync<TPayload>(string type, TPayload payload, long seq = 0, CancellationToken ct = default)
    {
        if (!IsOpen)
        {
            return;
        }

        var packet = new OutgoingPacket<TPayload>
        {
            Type = type,
            Seq = seq,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Payload = payload
        };

        var json = JsonSerializer.Serialize(packet, ProtocolJson.Options);
        var bytes = Encoding.UTF8.GetBytes(json);

        await _sendLock.WaitAsync(ct);
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
            }
        }
        catch
        {
            // 发送异常交由读循环自然清理连接
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task CloseAsync(string reason, CancellationToken ct = default)
    {
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, ct);
            }
            catch
            {
                // 忽略已断开连接的关闭异常
            }
        }
    }
}
