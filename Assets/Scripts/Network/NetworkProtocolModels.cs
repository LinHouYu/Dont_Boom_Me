using System;
using System.Collections.Generic;

namespace DontBoomMe.Network
{
    /// <summary>
    /// 与 Docs/Protocol.md 严格同步的前后端通信数据结构。
    /// </summary>
    [Serializable]
    public sealed class PacketHeader
    {
        public string type;
        public long seq;
        public long timestamp;
    }

    [Serializable]
    public sealed class PacketWrapper<TPayload>
    {
        public string type;
        public long seq;
        public long timestamp;
        public TPayload payload;
    }

    [Serializable]
    public sealed class LanDiscoveryRequestDto
    {
        public string magic = "DBM_DISCOVER_REQ";
        public int protocolVersion = 1;
    }

    [Serializable]
    public sealed class LanDiscoveryResponseDto
    {
        public string magic;
        public int protocolVersion;
        public string serverName;
        public List<string> lanIps = new();
        public int wsPort;
        public int onlinePlayers;
        public int maxPlayers;
        public int activeRooms;
        public int maxRooms;
        public string primaryRoomName;
        public int primaryRoomPlayers;
        public int primaryRoomMaxPlayers;
    }

    [Serializable]
    public sealed class DiscoveredLanServer
    {
        public string serverName;
        public string ipAddress;
        public int wsPort;
        public int onlinePlayers;
        public int maxPlayers;
        public int activeRooms;
        public int maxRooms;
        public string primaryRoomName;
        public int primaryRoomPlayers;
        public int primaryRoomMaxPlayers;
        public float lastSeenRealtime;
    }

    [Serializable]
    public sealed class HelloRequestDto
    {
        public string nickname;
        public string reconnectToken;
    }

    [Serializable]
    public sealed class WelcomePayloadDto
    {
        public string playerId;
        public string nickname;
        public string reconnectToken;
        public bool reconnected;
        public string roomId;
    }

    [Serializable]
    public sealed class ErrorPayloadDto
    {
        public string code;
        public string message;
    }

    [Serializable]
    public sealed class KickedPayloadDto
    {
        public string reason;
    }

    [Serializable]
    public sealed class EmptyPayloadDto
    {
    }

    [Serializable]
    public sealed class CreateRoomRequestDto
    {
        public string roomName;
    }

    [Serializable]
    public sealed class JoinRoomRequestDto
    {
        public string roomId;
    }

    [Serializable]
    public sealed class SetReadyRequestDto
    {
        public bool isReady;
    }

    [Serializable]
    public sealed class PlayCardRequestDto
    {
        public string cardInstanceId;
        public string targetPlayerId;
    }

    [Serializable]
    public sealed class DefuseInsertRequestDto
    {
        public int insertIndex;
    }

    [Serializable]
    public sealed class ProphecyReorderRequestDto
    {
        public List<string> orderedCardInstanceIds = new();
    }

    [Serializable]
    public sealed class DemandGiveRequestDto
    {
        public string cardInstanceId;
    }

    [Serializable]
    public sealed class RoomSummaryItemDto
    {
        public string roomId;
        public string roomName;
        public int playerCount;
        public int maxPlayers;
        public string state;
        public int deckCount;
        public int remainingBombs;
        public bool isDeathmatch;
    }

    [Serializable]
    public sealed class RoomListPayloadDto
    {
        public List<RoomSummaryItemDto> rooms = new();
    }

    [Serializable]
    public sealed class CardInstanceNetDto
    {
        public string instanceId;
        public string cardType;
    }

    [Serializable]
    public sealed class PendingActionNetDto
    {
        public string actionType;
        public string actorPlayerId;
        public string sourcePlayerId;
        public long deadlineUtcMs;
        public List<CardInstanceNetDto> previewCards = new();
    }

    [Serializable]
    public sealed class PlayerPublicNetDto
    {
        public string playerId;
        public string nickname;
        public int seatIndex;
        public int avatarIndex;
        public bool isReady;
        public bool isAlive;
        public bool isSpectator;
        public bool isConnected;
        public bool isBot;
        public int handCount;
    }

    [Serializable]
    public sealed class RoomPlayerSyncItemDto
    {
        public string playerId;
        public string playerName;
        public int seatIndex;
        public int avatarIndex;
        public int handCount;
        public bool isAlive;
        public bool isOnline;
        public bool isSpectator;
        public bool isBot;
    }

    [Serializable]
    public sealed class RoomPlayersSyncPayloadDto
    {
        public string roomId;
        public string roomState;
        public List<RoomPlayerSyncItemDto> players = new();
    }

    [Serializable]
    public sealed class TurnStateSyncPayloadDto
    {
        public string roomId;
        public string roomState;
        public string currentPlayerId;
        public string currentPlayerName;
        public float turnDuration;
        public float remainingSeconds;
        public bool isSuddenDeath;
        public int turnsRemaining;
    }

    [Serializable]
    public sealed class RoomStatePayloadDto
    {
        public string roomId;
        public string roomName;
        public string hostPlayerId;
        public string state;
        public int direction;
        public int deckCount;
        public int remainingBombs;
        public bool isDeathmatch;
        public string currentTurnPlayerId;
        public int turnsRemaining;
        public long turnDeadlineUtcMs;
        public CardInstanceNetDto topDiscardCard;
        public PendingActionNetDto pendingAction;
        public string winnerPlayerId;
        public int totalPlayerCount;
        public int alivePlayerCount;
        public int spectatorCount;
        public List<PlayerPublicNetDto> players = new();
        public List<CardInstanceNetDto> myHand = new();
    }

    [Serializable]
    public sealed class SeeFuturePayloadDto
    {
        public bool fromBottom;
        public List<CardInstanceNetDto> cards = new();
    }

    [Serializable]
    public sealed class GameOverPayloadDto
    {
        public string roomId;
        public string winnerPlayerId;
        public string winnerName;
        public bool winnerIsBot;
        public bool isDeathmatch;
        public string summary;
    }

    [Serializable]
    public sealed class GameEventPayloadDto
    {
        public string eventType;
        public string actorPlayerId;
        public string targetPlayerId;
        public string cardType;
        public string summary;
    }
}
