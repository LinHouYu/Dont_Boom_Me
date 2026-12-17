using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DontBoomMe.Server.Config;
using DontBoomMe.Server.Game;
using DontBoomMe.Server.Logging;
using DontBoomMe.Server.Protocol;

namespace DontBoomMe.Server.Network;

/// <summary>
/// 轻量级 UDP 局域网广播发现服务：
/// 1) 响应客户端广播的 DBM_DISCOVER_REQ 探测包；
/// 2) 定期向 255.255.255.255 广播服务端状态信标，供 Unity 安卓端自动发现。
/// </summary>
public sealed class LanDiscoveryService : BackgroundService
{
    private readonly ServerConfigService _configService;
    private readonly RoomManager _roomManager;
    private readonly BattleLogHub _logHub;

    public LanDiscoveryService(
        ServerConfigService configService,
        RoomManager roomManager,
        BattleLogHub logHub)
    {
        _configService = configService;
        _roomManager = roomManager;
        _logHub = logHub;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var port = _configService.Current.UdpDiscoveryPort;
        UdpClient? udpClient = null;

        try
        {
            udpClient = new UdpClient(AddressFamily.InterNetwork);
            udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udpClient.EnableBroadcast = true;
            udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, port));

            _logHub.Info("LAN", $"UDP 局域网发现服务已启动，监听端口 0.0.0.0:{port}");

            var receiveTask = ReceiveLoopAsync(udpClient, stoppingToken);
            var beaconTask = BeaconLoopAsync(udpClient, port, stoppingToken);
            await Task.WhenAll(receiveTask, beaconTask);
        }
        catch (OperationCanceledException)
        {
            // 正常退出
        }
        catch (Exception ex)
        {
            _logHub.Warn("LAN", $"UDP 局域网发现服务启动失败（端口 {port}）：{ex.Message}");
        }
        finally
        {
            udpClient?.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(UdpClient udpClient, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await udpClient.ReceiveAsync(ct);
                var text = Encoding.UTF8.GetString(result.Buffer);
                var req = JsonSerializer.Deserialize<LanDiscoveryRequest>(text, ProtocolJson.Options);
                if (req is null || !string.Equals(req.Magic, "DBM_DISCOVER_REQ", StringComparison.Ordinal))
                {
                    continue;
                }

                var payloadBytes = BuildDiscoveryPayloadBytes();
                await udpClient.SendAsync(payloadBytes, result.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 忽略格式错误的 UDP 包
            }
        }
    }

    private async Task BeaconLoopAsync(UdpClient udpClient, int port, CancellationToken ct)
    {
        var broadcastEndpoint = new IPEndPoint(IPAddress.Broadcast, port);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var payloadBytes = BuildDiscoveryPayloadBytes();
                await udpClient.SendAsync(payloadBytes, broadcastEndpoint, ct);
            }
            catch
            {
                // 部分无局域网或受限网络环境可能禁止全局广播，静默忽略
            }

            var intervalSec = Math.Clamp(_configService.Current.UdpBeaconIntervalSeconds, 1, 60);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private byte[] BuildDiscoveryPayloadBytes()
    {
        var cfg = _configService.Current;
        var primaryRoom = _roomManager.GetRoomSummaries().FirstOrDefault();
        var res = new LanDiscoveryResponse
        {
            Magic = "DBM_DISCOVER_RES",
            ProtocolVersion = 1,
            ServerName = cfg.ServerName,
            LanIps = LanNetworkHelper.GetLocalLanIpv4Addresses().ToList(),
            WsPort = cfg.HttpPort,
            OnlinePlayers = _roomManager.OnlinePlayerCount,
            MaxPlayers = cfg.MaxPlayers,
            ActiveRooms = _roomManager.ActiveRoomCount,
            MaxRooms = cfg.MaxRooms,
            PrimaryRoomName = primaryRoom?.RoomName ?? cfg.ServerName,
            PrimaryRoomPlayers = primaryRoom?.PlayerCount ?? _roomManager.OnlinePlayerCount,
            PrimaryRoomMaxPlayers = primaryRoom?.MaxPlayers ?? cfg.MaxPlayersPerRoom
        };

        var json = JsonSerializer.Serialize(res, ProtocolJson.Options);
        return Encoding.UTF8.GetBytes(json);
    }
}
