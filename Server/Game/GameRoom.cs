using DontBoomMe.Server.Config;
using DontBoomMe.Server.Logging;
using DontBoomMe.Server.Protocol;

namespace DontBoomMe.Server.Game;

public sealed class RoomPlayer
{
    public string PlayerId { get; init; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public int SeatIndex { get; set; }
    public int AvatarIndex { get; set; }
    public bool IsReady { get; set; }
    public bool IsAlive { get; set; } = true;
    public bool IsSpectator { get; set; }
    public bool IsConnected { get; set; } = true;
    public bool IsBot { get; set; }
    public List<CardInstanceDto> Hand { get; } = new();
}

public sealed record GameEventNotice(
    string EventType,
    string ActorPlayerId,
    string TargetPlayerId,
    string CardType,
    string Summary);

public sealed record RoomActionResult(
    bool Success,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    List<GameEventNotice>? Events = null,
    (string PlayerId, List<CardInstanceDto> Cards, bool FromBottom)? PrivateSeeFuture = null,
    GameOverDto? GameOver = null);

/// <summary>
/// 单房间权威状态机（支持 2~5 人局、56 张牌完整规则、二次交互、复活、强欲与残局死斗模式）。
/// </summary>
public sealed class GameRoom
{
    private readonly object _sync = new();
    private readonly Random _rng = new();
    private readonly BattleLogHub _logHub;

    private readonly List<RoomPlayer> _players = new();
    private readonly List<CardInstanceDto> _deck = new();
    private readonly List<CardInstanceDto> _discardPile = new();

    private int _cardSeq;
    private int _botSeq;
    private int _nextAvatarIndex;
    private int _direction = 1;
    private int _currentTurnSeatIndex;
    private int _turnsRemaining;
    private long _turnDeadlineUtcMs;
    private float _currentTurnDurationSeconds = ServerConfigDefaults.FallbackTurnSeconds;
    private bool _isDeathmatch;
    private string _winnerPlayerId = string.Empty;
    private GameOverDto? _pendingGameOverToEmit;

    private long _nextBotActionUtcMs;
    private string _scheduledBotActorId = string.Empty;
    private PendingActionType _scheduledBotPendingType = PendingActionType.None;
    private int _botUtilityPlaysThisTurn;

    private PendingActionType _pendingType = PendingActionType.None;
    private string _pendingActorId = string.Empty;
    private string _pendingSourceId = string.Empty;
    private long _pendingDeadlineUtcMs;
    private float _pendingDurationSeconds = 20f;
    private CardInstanceDto? _pendingBombCard;
    private List<CardInstanceDto> _pendingPreviewCards = new();

    public string RoomId { get; }
    public string RoomName { get; }
    public int MaxPlayers { get; }
    public string HostPlayerId { get; private set; } = string.Empty;
    public RoomLifecycleState State { get; private set; } = RoomLifecycleState.Waiting;

    public GameRoom(string roomId, string roomName, int maxPlayers, BattleLogHub logHub)
    {
        RoomId = roomId;
        RoomName = roomName;
        MaxPlayers = Math.Clamp(maxPlayers, 2, 5);
        _logHub = logHub;
    }

    public int PlayerCount
    {
        get { lock (_sync) return _players.Count; }
    }

    public RoomSummaryDto GetSummary()
    {
        lock (_sync)
        {
            return new RoomSummaryDto
            {
                RoomId = RoomId,
                RoomName = RoomName,
                PlayerCount = _players.Count,
                MaxPlayers = MaxPlayers,
                State = State,
                DeckCount = _deck.Count,
                RemainingBombs = CountRemainingBombsUnsafe(),
                IsDeathmatch = _isDeathmatch
            };
        }
    }

    public List<string> GetAllPlayerIds()
    {
        lock (_sync)
        {
            return _players.Select(p => p.PlayerId).ToList();
        }
    }

    public RoomStateSnapshotDto BuildSnapshotFor(string viewerPlayerId)
    {
        lock (_sync)
        {
            var viewer = _players.FirstOrDefault(p => p.PlayerId == viewerPlayerId);
            var currentTurnPlayerId = State == RoomLifecycleState.Playing && _currentTurnSeatIndex >= 0 && _currentTurnSeatIndex < _players.Count
                ? _players[_currentTurnSeatIndex].PlayerId
                : string.Empty;

            var pending = new PendingActionDto
            {
                ActionType = _pendingType,
                ActorPlayerId = _pendingActorId,
                SourcePlayerId = _pendingSourceId,
                DeadlineUtcMs = _pendingDeadlineUtcMs,
                PreviewCards = _pendingType == PendingActionType.ProphecyReorder && viewerPlayerId == _pendingActorId
                    ? _pendingPreviewCards.Select(CloneCard).ToList()
                    : new List<CardInstanceDto>()
            };

            var totalPlayers = _players.Count;
            var alivePlayers = State == RoomLifecycleState.Playing
                ? _players.Count(p => !p.IsSpectator && p.IsAlive)
                : _players.Count(p => !p.IsSpectator);
            var spectatorCount = _players.Count(p => p.IsSpectator || (State == RoomLifecycleState.Playing && !p.IsAlive));

            return new RoomStateSnapshotDto
            {
                RoomId = RoomId,
                RoomName = RoomName,
                HostPlayerId = HostPlayerId,
                State = State,
                Direction = _direction,
                DeckCount = _deck.Count,
                RemainingBombs = CountRemainingBombsUnsafe(),
                IsDeathmatch = _isDeathmatch,
                CurrentTurnPlayerId = currentTurnPlayerId,
                TurnsRemaining = _turnsRemaining,
                TurnDeadlineUtcMs = _turnDeadlineUtcMs,
                TopDiscardCard = _discardPile.Count > 0 ? CloneCard(_discardPile[^1]) : null,
                PendingAction = pending,
                WinnerPlayerId = _winnerPlayerId,
                TotalPlayerCount = totalPlayers,
                AlivePlayerCount = alivePlayers,
                SpectatorCount = spectatorCount,
                Players = _players.Select(p => new PlayerPublicStateDto
                {
                    PlayerId = p.PlayerId,
                    Nickname = p.Nickname,
                    SeatIndex = p.SeatIndex,
                    AvatarIndex = p.AvatarIndex,
                    IsReady = p.IsReady,
                    IsAlive = p.IsAlive,
                    IsSpectator = p.IsSpectator || (State == RoomLifecycleState.Playing && !p.IsAlive),
                    IsConnected = p.IsConnected,
                    IsBot = p.IsBot,
                    HandCount = p.Hand.Count
                }).ToList(),
                MyHand = viewer is not null
                    ? viewer.Hand.Select(CloneCard).ToList()
                    : new List<CardInstanceDto>()
            };
        }
    }

    public RoomPlayersSyncDto BuildRoomPlayersSync()
    {
        lock (_sync)
        {
            return new RoomPlayersSyncDto
            {
                RoomId = RoomId,
                RoomState = State,
                Players = _players.Select(p => new RoomPlayerSyncItemDto
                {
                    PlayerId = p.PlayerId,
                    PlayerName = p.Nickname,
                    SeatIndex = p.SeatIndex,
                    AvatarIndex = p.AvatarIndex,
                    HandCount = p.Hand.Count,
                    IsAlive = p.IsAlive,
                    IsOnline = p.IsConnected,
                    IsSpectator = p.IsSpectator,
                    IsBot = p.IsBot
                }).ToList()
            };
        }
    }

    public TurnStateSyncDto BuildTurnStateSync()
    {
        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing || _players.Count == 0)
            {
                return new TurnStateSyncDto
                {
                    RoomId = RoomId,
                    RoomState = State,
                    CurrentPlayerId = string.Empty,
                    CurrentPlayerName = string.Empty,
                    TurnDuration = 0f,
                    RemainingSeconds = 0f,
                    IsSuddenDeath = _isDeathmatch,
                    TurnsRemaining = 0
                };
            }

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string actorId;
            string actorName;
            float duration;
            long deadlineMs;

            if (_pendingType != PendingActionType.None && !string.IsNullOrEmpty(_pendingActorId))
            {
                var pendingActor = _players.FirstOrDefault(p => p.PlayerId == _pendingActorId);
                actorId = _pendingActorId;
                actorName = pendingActor?.Nickname ?? string.Empty;
                duration = MathF.Max(1f, _pendingDurationSeconds);
                deadlineMs = _pendingDeadlineUtcMs;
            }
            else
            {
                var turnPlayer = _currentTurnSeatIndex >= 0 && _currentTurnSeatIndex < _players.Count
                    ? _players[_currentTurnSeatIndex]
                    : null;
                actorId = turnPlayer?.PlayerId ?? string.Empty;
                actorName = turnPlayer?.Nickname ?? string.Empty;
                duration = MathF.Max(1f, _currentTurnDurationSeconds);
                deadlineMs = _turnDeadlineUtcMs;
            }

            var remaining = deadlineMs > nowMs
                ? (float)((deadlineMs - nowMs) / 1000.0)
                : 0f;

            return new TurnStateSyncDto
            {
                RoomId = RoomId,
                RoomState = State,
                CurrentPlayerId = actorId,
                CurrentPlayerName = actorName,
                TurnDuration = duration,
                RemainingSeconds = Math.Clamp(remaining, 0f, duration),
                IsSuddenDeath = _isDeathmatch,
                TurnsRemaining = _turnsRemaining
            };
        }
    }

    public RoomActionResult TryAddPlayer(string playerId, string nickname)
    {
        lock (_sync)
        {
            var existing = _players.FirstOrDefault(p => p.PlayerId == playerId);
            if (existing is not null)
            {
                existing.IsConnected = true;
                existing.Nickname = nickname;
                return new RoomActionResult(true);
            }

            if (State == RoomLifecycleState.Playing)
            {
                var spectator = new RoomPlayer
                {
                    PlayerId = playerId,
                    Nickname = nickname,
                    SeatIndex = _players.Count,
                    AvatarIndex = (_nextAvatarIndex++) % 8,
                    IsReady = false,
                    IsAlive = false,
                    IsSpectator = true,
                    IsConnected = true
                };
                _players.Add(spectator);
                _logHub.Info($"Room:{RoomId}", $"{nickname} 以观战身份加入进行中的房间（当前总人数 {_players.Count}）");
                return new RoomActionResult(true);
            }

            if (_players.Count(p => !p.IsSpectator) >= MaxPlayers)
            {
                return Fail("ROOM_FULL", "房间人数已满");
            }

            var player = new RoomPlayer
            {
                PlayerId = playerId,
                Nickname = nickname,
                SeatIndex = _players.Count,
                AvatarIndex = (_nextAvatarIndex++) % 8,
                IsReady = _players.Count == 0,
                IsAlive = true,
                IsSpectator = false,
                IsConnected = true
            };
            _players.Add(player);

            if (string.IsNullOrEmpty(HostPlayerId))
            {
                HostPlayerId = playerId;
            }

            _logHub.Info($"Room:{RoomId}", $"{nickname} 加入房间（当前 {_players.Count}/{MaxPlayers}）");
            return new RoomActionResult(true);
        }
    }

    public void SetPlayerConnectionState(string playerId, bool isConnected)
    {
        lock (_sync)
        {
            var player = _players.FirstOrDefault(p => p.PlayerId == playerId);
            if (player is not null)
            {
                player.IsConnected = isConnected;
            }
        }
    }

    public RoomActionResult RemovePlayer(string playerId, bool isKick, int turnTimeoutSeconds, out bool roomShouldClose)
    {
        lock (_sync)
        {
            var events = new List<GameEventNotice>();
            var player = _players.FirstOrDefault(p => p.PlayerId == playerId);
            if (player is null)
            {
                roomShouldClose = _players.Count == 0;
                return new RoomActionResult(true);
            }

            if (State == RoomLifecycleState.Playing && !player.IsSpectator && player.IsAlive)
            {
                player.IsAlive = false;
                player.IsConnected = false;
                events.Add(new GameEventNotice("PlayerEliminated", player.PlayerId, "", "",
                    $"{player.Nickname} {(isKick ? "被管理员移出房间" : "离开了对局")}，已判淘汰"));

                if (_pendingType != PendingActionType.None && _pendingActorId == playerId)
                {
                    AutoResolvePendingUnsafe(events, turnTimeoutSeconds);
                }

                if (!CheckWinOrDeathmatchUnsafe(events) && IsCurrentTurnPlayerUnsafe(playerId))
                {
                    AdvanceToNextAlivePlayerUnsafe(1, events, turnTimeoutSeconds);
                }

                _players.Remove(player);
                ReindexSeatsUnsafe();
            }
            else
            {
                _players.Remove(player);
                ReindexSeatsUnsafe();
            }

            if (HostPlayerId == playerId)
            {
                HostPlayerId = _players.FirstOrDefault(p => !p.IsBot)?.PlayerId
                               ?? _players.FirstOrDefault()?.PlayerId
                               ?? string.Empty;
            }

            var hasHuman = _players.Any(p => !p.IsBot);
            roomShouldClose = _players.Count == 0 || !hasHuman;
            _logHub.Info($"Room:{RoomId}", $"{player.Nickname} 离开房间（剩余 {_players.Count} 人）");
            return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    public RoomActionResult SetReady(string playerId, bool isReady)
    {
        lock (_sync)
        {
            if (State == RoomLifecycleState.Playing)
            {
                return Fail("ROOM_ALREADY_STARTED", "对局进行中无法修改准备状态");
            }

            var player = _players.FirstOrDefault(p => p.PlayerId == playerId);
            if (player is null)
            {
                return Fail("ROOM_NOT_FOUND", "你不在该房间内");
            }

            player.IsReady = isReady;
            return new RoomActionResult(true);
        }
    }

    public RoomActionResult StartGame(string requesterId, ServerConfig config)
    {
        lock (_sync)
        {
            if (HostPlayerId != requesterId)
            {
                return Fail("NOT_HOST", "仅房主可以开始游戏");
            }

            // 重新开局前清理上一局残留的机器人，按最新真人数量重新补位
            _players.RemoveAll(p => p.IsBot);
            ReindexSeatsUnsafe();

            if (!config.AutoFillBots && _players.Count < 2)
            {
                return Fail("NOT_ENOUGH_PLAYERS", "至少需要 2 名玩家才能开局");
            }

            if (_players.Count < 1)
            {
                return Fail("NOT_ENOUGH_PLAYERS", "房间内没有玩家");
            }

            if (_players.Any(p => !p.IsBot && p.PlayerId != HostPlayerId && !p.IsReady))
            {
                return Fail("PLAYERS_NOT_READY", "还有玩家未准备");
            }

            var events = new List<GameEventNotice>();

            // 自动补齐机器人至 MaxPlayers（默认 5 人）
            if (config.AutoFillBots)
            {
                FillBotsToTargetUnsafe(config, events);
            }

            _deck.Clear();
            _discardPile.Clear();
            _cardSeq = 0;
            _direction = 1;
            _isDeathmatch = false;
            _winnerPlayerId = string.Empty;
            _pendingGameOverToEmit = null;
            ResetBotScheduleUnsafe();
            ClearPendingUnsafe();

            var bombs = new List<CardInstanceDto>();
            var defuses = new List<CardInstanceDto>();
            var normalCards = new List<CardInstanceDto>();

            foreach (var kvp in config.DeckCounts)
            {
                if (!Enum.TryParse<CardType>(kvp.Key, true, out var cardType) || kvp.Value <= 0)
                {
                    continue;
                }

                for (var i = 0; i < kvp.Value; i++)
                {
                    var card = new CardInstanceDto
                    {
                        InstanceId = $"c_{++_cardSeq:D3}",
                        CardType = cardType
                    };

                    if (cardType == CardType.Bomb)
                    {
                        bombs.Add(card);
                    }
                    else if (cardType == CardType.Defuse)
                    {
                        defuses.Add(card);
                    }
                    else
                    {
                        normalCards.Add(card);
                    }
                }
            }

            ShuffleListUnsafe(defuses);
            ShuffleListUnsafe(normalCards);

            // 开局每人保底 1 张拆除（最多 MaxPlayers 名正式玩家，超出名额继续观战）
            var activeCount = 0;
            foreach (var player in _players)
            {
                player.Hand.Clear();
                if (activeCount < MaxPlayers)
                {
                    player.IsSpectator = false;
                    player.IsAlive = true;
                    player.IsReady = true;
                    activeCount++;

                    if (defuses.Count > 0)
                    {
                        player.Hand.Add(PopLast(defuses));
                    }
                }
                else
                {
                    player.IsSpectator = true;
                    player.IsAlive = false;
                    player.IsReady = false;
                }
            }

            // 剩余拆除放回非炸弹牌池洗混
            normalCards.AddRange(defuses);
            ShuffleListUnsafe(normalCards);

            // 补足初始手牌数（默认每人 5 张）
            var targetHandSize = Math.Max(1, config.InitialHandSize);
            foreach (var player in _players.Where(p => !p.IsSpectator))
            {
                while (player.Hand.Count < targetHandSize && normalCards.Count > 0)
                {
                    player.Hand.Add(PopLast(normalCards));
                }
            }

            // 将配置数量的炸弹洗入剩余牌堆
            _deck.AddRange(normalCards);
            _deck.AddRange(bombs);
            ShuffleListUnsafe(_deck);

            State = RoomLifecycleState.Playing;
            var activeIndices = _players
                .Select((p, idx) => (p, idx))
                .Where(x => !x.p.IsSpectator && x.p.IsAlive)
                .Select(x => x.idx)
                .ToList();
            _currentTurnSeatIndex = activeIndices.Count > 0 ? activeIndices[_rng.Next(activeIndices.Count)] : 0;
            _turnsRemaining = 1;
            ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);

            var starter = _players[_currentTurnSeatIndex];
            var startSummary = $"对局开始！共 {_players.Count} 人，牌堆剩余 {_deck.Count} 张（炸弹 {bombs.Count} 张），先手：{starter.Nickname}";
            events.Add(new GameEventNotice("GameStarted", starter.PlayerId, "", "", startSummary));
            _logHub.Info($"Room:{RoomId}", startSummary);

            CheckWinOrDeathmatchUnsafe(events);
            return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    public RoomActionResult PlayCard(string playerId, string cardInstanceId, string targetPlayerId, ServerConfig config)
    {
        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing)
            {
                return Fail("INVALID_ACTION", "当前未处于对局中");
            }

            if (_pendingType != PendingActionType.None)
            {
                return Fail("PENDING_ACTION_REQUIRED", "当前有待完成的二次交互操作");
            }

            if (!IsCurrentTurnPlayerUnsafe(playerId))
            {
                return Fail("NOT_YOUR_TURN", "当前不是你的回合");
            }

            var actor = _players[_currentTurnSeatIndex];
            var cardIndex = actor.Hand.FindIndex(c => c.InstanceId == cardInstanceId);
            if (cardIndex < 0)
            {
                return Fail("INVALID_CARD", "手牌中不存在该卡牌");
            }

            var card = actor.Hand[cardIndex];
            if (card.CardType is CardType.Bomb or CardType.Defuse or CardType.Revive)
            {
                return Fail("INVALID_CARD", $"【{card.CardType.ToDisplayName()}】为被动牌，无法主动打出");
            }

            if (_isDeathmatch && card.CardType == CardType.DrawBottom)
            {
                return Fail("DEATHMATCH_NO_DRAW", "残局死斗模式下禁止摸牌与抽底，请打出过回合类牌");
            }

            RoomPlayer? target = null;
            if (card.CardType is CardType.Demand or CardType.Swap)
            {
                target = _players.FirstOrDefault(p => p.PlayerId == targetPlayerId && p.IsAlive && p.PlayerId != playerId);
                if (target is null)
                {
                    return Fail("INVALID_TARGET", "请选择一名有效的存活目标玩家");
                }

                if (card.CardType == CardType.Demand && target.Hand.Count == 0)
                {
                    return Fail("INVALID_TARGET", "目标玩家当前没有手牌，无法索要");
                }
            }
            else if (card.CardType is CardType.PassTheBuck or CardType.PassTheBuckX2)
            {
                if (!string.IsNullOrWhiteSpace(targetPlayerId))
                {
                    target = _players.FirstOrDefault(p => p.PlayerId == targetPlayerId && p.IsAlive && p.PlayerId != playerId);
                    if (target is null)
                    {
                        return Fail("INVALID_TARGET", "请选择一名有效的存活目标玩家");
                    }
                }
                else
                {
                    target = FindNextAlivePlayerUnsafe(_currentTurnSeatIndex);
                }
            }

            actor.Hand.RemoveAt(cardIndex);
            _discardPile.Add(card);

            var events = new List<GameEventNotice>
            {
                new("CardPlayed", actor.PlayerId, target?.PlayerId ?? "", card.CardType.ToString(),
                    target is null
                        ? $"{actor.Nickname} 打出了【{card.CardType.ToDisplayName()}】"
                        : $"{actor.Nickname} 对 {target.Nickname} 打出了【{card.CardType.ToDisplayName()}】")
            };
            _logHub.Info($"Room:{RoomId}", events[0].Summary);

            (string PlayerId, List<CardInstanceDto> Cards, bool FromBottom)? seeFuturePayload = null;

            switch (card.CardType)
            {
                case CardType.Skip:
                    ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
                    break;

                case CardType.Reverse:
                    _direction *= -1;
                    events.Add(new GameEventNotice("DirectionChanged", actor.PlayerId, "", "Reverse",
                        $"出牌方向已反转为{(_direction > 0 ? "顺时针" : "逆时针")}"));
                    ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
                    break;

                case CardType.PassTheBuck:
                    TransferTurnsToTargetUnsafe(target, _turnsRemaining + 1, events, config.TurnTimeoutSeconds);
                    break;

                case CardType.PassTheBuckX2:
                    TransferTurnsToTargetUnsafe(target, _turnsRemaining + 2, events, config.TurnTimeoutSeconds);
                    break;

                case CardType.Shuffle:
                    ShuffleListUnsafe(_deck);
                    events.Add(new GameEventNotice("DeckShuffled", actor.PlayerId, "", "Shuffle", $"{actor.Nickname} 洗混了牌堆"));
                    ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
                    break;

                case CardType.SeeFuture:
                    var lookCount = Math.Clamp(config.SeeFutureLookCount, 1, 5);
                    var peekCards = config.SeeFutureFromBottom
                        ? _deck.TakeLast(lookCount).Reverse().Select(CloneCard).ToList()
                        : _deck.Take(lookCount).Select(CloneCard).ToList();
                    seeFuturePayload = (actor.PlayerId, peekCards, config.SeeFutureFromBottom);
                    ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
                    break;

                case CardType.Prophecy:
                    if (_deck.Count > 0)
                    {
                        var topCards = _deck.Take(3).Select(CloneCard).ToList();
                        _pendingType = PendingActionType.ProphecyReorder;
                        _pendingActorId = actor.PlayerId;
                        _pendingSourceId = actor.PlayerId;
                        _pendingPreviewCards = topCards;
                        _pendingDurationSeconds = Math.Clamp(config.PendingActionTimeoutSeconds, 5, 180);
                        _pendingDeadlineUtcMs = DateTimeOffset.UtcNow.AddSeconds(_pendingDurationSeconds).ToUnixTimeMilliseconds();
                    }
                    break;

                case CardType.DrawBottom:
                    ResolveDrawFromDeckUnsafe(actor, fromBottom: true, events, config);
                    break;

                case CardType.Demand:
                    _pendingType = PendingActionType.DemandGiveCard;
                    _pendingActorId = target!.PlayerId;
                    _pendingSourceId = actor.PlayerId;
                    _pendingPreviewCards.Clear();
                    _pendingDurationSeconds = Math.Clamp(config.PendingActionTimeoutSeconds, 5, 180);
                    _pendingDeadlineUtcMs = DateTimeOffset.UtcNow.AddSeconds(_pendingDurationSeconds).ToUnixTimeMilliseconds();
                    break;

                case CardType.Swap:
                    var tempHand = actor.Hand.ToList();
                    actor.Hand.Clear();
                    actor.Hand.AddRange(target!.Hand);
                    target.Hand.Clear();
                    target.Hand.AddRange(tempHand);
                    events.Add(new GameEventNotice("HandsSwapped", actor.PlayerId, target.PlayerId, "Swap",
                        $"{actor.Nickname} 与 {target.Nickname} 交换了全部手牌"));
                    ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
                    break;

                case CardType.Greed:
                    ResolveGreedUnsafe(actor, events);
                    ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
                    CheckWinOrDeathmatchUnsafe(events);
                    break;
            }

            return new RoomActionResult(true, Events: events, PrivateSeeFuture: seeFuturePayload, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    public RoomActionResult DrawCard(string playerId, ServerConfig config)
    {
        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing)
            {
                return Fail("INVALID_ACTION", "当前未处于对局中");
            }

            if (_pendingType != PendingActionType.None)
            {
                return Fail("PENDING_ACTION_REQUIRED", "当前有待完成的二次交互操作");
            }

            if (!IsCurrentTurnPlayerUnsafe(playerId))
            {
                return Fail("NOT_YOUR_TURN", "当前不是你的回合");
            }

            if (_isDeathmatch)
            {
                return Fail("DEATHMATCH_NO_DRAW", "残局死斗模式下禁止摸牌，必须打出过回合类牌");
            }

            var actor = _players[_currentTurnSeatIndex];
            var events = new List<GameEventNotice>();
            ResolveDrawFromDeckUnsafe(actor, fromBottom: false, events, config);
            return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    public RoomActionResult SubmitDefuseInsert(string playerId, int insertIndex, ServerConfig config)
    {
        lock (_sync)
        {
            if (_pendingType != PendingActionType.DefuseInsertBomb || _pendingActorId != playerId || _pendingBombCard is null)
            {
                return Fail("INVALID_ACTION", "当前无需执行拆弹插回操作");
            }

            var clamped = Math.Clamp(insertIndex, 0, _deck.Count);
            _deck.Insert(clamped, _pendingBombCard);
            var actor = _players.FirstOrDefault(p => p.PlayerId == playerId);
            var events = new List<GameEventNotice>
            {
                new("BombDefused", playerId, "", "Defuse",
                    $"{actor?.Nickname ?? playerId} 成功拆除炸弹，并将其秘密插回了牌堆")
            };
            _logHub.Info($"Room:{RoomId}", events[0].Summary);

            ClearPendingUnsafe();
            ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
            return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    public RoomActionResult SubmitProphecyReorder(string playerId, List<string> orderedIds, ServerConfig config)
    {
        lock (_sync)
        {
            if (_pendingType != PendingActionType.ProphecyReorder || _pendingActorId != playerId)
            {
                return Fail("INVALID_ACTION", "当前无需执行预言重排操作");
            }

            var count = Math.Min(3, _deck.Count);
            var currentTop = _deck.Take(count).ToList();
            if (orderedIds is not null &&
                orderedIds.Count == count &&
                orderedIds.Distinct().Count() == count &&
                orderedIds.All(id => currentTop.Any(c => c.InstanceId == id)))
            {
                for (var i = 0; i < count; i++)
                {
                    _deck[i] = currentTop.First(c => c.InstanceId == orderedIds[i]);
                }
            }

            var actor = _players.FirstOrDefault(p => p.PlayerId == playerId);
            var events = new List<GameEventNotice>
            {
                new("CardPlayed", playerId, "", "Prophecy", $"{actor?.Nickname ?? playerId} 完成了牌堆顶预言重排")
            };

            ClearPendingUnsafe();
            ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
            return new RoomActionResult(true, Events: events);
        }
    }

    public RoomActionResult SubmitDemandGive(string playerId, string cardInstanceId, ServerConfig config)
    {
        lock (_sync)
        {
            if (_pendingType != PendingActionType.DemandGiveCard || _pendingActorId != playerId)
            {
                return Fail("INVALID_ACTION", "当前无需回应索要");
            }

            var giver = _players.FirstOrDefault(p => p.PlayerId == playerId);
            var receiver = _players.FirstOrDefault(p => p.PlayerId == _pendingSourceId);
            if (giver is null || receiver is null)
            {
                ClearPendingUnsafe();
                return new RoomActionResult(true);
            }

            var idx = giver.Hand.FindIndex(c => c.InstanceId == cardInstanceId);
            if (idx < 0)
            {
                return Fail("INVALID_CARD", "你手牌中没有这张牌");
            }

            var card = giver.Hand[idx];
            giver.Hand.RemoveAt(idx);
            receiver.Hand.Add(card);

            var events = new List<GameEventNotice>
            {
                new("CardDemanded", giver.PlayerId, receiver.PlayerId, "",
                    $"{giver.Nickname} 向 {receiver.Nickname} 交出了 1 张手牌")
            };
            _logHub.Info($"Room:{RoomId}", events[0].Summary);

            ClearPendingUnsafe();
            ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
            return new RoomActionResult(true, Events: events);
        }
    }

    public RoomActionResult? CheckTimeout(long nowUtcMs, ServerConfig config)
    {
        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing)
            {
                return null;
            }

            if (_pendingType != PendingActionType.None)
            {
                if (nowUtcMs < _pendingDeadlineUtcMs)
                {
                    return null;
                }

                var events = new List<GameEventNotice>();
                AutoResolvePendingUnsafe(events, config.TurnTimeoutSeconds);
                if (_pendingType == PendingActionType.None && State == RoomLifecycleState.Playing)
                {
                    ResetTurnDeadlineUnsafe(config.TurnTimeoutSeconds);
                }
                return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
            }

            if (nowUtcMs < _turnDeadlineUtcMs)
            {
                return null;
            }

            var actor = _players[_currentTurnSeatIndex];
            var timeoutEvents = new List<GameEventNotice>
            {
                new("TurnTimeout", actor.PlayerId, "", "", $"{actor.Nickname} 回合超时")
            };
            _logHub.Warn($"Room:{RoomId}", $"{actor.Nickname} 回合超时");

            if (_isDeathmatch)
            {
                EliminatePlayerUnsafe(actor, "残局死斗回合超时未打出过回合类牌，直接判负", timeoutEvents, config.TurnTimeoutSeconds);
            }
            else
            {
                ResolveDrawFromDeckUnsafe(actor, fromBottom: false, timeoutEvents, config);
            }

            return new RoomActionResult(true, Events: timeoutEvents, GameOver: ConsumePendingGameOverUnsafe());
        }
    }

    private void ResolveDrawFromDeckUnsafe(RoomPlayer actor, bool fromBottom, List<GameEventNotice> events, ServerConfig config)
    {
        if (_deck.Count == 0)
        {
            CheckWinOrDeathmatchUnsafe(events);
            if (_isDeathmatch)
            {
                EliminatePlayerUnsafe(actor, "牌堆已空且进入死斗模式，无法摸牌判负", events, config.TurnTimeoutSeconds);
            }
            return;
        }

        var drawIndex = fromBottom ? _deck.Count - 1 : 0;
        var drawn = _deck[drawIndex];
        _deck.RemoveAt(drawIndex);

        if (drawn.CardType == CardType.Bomb)
        {
            var defuseIdx = actor.Hand.FindIndex(c => c.CardType == CardType.Defuse);
            if (defuseIdx >= 0)
            {
                var defuse = actor.Hand[defuseIdx];
                actor.Hand.RemoveAt(defuseIdx);
                _discardPile.Add(defuse);

                _pendingType = PendingActionType.DefuseInsertBomb;
                _pendingActorId = actor.PlayerId;
                _pendingSourceId = actor.PlayerId;
                _pendingBombCard = drawn;
                _pendingPreviewCards.Clear();
                _pendingDurationSeconds = Math.Clamp(config.PendingActionTimeoutSeconds, 5, 180);
                _pendingDeadlineUtcMs = DateTimeOffset.UtcNow.AddSeconds(_pendingDurationSeconds).ToUnixTimeMilliseconds();

                events.Add(new GameEventNotice("CardDrawn", actor.PlayerId, "", "Bomb",
                    $"{actor.Nickname} 抽到了【炸弹】！自动触发【拆除】，等待选择插回位置"));
                _logHub.Info($"Room:{RoomId}", events[^1].Summary);
                return;
            }

            var reviveIdx = actor.Hand.FindIndex(c => c.CardType == CardType.Revive);
            if (reviveIdx >= 0)
            {
                var revive = actor.Hand[reviveIdx];
                actor.Hand.RemoveAt(reviveIdx);
                _discardPile.Add(revive);

                // 复活：抵消淘汰并将该张炸弹彻底移出游戏（不放回牌堆）
                events.Add(new GameEventNotice("BombRevived", actor.PlayerId, "", "Revive",
                    $"{actor.Nickname} 抽到【炸弹】但触发了【复活】！抵消淘汰并将该炸弹彻底移出游戏"));
                _logHub.Info($"Room:{RoomId}", events[^1].Summary);

                if (!CheckWinOrDeathmatchUnsafe(events))
                {
                    ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
                }
                else
                {
                    ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
                }
                return;
            }

            EliminatePlayerUnsafe(actor, "抽到了【炸弹】且无拆除/复活，被炸飞淘汰", events, config.TurnTimeoutSeconds);
            return;
        }

        actor.Hand.Add(drawn);
        events.Add(new GameEventNotice("CardDrawn", actor.PlayerId, "", "",
            $"{actor.Nickname} 从牌堆{(fromBottom ? "底部" : "顶部")}摸了 1 张牌（剩余牌堆 {_deck.Count} 张）"));

        if (!CheckWinOrDeathmatchUnsafe(events))
        {
            ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
        }
        else if (State == RoomLifecycleState.Playing)
        {
            ConsumeCurrentTurnUnsafe(events, config.TurnTimeoutSeconds);
        }
    }

    private void ResolveGreedUnsafe(RoomPlayer actor, List<GameEventNotice> events)
    {
        var skippedBombs = new List<CardInstanceDto>();
        var drawnCount = 0;

        while (drawnCount < 2 && _deck.Count > 0)
        {
            var top = _deck[0];
            _deck.RemoveAt(0);

            if (top.CardType == CardType.Bomb)
            {
                skippedBombs.Add(top);
                continue;
            }

            actor.Hand.Add(top);
            drawnCount++;
        }

        if (skippedBombs.Count > 0)
        {
            _deck.AddRange(skippedBombs);
            ShuffleListUnsafe(_deck);
        }

        events.Add(new GameEventNotice("CardDrawn", actor.PlayerId, "", "Greed",
            $"{actor.Nickname} 发动【强欲】，安全抽取了 {drawnCount} 张非炸弹牌" +
            (skippedBombs.Count > 0 ? $"（跳过并洗回 {skippedBombs.Count} 张炸弹）" : "")));
        _logHub.Info($"Room:{RoomId}", events[^1].Summary);
    }

    private void AutoResolvePendingUnsafe(List<GameEventNotice> events, int turnTimeoutSeconds)
    {
        switch (_pendingType)
        {
            case PendingActionType.DefuseInsertBomb:
                if (_pendingBombCard is not null)
                {
                    var idx = _rng.Next(_deck.Count + 1);
                    _deck.Insert(idx, _pendingBombCard);
                    events.Add(new GameEventNotice("BombDefused", _pendingActorId, "", "Defuse",
                        "拆弹选位超时，系统已将炸弹随机插回牌堆"));
                }
                ClearPendingUnsafe();
                ConsumeCurrentTurnUnsafe(events, turnTimeoutSeconds);
                break;

            case PendingActionType.ProphecyReorder:
                events.Add(new GameEventNotice("TurnTimeout", _pendingActorId, "", "Prophecy",
                    "预言重排超时，保持牌堆原顺序"));
                ClearPendingUnsafe();
                break;

            case PendingActionType.DemandGiveCard:
                var giver = _players.FirstOrDefault(p => p.PlayerId == _pendingActorId);
                var receiver = _players.FirstOrDefault(p => p.PlayerId == _pendingSourceId);
                if (giver is not null && receiver is not null && giver.Hand.Count > 0)
                {
                    var randIdx = _rng.Next(giver.Hand.Count);
                    var card = giver.Hand[randIdx];
                    giver.Hand.RemoveAt(randIdx);
                    receiver.Hand.Add(card);
                    events.Add(new GameEventNotice("CardDemanded", giver.PlayerId, receiver.PlayerId, "",
                        $"{giver.Nickname} 回应索要超时，系统随机交出 1 张手牌给 {receiver.Nickname}"));
                }
                ClearPendingUnsafe();
                break;
        }
    }

    private void EliminatePlayerUnsafe(RoomPlayer victim, string reason, List<GameEventNotice> events, int turnTimeoutSec)
    {
        victim.IsAlive = false;
        events.Add(new GameEventNotice("PlayerEliminated", victim.PlayerId, "", "Bomb",
            $"{victim.Nickname} {reason}"));
        _logHub.Info($"Room:{RoomId}", events[^1].Summary);

        if (!CheckWinOrDeathmatchUnsafe(events))
        {
            AdvanceToNextAlivePlayerUnsafe(1, events, turnTimeoutSec);
        }
        else if (State == RoomLifecycleState.Playing)
        {
            AdvanceToNextAlivePlayerUnsafe(1, events, turnTimeoutSec);
        }
    }

    private bool CheckWinOrDeathmatchUnsafe(List<GameEventNotice> events)
    {
        if (State != RoomLifecycleState.Playing)
        {
            return true;
        }

        var alivePlayers = _players.Where(p => p.IsAlive).ToList();
        if (alivePlayers.Count <= 1)
        {
            State = RoomLifecycleState.Finished;
            var winner = alivePlayers.FirstOrDefault();
            _winnerPlayerId = winner?.PlayerId ?? string.Empty;
            var winnerName = winner?.Nickname ?? "无";
            ClearPendingUnsafe();
            ResetBotScheduleUnsafe();
            var summary = $"对局结束！胜利者：{winnerName}";
            _pendingGameOverToEmit = new GameOverDto
            {
                RoomId = RoomId,
                WinnerPlayerId = _winnerPlayerId,
                WinnerName = winnerName,
                WinnerIsBot = winner?.IsBot ?? false,
                IsDeathmatch = _isDeathmatch,
                Summary = summary
            };
            events.Add(new GameEventNotice("GameFinished", _winnerPlayerId, "", "", summary));
            _logHub.Info($"Room:{RoomId}", summary);
            return true;
        }

        var remainingBombs = CountRemainingBombsUnsafe();
        if (!_isDeathmatch && (remainingBombs == 0 || _deck.Count == 0))
        {
            _isDeathmatch = true;
            events.Add(new GameEventNotice("DeathmatchStarted", "", "", "",
                "【残局死斗模式开启】场上已无炸弹或牌堆已空！禁止摸牌，轮到回合必须打出过回合类牌，否则判负！"));
            _logHub.Warn($"Room:{RoomId}", "已自动进入【残局死斗模式】");
            return true;
        }

        return false;
    }

    private void ConsumeCurrentTurnUnsafe(List<GameEventNotice> events, int turnTimeoutSec)
    {
        if (State != RoomLifecycleState.Playing)
        {
            return;
        }

        _turnsRemaining = Math.Max(0, _turnsRemaining - 1);
        if (_turnsRemaining > 0 && _players[_currentTurnSeatIndex].IsAlive)
        {
            ResetTurnDeadlineUnsafe(turnTimeoutSec);
            return;
        }

        AdvanceToNextAlivePlayerUnsafe(1, events, turnTimeoutSec);
    }

    private void TransferTurnsToTargetUnsafe(RoomPlayer? target, int newTurnsForTarget, List<GameEventNotice> events, int turnTimeoutSec)
    {
        if (State != RoomLifecycleState.Playing)
        {
            return;
        }

        if (target is not null && target.IsAlive)
        {
            var targetIdx = _players.IndexOf(target);
            if (targetIdx >= 0)
            {
                _currentTurnSeatIndex = targetIdx;
                _turnsRemaining = Math.Max(1, newTurnsForTarget);
                _botUtilityPlaysThisTurn = 0;
                ResetTurnDeadlineUnsafe(turnTimeoutSec);
                return;
            }
        }

        AdvanceToNextAlivePlayerUnsafe(Math.Max(1, newTurnsForTarget), events, turnTimeoutSec);
    }

    private RoomPlayer? FindNextAlivePlayerUnsafe(int fromSeatIndex)
    {
        if (_players.Count == 0)
        {
            return null;
        }

        var idx = fromSeatIndex;
        for (var step = 0; step < _players.Count; step++)
        {
            idx = (idx + _direction + _players.Count) % _players.Count;
            if (_players[idx].IsAlive)
            {
                return _players[idx];
            }
        }

        return null;
    }

    private void AdvanceToNextAlivePlayerUnsafe(int nextTurnsCount, List<GameEventNotice> events, int turnTimeoutSec)
    {
        if (_players.Count == 0 || State != RoomLifecycleState.Playing)
        {
            return;
        }

        var idx = _currentTurnSeatIndex;
        for (var step = 0; step < _players.Count; step++)
        {
            idx = (idx + _direction + _players.Count) % _players.Count;
            if (_players[idx].IsAlive)
            {
                _currentTurnSeatIndex = idx;
                _turnsRemaining = nextTurnsCount;
                _botUtilityPlaysThisTurn = 0;
                ResetTurnDeadlineUnsafe(turnTimeoutSec);
                return;
            }
        }

        CheckWinOrDeathmatchUnsafe(events);
    }

    /// <summary>
    /// 后台机器人决策驱动（在 RoomTimeoutWorker 中每 250ms 巡检一次）。
    /// 支持思考延迟、常规风险出牌、拆弹插回、预言重排、被索要交牌以及残局死斗过回合。
    /// </summary>
    public RoomActionResult? TickBotAction(long nowUtcMs, ServerConfig config)
    {
        string actorId;
        PendingActionType pendingType;
        bool isBotTurn;

        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing || _players.Count == 0)
            {
                ResetBotScheduleUnsafe();
                return null;
            }

            pendingType = _pendingType;
            RoomPlayer? actor;
            if (pendingType != PendingActionType.None)
            {
                actor = _players.FirstOrDefault(p => p.PlayerId == _pendingActorId);
            }
            else
            {
                actor = _currentTurnSeatIndex >= 0 && _currentTurnSeatIndex < _players.Count
                    ? _players[_currentTurnSeatIndex]
                    : null;
            }

            isBotTurn = actor is not null && actor.IsBot && (pendingType != PendingActionType.None || actor.IsAlive);
            if (!isBotTurn || actor is null)
            {
                ResetBotScheduleUnsafe();
                return null;
            }

            actorId = actor.PlayerId;
            if (_nextBotActionUtcMs == 0 || _scheduledBotActorId != actorId || _scheduledBotPendingType != pendingType)
            {
                var minMs = Math.Clamp(config.BotThinkDelayMinMs, 100, 10000);
                var maxMs = Math.Clamp(config.BotThinkDelayMaxMs, minMs, 15000);
                var delayMs = _rng.Next(minMs, maxMs + 1);
                _nextBotActionUtcMs = nowUtcMs + delayMs;
                _scheduledBotActorId = actorId;
                _scheduledBotPendingType = pendingType;
                return null;
            }

            if (nowUtcMs < _nextBotActionUtcMs)
            {
                return null;
            }

            ResetBotScheduleUnsafe();
        }

        // 根据当前阶段执行机器人真实动作（复用与真人完全一致的权威判定方法）
        if (pendingType == PendingActionType.DefuseInsertBomb)
        {
            int insertIndex;
            lock (_sync)
            {
                // 60% 概率藏在前 3 张坑下家，40% 随机插入牌堆
                insertIndex = _deck.Count > 0 && _rng.NextDouble() < 0.6
                    ? _rng.Next(0, Math.Min(3, _deck.Count + 1))
                    : _rng.Next(0, _deck.Count + 1);
            }
            return SubmitDefuseInsert(actorId, insertIndex, config);
        }

        if (pendingType == PendingActionType.ProphecyReorder)
        {
            List<string> orderedIds;
            lock (_sync)
            {
                var actor = _players.FirstOrDefault(p => p.PlayerId == actorId);
                var hasEscape = actor?.Hand.Any(c => c.CardType.IsTurnSkipCard() || c.CardType == CardType.DrawBottom) ?? false;
                var top = _pendingPreviewCards.ToList();
                // 若自己有过回合手段，把炸弹放到最顶坑别人；否则把炸弹沉到第 3 张保命
                orderedIds = hasEscape
                    ? top.OrderByDescending(c => c.CardType == CardType.Bomb).Select(c => c.InstanceId).ToList()
                    : top.OrderBy(c => c.CardType == CardType.Bomb).Select(c => c.InstanceId).ToList();
            }
            return SubmitProphecyReorder(actorId, orderedIds, config);
        }

        if (pendingType == PendingActionType.DemandGiveCard)
        {
            string? giveCardId;
            lock (_sync)
            {
                var actor = _players.FirstOrDefault(p => p.PlayerId == actorId);
                if (actor is null || actor.Hand.Count == 0)
                {
                    return null;
                }

                // 优先交出非保命牌（尽量保留拆除/复活/跳过/甩锅）
                var chosen = actor.Hand
                    .OrderBy(c => c.CardType switch
                    {
                        CardType.Defuse => 100,
                        CardType.Revive => 90,
                        CardType.PassTheBuckX2 => 80,
                        CardType.PassTheBuck => 75,
                        CardType.Skip => 70,
                        CardType.Reverse => 65,
                        CardType.Greed => 60,
                        _ => _rng.Next(1, 50)
                    })
                    .First();
                giveCardId = chosen.InstanceId;
            }
            return SubmitDemandGive(actorId, giveCardId, config);
        }

        // 常规回合 / 残局死斗回合决策
        string? cardToPlayId = null;
        string targetId = string.Empty;
        bool eliminateInDeathmatch = false;

        lock (_sync)
        {
            if (State != RoomLifecycleState.Playing || !IsCurrentTurnPlayerUnsafe(actorId))
            {
                return null;
            }

            var actor = _players[_currentTurnSeatIndex];
            var aliveOpponents = _players.Where(p => p.IsAlive && !p.IsSpectator && p.PlayerId != actorId).ToList();

            if (_isDeathmatch)
            {
                var passCard = actor.Hand.FirstOrDefault(c => c.CardType.IsTurnSkipCard());
                if (passCard is not null)
                {
                    cardToPlayId = passCard.InstanceId;
                    if (passCard.CardType is CardType.PassTheBuck or CardType.PassTheBuckX2 && aliveOpponents.Count > 0)
                    {
                        targetId = aliveOpponents[_rng.Next(aliveOpponents.Count)].PlayerId;
                    }
                }
                else
                {
                    eliminateInDeathmatch = true;
                }
            }
            else
            {
                var bombProb = _deck.Count > 0 ? (double)CountRemainingBombsUnsafe() / _deck.Count : 0.0;
                var hasDefuseOrRevive = actor.Hand.Any(c => c.CardType is CardType.Defuse or CardType.Revive);

                // 1) 强欲：安全摸 2 张，牌堆够时优先打出
                var greed = actor.Hand.FirstOrDefault(c => c.CardType == CardType.Greed);
                if (greed is not null && _deck.Count >= 2 && _botUtilityPlaysThisTurn < 2)
                {
                    cardToPlayId = greed.InstanceId;
                    _botUtilityPlaysThisTurn++;
                }

                // 2) 高危/被甩锅多回合时，优先过回合或抽底
                if (cardToPlayId is null && (bombProb >= 0.20 || _turnsRemaining >= 2 || (!hasDefuseOrRevive && bombProb >= 0.12) || _rng.NextDouble() < 0.38))
                {
                    var escape = actor.Hand.FirstOrDefault(c => c.CardType == CardType.PassTheBuckX2)
                              ?? actor.Hand.FirstOrDefault(c => c.CardType == CardType.PassTheBuck)
                              ?? actor.Hand.FirstOrDefault(c => c.CardType == CardType.Skip)
                              ?? actor.Hand.FirstOrDefault(c => c.CardType == CardType.Reverse)
                              ?? actor.Hand.FirstOrDefault(c => c.CardType == CardType.DrawBottom);

                    if (escape is not null)
                    {
                        cardToPlayId = escape.InstanceId;
                        if (escape.CardType is CardType.PassTheBuck or CardType.PassTheBuckX2 && aliveOpponents.Count > 0)
                        {
                            targetId = aliveOpponents[_rng.Next(aliveOpponents.Count)].PlayerId;
                        }
                    }
                }

                // 3) 适量使用功能牌（预言/透视/洗牌/索要/交换），单回合最多 2 次避免死循环
                if (cardToPlayId is null && _botUtilityPlaysThisTurn < 2 && _rng.NextDouble() < 0.35)
                {
                    var utility = actor.Hand.FirstOrDefault(c =>
                        c.CardType is CardType.Prophecy or CardType.SeeFuture or CardType.Shuffle or CardType.Demand or CardType.Swap);
                    if (utility is not null)
                    {
                        if (utility.CardType == CardType.Demand)
                        {
                            var validTargets = aliveOpponents.Where(p => p.Hand.Count > 0).ToList();
                            if (validTargets.Count > 0)
                            {
                                cardToPlayId = utility.InstanceId;
                                targetId = validTargets[_rng.Next(validTargets.Count)].PlayerId;
                                _botUtilityPlaysThisTurn++;
                            }
                        }
                        else if (utility.CardType == CardType.Swap)
                        {
                            var richerTarget = aliveOpponents.OrderByDescending(p => p.Hand.Count).FirstOrDefault();
                            if (richerTarget is not null && richerTarget.Hand.Count > actor.Hand.Count)
                            {
                                cardToPlayId = utility.InstanceId;
                                targetId = richerTarget.PlayerId;
                                _botUtilityPlaysThisTurn++;
                            }
                        }
                        else if (_deck.Count > 0)
                        {
                            cardToPlayId = utility.InstanceId;
                            _botUtilityPlaysThisTurn++;
                        }
                    }
                }
            }
        }

        if (eliminateInDeathmatch)
        {
            lock (_sync)
            {
                if (State != RoomLifecycleState.Playing || !IsCurrentTurnPlayerUnsafe(actorId))
                {
                    return null;
                }
                var actor = _players[_currentTurnSeatIndex];
                var events = new List<GameEventNotice>();
                EliminatePlayerUnsafe(actor, "残局死斗无过回合类牌可出，判负淘汰", events, config.TurnTimeoutSeconds);
                return new RoomActionResult(true, Events: events, GameOver: ConsumePendingGameOverUnsafe());
            }
        }

        if (!string.IsNullOrEmpty(cardToPlayId))
        {
            return PlayCard(actorId, cardToPlayId, targetId, config);
        }

        return DrawCard(actorId, config);
    }

    private void FillBotsToTargetUnsafe(ServerConfig config, List<GameEventNotice> events)
    {
        var activeHumans = _players.Count(p => !p.IsSpectator && !p.IsBot);
        var needBots = Math.Max(0, MaxPlayers - activeHumans);
        if (needBots <= 0)
        {
            return;
        }

        var existingNames = new HashSet<string>(_players.Select(p => p.Nickname), StringComparer.OrdinalIgnoreCase);
        var namePool = (config.BotNamePool is { Count: > 0 } ? config.BotNamePool : ServerConfig.CreateDefaultBotNamePool()).ToList();
        ShuffleListUnsafe(namePool);

        var addedNames = new List<string>();
        for (var i = 0; i < needBots; i++)
        {
            var baseName = namePool[i % namePool.Count];
            var candidate = baseName.EndsWith("(bot)", StringComparison.OrdinalIgnoreCase)
                ? baseName
                : $"{baseName}(bot)";

            var suffix = 2;
            while (existingNames.Contains(candidate))
            {
                var stripped = baseName.EndsWith("(bot)", StringComparison.OrdinalIgnoreCase)
                    ? baseName[..^5]
                    : baseName;
                candidate = $"{stripped}{suffix}(bot)";
                suffix++;
            }

            existingNames.Add(candidate);
            var bot = new RoomPlayer
            {
                PlayerId = $"bot_{++_botSeq:D3}_{Guid.NewGuid().ToString("N")[..4]}",
                Nickname = candidate,
                SeatIndex = _players.Count,
                AvatarIndex = (_nextAvatarIndex++) % 8,
                IsReady = true,
                IsAlive = true,
                IsSpectator = false,
                IsConnected = true,
                IsBot = true
            };
            _players.Add(bot);
            addedNames.Add(candidate);
        }

        ReindexSeatsUnsafe();
        var summary = $"房间自动补齐 {addedNames.Count} 名机器人：{string.Join("、", addedNames)}";
        events.Add(new GameEventNotice("BotsFilled", "", "", "", summary));
        _logHub.Info($"Room:{RoomId}", summary);
    }

    private void ResetBotScheduleUnsafe()
    {
        _nextBotActionUtcMs = 0;
        _scheduledBotActorId = string.Empty;
        _scheduledBotPendingType = PendingActionType.None;
    }

    private GameOverDto? ConsumePendingGameOverUnsafe()
    {
        var dto = _pendingGameOverToEmit;
        _pendingGameOverToEmit = null;
        return dto;
    }

    private void ResetTurnDeadlineUnsafe(int turnTimeoutSeconds)
    {
        var clamped = Math.Clamp(turnTimeoutSeconds, 5, 300);
        _currentTurnDurationSeconds = clamped;
        _turnDeadlineUtcMs = DateTimeOffset.UtcNow.AddSeconds(clamped).ToUnixTimeMilliseconds();
    }

    private void ClearPendingUnsafe()
    {
        _pendingType = PendingActionType.None;
        _pendingActorId = string.Empty;
        _pendingSourceId = string.Empty;
        _pendingDeadlineUtcMs = 0;
        _pendingBombCard = null;
        _pendingPreviewCards.Clear();
    }

    private int CountRemainingBombsUnsafe()
    {
        var inDeck = _deck.Count(c => c.CardType == CardType.Bomb);
        var inPending = _pendingBombCard is not null ? 1 : 0;
        return inDeck + inPending;
    }

    private bool IsCurrentTurnPlayerUnsafe(string playerId)
    {
        return _currentTurnSeatIndex >= 0 &&
               _currentTurnSeatIndex < _players.Count &&
               _players[_currentTurnSeatIndex].PlayerId == playerId &&
               _players[_currentTurnSeatIndex].IsAlive;
    }

    private void ReindexSeatsUnsafe()
    {
        for (var i = 0; i < _players.Count; i++)
        {
            _players[i].SeatIndex = i;
        }

        if (_players.Count > 0)
        {
            _currentTurnSeatIndex = Math.Clamp(_currentTurnSeatIndex, 0, _players.Count - 1);
        }
        else
        {
            _currentTurnSeatIndex = 0;
        }
    }

    private void ShuffleListUnsafe<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static T PopLast<T>(List<T> list)
    {
        var item = list[^1];
        list.RemoveAt(list.Count - 1);
        return item;
    }

    private static CardInstanceDto CloneCard(CardInstanceDto src) => new()
    {
        InstanceId = src.InstanceId,
        CardType = src.CardType
    };

    private static RoomActionResult Fail(string code, string message) => new(false, code, message);
}

internal static class ServerConfigDefaults
{
    public const int FallbackTurnSeconds = 30;
}
