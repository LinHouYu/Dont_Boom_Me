using System.Collections.Concurrent;
using System.Text.Json;
using DontBoomMe.Server.Config;
using DontBoomMe.Server.Logging;
using DontBoomMe.Server.Network;
using DontBoomMe.Server.Protocol;

namespace DontBoomMe.Server.Game;

public sealed class PlayerRecord
{
    public string PlayerId { get; init; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public string ReconnectToken { get; init; } = string.Empty;
    public string? RoomId { get; set; }
    public WebSocketSession? Session { get; set; }
}

/// <summary>
/// 全局房间与玩家会话管理器，负责 WebSocket 消息分发、重连恢复与管理员操作。
/// </summary>
public sealed class RoomManager
{
    private readonly ConcurrentDictionary<string, PlayerRecord> _playersById = new();
    private readonly ConcurrentDictionary<string, string> _playerIdByToken = new();
    private readonly ConcurrentDictionary<string, GameRoom> _rooms = new();
    private readonly ServerConfigService _configService;
    private readonly BattleLogHub _logHub;
    private int _roomSeq = 1000;

    public RoomManager(ServerConfigService configService, BattleLogHub logHub)
    {
        _configService = configService;
        _logHub = logHub;
    }

    public int OnlinePlayerCount => _playersById.Values.Count(p => p.Session is { IsOpen: true });
    public int ActiveRoomCount => _rooms.Count;

    public IReadOnlyList<RoomSummaryDto> GetRoomSummaries()
    {
        return _rooms.Values.Select(r => r.GetSummary()).OrderBy(r => r.RoomId).ToList();
    }

    public object GetAdminOverview()
    {
        var cfg = _configService.Current;
        return new
        {
            serverName = cfg.ServerName,
            httpPort = cfg.HttpPort,
            udpDiscoveryPort = cfg.UdpDiscoveryPort,
            lanIps = LanNetworkHelper.GetLocalLanIpv4Addresses(),
            onlinePlayers = OnlinePlayerCount,
            maxPlayers = cfg.MaxPlayers,
            activeRooms = ActiveRoomCount,
            maxRooms = cfg.MaxRooms,
            rooms = _rooms.Values.Select(r => new
            {
                summary = r.GetSummary(),
                snapshot = r.BuildSnapshotFor(string.Empty)
            }).ToList(),
            players = _playersById.Values.Select(p => new
            {
                playerId = p.PlayerId,
                nickname = p.Nickname,
                roomId = p.RoomId ?? string.Empty,
                isConnected = p.Session is { IsOpen: true },
                remoteIp = p.Session?.RemoteIp ?? string.Empty
            }).ToList()
        };
    }

    public async Task HandleMessageAsync(WebSocketSession session, string rawJson)
    {
        PacketEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<PacketEnvelope>(rawJson, ProtocolJson.Options);
        }
        catch
        {
            await SendErrorAsync(session, "INVALID_JSON", "消息 JSON 格式无效");
            return;
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Type))
        {
            await SendErrorAsync(session, "INVALID_JSON", "缺少消息类型字段 type");
            return;
        }

        if (envelope.Type == "c2s_ping")
        {
            await session.SendAsync("s2c_pong", new { serverTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, envelope.Seq);
            return;
        }

        if (envelope.Type == "c2s_hello")
        {
            await HandleHelloAsync(session, envelope);
            return;
        }

        if (string.IsNullOrEmpty(session.PlayerId) || !_playersById.TryGetValue(session.PlayerId, out var player))
        {
            await SendErrorAsync(session, "NOT_AUTHENTICATED", "请先发送 c2s_hello 完成握手", envelope.Seq);
            return;
        }

        switch (envelope.Type)
        {
            case "c2s_list_rooms":
                await session.SendAsync("s2c_room_list", new { rooms = GetRoomSummaries() }, envelope.Seq);
                break;

            case "c2s_create_room":
                await HandleCreateRoomAsync(player, session, envelope);
                break;

            case "c2s_join_room":
                await HandleJoinRoomAsync(player, session, envelope);
                break;

            case "c2s_quick_join":
                await HandleQuickJoinAsync(player, session, envelope);
                break;

            case "c2s_leave_room":
                await LeaveCurrentRoomAsync(player, isKick: false);
                await session.SendAsync("s2c_room_list", new { rooms = GetRoomSummaries() }, envelope.Seq);
                break;

            case "c2s_set_ready":
                await HandleSetReadyAsync(player, session, envelope);
                break;

            case "c2s_start_game":
                await HandleStartGameAsync(player, session, envelope);
                break;

            case "c2s_play_card":
                await HandlePlayCardAsync(player, session, envelope);
                break;

            case "c2s_draw_card":
                await HandleDrawCardAsync(player, session, envelope);
                break;

            case "c2s_defuse_insert":
                await HandleDefuseInsertAsync(player, session, envelope);
                break;

            case "c2s_prophecy_reorder":
                await HandleProphecyReorderAsync(player, session, envelope);
                break;

            case "c2s_demand_give":
                await HandleDemandGiveAsync(player, session, envelope);
                break;

            default:
                await SendErrorAsync(session, "UNKNOWN_TYPE", $"未知消息类型：{envelope.Type}", envelope.Seq);
                break;
        }
    }

    public async Task OnSessionDisconnectedAsync(WebSocketSession session)
    {
        if (string.IsNullOrEmpty(session.PlayerId) || !_playersById.TryGetValue(session.PlayerId, out var player))
        {
            return;
        }

        if (player.Session?.ConnectionId != session.ConnectionId)
        {
            return;
        }

        player.Session = null;
        _logHub.Info("Net", $"{player.Nickname} ({player.PlayerId}) 已断开连接，保留重连令牌");

        if (!string.IsNullOrEmpty(player.RoomId) && _rooms.TryGetValue(player.RoomId, out var room))
        {
            room.SetPlayerConnectionState(player.PlayerId, false);
            await BroadcastRoomStateAsync(room);
        }
    }

    public async Task<bool> KickPlayerAsync(string playerId, string reason)
    {
        if (!_playersById.TryGetValue(playerId, out var player))
        {
            return false;
        }

        var session = player.Session;
        await LeaveCurrentRoomAsync(player, isKick: true);

        if (session is not null)
        {
            await session.SendAsync("s2c_kicked", new { reason });
            await session.CloseAsync(reason);
        }

        _playersById.TryRemove(playerId, out _);
        _playerIdByToken.TryRemove(player.ReconnectToken, out _);
        _logHub.Warn("Admin", $"管理员踢出玩家 {player.Nickname} ({playerId})：{reason}");
        return true;
    }

    public async Task<bool> DisbandRoomAsync(string roomId, string reason)
    {
        if (!_rooms.TryRemove(roomId, out var room))
        {
            return false;
        }

        foreach (var pid in room.GetAllPlayerIds())
        {
            if (_playersById.TryGetValue(pid, out var p))
            {
                p.RoomId = null;
                if (p.Session is { IsOpen: true })
                {
                    await p.Session.SendAsync("s2c_kicked", new { reason });
                    await p.Session.SendAsync("s2c_room_list", new { rooms = GetRoomSummaries() });
                }
            }
        }

        _logHub.Warn("Admin", $"管理员解散房间 {roomId}：{reason}");
        return true;
    }

    public async Task TickTimeoutsAsync()
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var cfg = _configService.Current;

        foreach (var room in _rooms.Values)
        {
            var timeoutResult = room.CheckTimeout(nowMs, cfg);
            if (timeoutResult is not null)
            {
                await DispatchRoomResultAsync(room, timeoutResult);
                continue;
            }

            var botResult = room.TickBotAction(nowMs, cfg);
            if (botResult is not null && botResult.Success)
            {
                await DispatchRoomResultAsync(room, botResult);
            }
        }
    }

    private async Task HandleHelloAsync(WebSocketSession session, PacketEnvelope envelope)
    {
        var payload = DeserializePayload<HelloPayload>(envelope.Payload) ?? new HelloPayload();
        var nickname = string.IsNullOrWhiteSpace(payload.Nickname)
            ? $"玩家{Random.Shared.Next(100, 999)}"
            : payload.Nickname.Trim();

        PlayerRecord? player = null;
        var reconnected = false;

        if (!string.IsNullOrWhiteSpace(payload.ReconnectToken) &&
            _playerIdByToken.TryGetValue(payload.ReconnectToken, out var existingId) &&
            _playersById.TryGetValue(existingId, out var existing))
        {
            if (IsNicknameTakenByAnotherOnlinePlayer(nickname, existing.PlayerId))
            {
                await SendErrorAsync(session, "NICKNAME_TAKEN", "名字已被占用，请换一个", envelope.Seq);
                return;
            }

            player = existing;
            if (player.Session is not null && player.Session.ConnectionId != session.ConnectionId)
            {
                await player.Session.CloseAsync("账号在其他连接重连");
            }
            player.Session = session;
            player.Nickname = nickname;
            reconnected = true;
        }
        else
        {
            var cfg = _configService.Current;
            if (OnlinePlayerCount >= cfg.MaxPlayers)
            {
                await SendErrorAsync(session, "SERVER_FULL", "服务器在线人数已达上限", envelope.Seq);
                return;
            }

            if (IsNicknameTakenByAnotherOnlinePlayer(nickname, excludePlayerId: null))
            {
                await SendErrorAsync(session, "NICKNAME_TAKEN", "名字已被占用，请换一个", envelope.Seq);
                return;
            }

            var newId = $"p_{Guid.NewGuid().ToString("N")[..8]}";
            var newToken = $"tok_{Guid.NewGuid():N}";
            player = new PlayerRecord
            {
                PlayerId = newId,
                Nickname = nickname,
                ReconnectToken = newToken,
                Session = session
            };
            _playersById[newId] = player;
            _playerIdByToken[newToken] = newId;
        }

        session.PlayerId = player.PlayerId;
        _logHub.Info("Net", $"{player.Nickname} ({player.PlayerId}) {(reconnected ? "断线重连成功" : "已连接")} [{session.RemoteIp}]");

        await session.SendAsync("s2c_welcome", new
        {
            playerId = player.PlayerId,
            nickname = player.Nickname,
            reconnectToken = player.ReconnectToken,
            reconnected,
            roomId = player.RoomId ?? string.Empty
        }, envelope.Seq);

        if (reconnected && !string.IsNullOrEmpty(player.RoomId) && _rooms.TryGetValue(player.RoomId, out var room))
        {
            room.SetPlayerConnectionState(player.PlayerId, true);
            await BroadcastRoomStateAsync(room);
        }
    }

    private async Task HandleCreateRoomAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        var cfg = _configService.Current;
        if (_rooms.Count >= cfg.MaxRooms)
        {
            await SendErrorAsync(session, "ROOM_LIMIT_REACHED", "服务器房间数已达上限", envelope.Seq);
            return;
        }

        await LeaveCurrentRoomAsync(player, isKick: false);

        var payload = DeserializePayload<CreateRoomPayload>(envelope.Payload) ?? new CreateRoomPayload();
        var roomId = $"R{Interlocked.Increment(ref _roomSeq)}";
        var roomName = string.IsNullOrWhiteSpace(payload.RoomName) ? $"{player.Nickname}的房间" : payload.RoomName.Trim();

        var room = new GameRoom(roomId, roomName, cfg.MaxPlayersPerRoom, _logHub);
        _rooms[roomId] = room;

        room.TryAddPlayer(player.PlayerId, player.Nickname);
        player.RoomId = roomId;

        await BroadcastRoomStateAsync(room);
    }

    private async Task HandleJoinRoomAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        var payload = DeserializePayload<JoinRoomPayload>(envelope.Payload);
        if (payload is null || string.IsNullOrWhiteSpace(payload.RoomId) || !_rooms.TryGetValue(payload.RoomId, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "房间不存在", envelope.Seq);
            return;
        }

        if (player.RoomId != room.RoomId)
        {
            await LeaveCurrentRoomAsync(player, isKick: false);
        }

        var result = room.TryAddPlayer(player.PlayerId, player.Nickname);
        if (!result.Success)
        {
            await SendErrorAsync(session, result.ErrorCode ?? "JOIN_FAILED", result.ErrorMessage ?? "加入失败", envelope.Seq);
            return;
        }

        player.RoomId = room.RoomId;
        await BroadcastRoomStateAsync(room);
    }

    private bool IsNicknameTakenByAnotherOnlinePlayer(string nickname, string? excludePlayerId)
    {
        return _playersById.Values.Any(p =>
            p.PlayerId != excludePlayerId &&
            p.Session is { IsOpen: true } &&
            string.Equals(p.Nickname, nickname, StringComparison.OrdinalIgnoreCase));
    }

    private async Task HandleQuickJoinAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        var cfg = _configService.Current;

        // 若玩家已在房间内，直接下发当前房间快照
        if (!string.IsNullOrEmpty(player.RoomId) && _rooms.TryGetValue(player.RoomId, out var existingRoom))
        {
            existingRoom.SetPlayerConnectionState(player.PlayerId, true);
            await BroadcastRoomStateAsync(existingRoom);
            return;
        }

        // 1) 优先找等待中且未满的房间
        var targetRoom = _rooms.Values
            .OrderBy(r => r.RoomId)
            .FirstOrDefault(r => r.State != RoomLifecycleState.Playing && r.PlayerCount < r.MaxPlayers);

        // 2) 若无等待房间，则找进行中的房间以观战身份加入
        targetRoom ??= _rooms.Values
            .OrderBy(r => r.RoomId)
            .FirstOrDefault(r => r.State == RoomLifecycleState.Playing);

        // 3) 若还没有任何房间，则自动创建默认房间
        if (targetRoom is null)
        {
            if (_rooms.Count >= cfg.MaxRooms)
            {
                await SendErrorAsync(session, "ROOM_LIMIT_REACHED", "服务器房间数已达上限", envelope.Seq);
                return;
            }

            var roomId = $"R{Interlocked.Increment(ref _roomSeq)}";
            var roomName = string.IsNullOrWhiteSpace(cfg.ServerName) ? $"{player.Nickname}的房间" : cfg.ServerName;
            targetRoom = new GameRoom(roomId, roomName, cfg.MaxPlayersPerRoom, _logHub);
            _rooms[roomId] = targetRoom;
        }

        var result = targetRoom.TryAddPlayer(player.PlayerId, player.Nickname);
        if (!result.Success)
        {
            await SendErrorAsync(session, result.ErrorCode ?? "JOIN_FAILED", result.ErrorMessage ?? "加入房间失败", envelope.Seq);
            return;
        }

        player.RoomId = targetRoom.RoomId;
        await BroadcastRoomStateAsync(targetRoom);
    }

    private async Task HandleSetReadyAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var payload = DeserializePayload<SetReadyPayload>(envelope.Payload) ?? new SetReadyPayload { IsReady = true };
        var res = room.SetReady(player.PlayerId, payload.IsReady);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await BroadcastRoomStateAsync(room);
    }

    private async Task HandleStartGameAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var res = room.StartGame(player.PlayerId, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task HandlePlayCardAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var payload = DeserializePayload<PlayCardPayload>(envelope.Payload) ?? new PlayCardPayload();
        var res = room.PlayCard(player.PlayerId, payload.CardInstanceId, payload.TargetPlayerId, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task HandleDrawCardAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var res = room.DrawCard(player.PlayerId, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task HandleDefuseInsertAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var payload = DeserializePayload<DefuseInsertPayload>(envelope.Payload) ?? new DefuseInsertPayload();
        var res = room.SubmitDefuseInsert(player.PlayerId, payload.InsertIndex, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task HandleProphecyReorderAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var payload = DeserializePayload<ProphecyReorderPayload>(envelope.Payload) ?? new ProphecyReorderPayload();
        var res = room.SubmitProphecyReorder(player.PlayerId, payload.OrderedCardInstanceIds, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task HandleDemandGiveAsync(PlayerRecord player, WebSocketSession session, PacketEnvelope envelope)
    {
        if (!TryGetPlayerRoom(player, out var room))
        {
            await SendErrorAsync(session, "ROOM_NOT_FOUND", "请先加入房间", envelope.Seq);
            return;
        }

        var payload = DeserializePayload<DemandGivePayload>(envelope.Payload) ?? new DemandGivePayload();
        var res = room.SubmitDemandGive(player.PlayerId, payload.CardInstanceId, _configService.Current);
        if (!res.Success)
        {
            await SendErrorAsync(session, res.ErrorCode!, res.ErrorMessage!, envelope.Seq);
            return;
        }

        await DispatchRoomResultAsync(room, res);
    }

    private async Task LeaveCurrentRoomAsync(PlayerRecord player, bool isKick)
    {
        if (string.IsNullOrEmpty(player.RoomId))
        {
            return;
        }

        var roomId = player.RoomId;
        player.RoomId = null;

        if (_rooms.TryGetValue(roomId, out var room))
        {
            var res = room.RemovePlayer(player.PlayerId, isKick, _configService.Current.TurnTimeoutSeconds, out var shouldClose);
            if (shouldClose)
            {
                _rooms.TryRemove(roomId, out _);
            }
            else
            {
                await DispatchRoomResultAsync(room, res);
            }
        }
    }

    private async Task DispatchRoomResultAsync(GameRoom room, RoomActionResult result)
    {
        if (result.PrivateSeeFuture is { } seeFuture &&
            _playersById.TryGetValue(seeFuture.PlayerId, out var viewer) &&
            viewer.Session is { IsOpen: true })
        {
            await viewer.Session.SendAsync("s2c_see_future", new
            {
                fromBottom = seeFuture.FromBottom,
                cards = seeFuture.Cards
            });
        }

        if (result.Events is not null)
        {
            foreach (var ev in result.Events)
            {
                await BroadcastEventAsync(room, ev);
            }
        }

        await BroadcastRoomStateAsync(room);

        if (result.GameOver is not null)
        {
            await BroadcastGameOverAsync(room, result.GameOver);
        }
    }

    private async Task BroadcastGameOverAsync(GameRoom room, GameOverDto gameOver)
    {
        foreach (var pid in room.GetAllPlayerIds())
        {
            if (_playersById.TryGetValue(pid, out var p) && p.Session is { IsOpen: true })
            {
                await p.Session.SendAsync("GameOver", gameOver);
            }
        }
    }

    private async Task BroadcastEventAsync(GameRoom room, GameEventNotice ev)
    {
        foreach (var pid in room.GetAllPlayerIds())
        {
            if (_playersById.TryGetValue(pid, out var p) && p.Session is { IsOpen: true })
            {
                await p.Session.SendAsync("s2c_game_event", new
                {
                    eventType = ev.EventType,
                    actorPlayerId = ev.ActorPlayerId,
                    targetPlayerId = ev.TargetPlayerId,
                    cardType = ev.CardType,
                    summary = ev.Summary
                });
            }
        }
    }

    private async Task BroadcastRoomStateAsync(GameRoom room)
    {
        var playersSync = room.BuildRoomPlayersSync();
        var turnSync = room.BuildTurnStateSync();

        foreach (var pid in room.GetAllPlayerIds())
        {
            if (_playersById.TryGetValue(pid, out var p) && p.Session is { IsOpen: true })
            {
                var snapshot = room.BuildSnapshotFor(pid);
                await p.Session.SendAsync("s2c_room_state", snapshot);
                await p.Session.SendAsync("RoomPlayersSync", playersSync);
                await p.Session.SendAsync("TurnStateSync", turnSync);
            }
        }
    }

    private bool TryGetPlayerRoom(PlayerRecord player, out GameRoom room)
    {
        room = null!;
        return !string.IsNullOrEmpty(player.RoomId) && _rooms.TryGetValue(player.RoomId, out room!);
    }

    private static T? DeserializePayload<T>(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return default;
        }

        try
        {
            return element.Deserialize<T>(ProtocolJson.Options);
        }
        catch
        {
            return default;
        }
    }

    private static Task SendErrorAsync(WebSocketSession session, string code, string message, long seq = 0)
    {
        return session.SendAsync("s2c_error", new { code, message }, seq);
    }
}

/// <summary>
/// 后台巡检服务：每秒检查所有房间的回合与二次交互超时。
/// </summary>
public sealed class RoomTimeoutWorker : BackgroundService
{
    private readonly RoomManager _roomManager;

    public RoomTimeoutWorker(RoomManager roomManager)
    {
        _roomManager = roomManager;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _roomManager.TickTimeoutsAsync();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[RoomTimeoutWorker] 巡检异常: {ex.Message}");
            }
        }
    }
}
