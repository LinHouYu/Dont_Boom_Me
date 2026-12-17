using System.Text.Json;
using System.Text.Json.Serialization;

namespace DontBoomMe.Server.Protocol;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };
}

/// <summary>
/// 14 种卡牌枚举（与 Docs/Protocol.md 完全同步）。
/// </summary>
public enum CardType
{
    Bomb,
    Defuse,
    Prophecy,
    SeeFuture,
    Skip,
    Reverse,
    PassTheBuck,
    PassTheBuckX2,
    Shuffle,
    DrawBottom,
    Demand,
    Swap,
    Revive,
    Greed
}

public static class CardTypeExtensions
{
    public static string ToDisplayName(this CardType type) => type switch
    {
        CardType.Bomb => "炸弹",
        CardType.Defuse => "拆除",
        CardType.Prophecy => "预言",
        CardType.SeeFuture => "透视",
        CardType.Skip => "跳过",
        CardType.Reverse => "转向",
        CardType.PassTheBuck => "甩锅",
        CardType.PassTheBuckX2 => "甩锅x2",
        CardType.Shuffle => "洗牌",
        CardType.DrawBottom => "抽底",
        CardType.Demand => "索要",
        CardType.Swap => "交换",
        CardType.Revive => "复活",
        CardType.Greed => "强欲",
        _ => type.ToString()
    };

    /// <summary>
    /// 是否属于“过回合类牌”（残局死斗模式下唯一可保命打出的牌）。
    /// </summary>
    public static bool IsTurnSkipCard(this CardType type) =>
        type is CardType.Skip or CardType.Reverse or CardType.PassTheBuck or CardType.PassTheBuckX2;
}

public enum RoomLifecycleState
{
    Waiting,
    Playing,
    Finished
}

public enum PendingActionType
{
    None,
    DefuseInsertBomb,
    ProphecyReorder,
    DemandGiveCard
}

public sealed class PacketEnvelope
{
    public string Type { get; set; } = string.Empty;
    public long Seq { get; set; }
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public JsonElement Payload { get; set; }
}

public sealed class OutgoingPacket<TPayload>
{
    public string Type { get; set; } = string.Empty;
    public long Seq { get; set; }
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public TPayload Payload { get; set; } = default!;
}

public sealed class CardInstanceDto
{
    public string InstanceId { get; set; } = string.Empty;
    public CardType CardType { get; set; }
}

public sealed class PendingActionDto
{
    public PendingActionType ActionType { get; set; } = PendingActionType.None;
    public string ActorPlayerId { get; set; } = string.Empty;
    public string SourcePlayerId { get; set; } = string.Empty;
    public long DeadlineUtcMs { get; set; }
    public List<CardInstanceDto> PreviewCards { get; set; } = new();
}

public sealed class PlayerPublicStateDto
{
    public string PlayerId { get; set; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public int SeatIndex { get; set; }
    public int AvatarIndex { get; set; }
    public bool IsReady { get; set; }
    public bool IsAlive { get; set; }
    public bool IsSpectator { get; set; }
    public bool IsConnected { get; set; }
    public bool IsBot { get; set; }
    public int HandCount { get; set; }
}

public sealed class RoomPlayerSyncItemDto
{
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public int SeatIndex { get; set; }
    public int AvatarIndex { get; set; }
    public int HandCount { get; set; }
    public bool IsAlive { get; set; }
    public bool IsOnline { get; set; }
    public bool IsSpectator { get; set; }
    public bool IsBot { get; set; }
}

public sealed class RoomPlayersSyncDto
{
    public string RoomId { get; set; } = string.Empty;
    public RoomLifecycleState RoomState { get; set; }
    public List<RoomPlayerSyncItemDto> Players { get; set; } = new();
}

public sealed class TurnStateSyncDto
{
    public string RoomId { get; set; } = string.Empty;
    public RoomLifecycleState RoomState { get; set; }
    public string CurrentPlayerId { get; set; } = string.Empty;
    public string CurrentPlayerName { get; set; } = string.Empty;
    public float TurnDuration { get; set; }
    public float RemainingSeconds { get; set; }
    public bool IsSuddenDeath { get; set; }
    public int TurnsRemaining { get; set; }
}

public sealed class GameOverDto
{
    public string RoomId { get; set; } = string.Empty;
    public string WinnerPlayerId { get; set; } = string.Empty;
    public string WinnerName { get; set; } = string.Empty;
    public bool WinnerIsBot { get; set; }
    public bool IsDeathmatch { get; set; }
    public string Summary { get; set; } = string.Empty;
}

public sealed class RoomStateSnapshotDto
{
    public string RoomId { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string HostPlayerId { get; set; } = string.Empty;
    public RoomLifecycleState State { get; set; }
    public int Direction { get; set; } = 1;
    public int DeckCount { get; set; }
    public int RemainingBombs { get; set; }
    public bool IsDeathmatch { get; set; }
    public string CurrentTurnPlayerId { get; set; } = string.Empty;
    public int TurnsRemaining { get; set; }
    public long TurnDeadlineUtcMs { get; set; }
    public CardInstanceDto? TopDiscardCard { get; set; }
    public PendingActionDto PendingAction { get; set; } = new();
    public string WinnerPlayerId { get; set; } = string.Empty;
    public int TotalPlayerCount { get; set; }
    public int AlivePlayerCount { get; set; }
    public int SpectatorCount { get; set; }
    public List<PlayerPublicStateDto> Players { get; set; } = new();
    public List<CardInstanceDto> MyHand { get; set; } = new();
}

public sealed class RoomSummaryDto
{
    public string RoomId { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public int PlayerCount { get; set; }
    public int MaxPlayers { get; set; }
    public RoomLifecycleState State { get; set; }
    public int DeckCount { get; set; }
    public int RemainingBombs { get; set; }
    public bool IsDeathmatch { get; set; }
}

public sealed class HelloPayload
{
    public string Nickname { get; set; } = "玩家";
    public string ReconnectToken { get; set; } = string.Empty;
}

public sealed class CreateRoomPayload
{
    public string RoomName { get; set; } = "炸弹桌游房";
}

public sealed class JoinRoomPayload
{
    public string RoomId { get; set; } = string.Empty;
}

public sealed class SetReadyPayload
{
    public bool IsReady { get; set; }
}

public sealed class PlayCardPayload
{
    public string CardInstanceId { get; set; } = string.Empty;
    public string TargetPlayerId { get; set; } = string.Empty;
}

public sealed class DefuseInsertPayload
{
    public int InsertIndex { get; set; }
}

public sealed class ProphecyReorderPayload
{
    public List<string> OrderedCardInstanceIds { get; set; } = new();
}

public sealed class DemandGivePayload
{
    public string CardInstanceId { get; set; } = string.Empty;
}

public sealed class LanDiscoveryRequest
{
    public string Magic { get; set; } = string.Empty;
    public int ProtocolVersion { get; set; }
}

public sealed class LanDiscoveryResponse
{
    public string Magic { get; set; } = "DBM_DISCOVER_RES";
    public int ProtocolVersion { get; set; } = 1;
    public string ServerName { get; set; } = string.Empty;
    public List<string> LanIps { get; set; } = new();
    public int WsPort { get; set; }
    public int OnlinePlayers { get; set; }
    public int MaxPlayers { get; set; }
    public int ActiveRooms { get; set; }
    public int MaxRooms { get; set; }
    public string PrimaryRoomName { get; set; } = string.Empty;
    public int PrimaryRoomPlayers { get; set; }
    public int PrimaryRoomMaxPlayers { get; set; }
}
