using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DontBoomMe.Network
{
    /// <summary>
    /// 局域网 WebSocket 客户端核心管理器（纯原生 ClientWebSocket，兼容 Android IL2CPP 与 PC）。
    /// 支持手动输入 IP/端口连接、心跳保活、断线重连令牌恢复及完整协议指令发送。
    /// 建议挂载在 Hierarchy 名为「网络管理器」的物体上。
    /// </summary>
    public sealed class LanNetworkClient : MonoBehaviour
    {
        [Header("网络配置")]
        [SerializeField] private NetworkConfigSO networkConfig;
        [SerializeField] private string playerNickname = "玩家";

        [Header("手动连接回退参数（未绑定 Config 时生效）")]
        [SerializeField] private string fallbackIp = "127.0.0.1";
        [SerializeField] private int fallbackPort = 5000;
        [SerializeField] private float fallbackHeartbeatInterval = 5.0f;

        private readonly ConcurrentQueue<Action> _mainThreadQueue = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        private ClientWebSocket _socket;
        private CancellationTokenSource _cts;
        private long _seq;
        private float _nextHeartbeatTime;
        private long _lastPingSentUtcMs;
        private string _lastConnectedIp = string.Empty;
        private int _lastConnectedPort;
        private bool _manualDisconnect;

        public bool IsConnected => _socket != null && _socket.State == WebSocketState.Open;
        public string PlayerId { get; private set; } = string.Empty;
        public string CurrentNickname => playerNickname;
        public string ReconnectToken { get; private set; } = string.Empty;
        public int LastPingMs { get; private set; } = -1;
        public string ConnectedIp => _lastConnectedIp;
        public int ConnectedPort => _lastConnectedPort;
        public RoomStatePayloadDto LatestRoomState { get; private set; }
        public RoomPlayersSyncPayloadDto LatestRoomPlayersSync { get; private set; }
        public TurnStateSyncPayloadDto LatestTurnStateSync { get; private set; }
        public GameOverPayloadDto LatestGameOver { get; private set; }

        public event Action OnConnected;
        public event Action<string> OnDisconnected;
        public event Action<WelcomePayloadDto> OnWelcome;
        public event Action<RoomListPayloadDto> OnRoomListReceived;
        public event Action<RoomStatePayloadDto> OnRoomStateUpdated;
        public event Action<RoomPlayersSyncPayloadDto> OnRoomPlayersSynced;
        public event Action<TurnStateSyncPayloadDto> OnTurnStateSynced;
        public event Action<GameOverPayloadDto> OnGameOverReceived;
        public event Action<GameEventPayloadDto> OnGameEventReceived;
        public event Action<SeeFuturePayloadDto> OnSeeFutureReceived;
        public event Action<ErrorPayloadDto> OnServerError;
        public event Action<string> OnKicked;

        private string WsPath => networkConfig != null && !string.IsNullOrWhiteSpace(networkConfig.WsPath)
            ? networkConfig.WsPath
            : "/ws";

        private float HeartbeatInterval => networkConfig != null
            ? networkConfig.HeartbeatInterval
            : fallbackHeartbeatInterval;

        private void OnDestroy()
        {
            Disconnect();
        }

        private void Update()
        {
            while (_mainThreadQueue.TryDequeue(out var action))
            {
                action?.Invoke();
            }

            if (IsConnected && Time.realtimeSinceStartup >= _nextHeartbeatTime)
            {
                _nextHeartbeatTime = Time.realtimeSinceStartup + Mathf.Max(1f, HeartbeatInterval);
                _lastPingSentUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _ = SendPacketAsync("c2s_ping", new EmptyPayloadDto());
            }
        }

        /// <summary>
        /// 使用 Inspector 配置的默认 IP 与端口连接。
        /// </summary>
        public void ConnectDefault(string nickname = null)
        {
            var ip = networkConfig != null ? networkConfig.DefaultServerIp : fallbackIp;
            var port = networkConfig != null ? networkConfig.DefaultWsPort : fallbackPort;
            Connect(ip, port, nickname);
        }

        /// <summary>
        /// 手动指定局域网 IP 与端口连接服务端。
        /// </summary>
        public void Connect(string ipAddress, int port, string nickname = null)
        {
            if (!string.IsNullOrWhiteSpace(nickname))
            {
                playerNickname = nickname.Trim();
            }

            _manualDisconnect = false;
            _lastConnectedIp = string.IsNullOrWhiteSpace(ipAddress) ? fallbackIp : ipAddress.Trim();
            _lastConnectedPort = port > 0 ? port : fallbackPort;

            _ = ConnectInternalAsync(_lastConnectedIp, _lastConnectedPort);
        }

        public void Disconnect()
        {
            _manualDisconnect = true;
            LastPingMs = -1;
            LatestRoomState = null;
            LatestRoomPlayersSync = null;
            LatestTurnStateSync = null;
            LatestGameOver = null;
            PlayerId = string.Empty;
            CleanupSocket();
        }

        /// <summary>
        /// 已建立连接但未完成握手（例如昵称重名被拒）时，直接用新昵称重新发送 c2s_hello。
        /// </summary>
        public void SendHello(string nickname)
        {
            if (!string.IsNullOrWhiteSpace(nickname))
            {
                playerNickname = nickname.Trim();
            }

            _ = SendPacketAsync("c2s_hello", new HelloRequestDto
            {
                nickname = playerNickname,
                reconnectToken = ReconnectToken
            });
        }

        public void ClearReconnectToken()
        {
            ReconnectToken = string.Empty;
            PlayerId = string.Empty;
            LatestRoomState = null;
            LatestRoomPlayersSync = null;
            LatestTurnStateSync = null;
        }

        // ======================== 大厅与房间指令 ========================

        public void RequestRoomList() => _ = SendPacketAsync("c2s_list_rooms", new EmptyPayloadDto());

        public void QuickJoinRoom() => _ = SendPacketAsync("c2s_quick_join", new EmptyPayloadDto());

        public void CreateRoom(string roomName) => _ = SendPacketAsync("c2s_create_room", new CreateRoomRequestDto
        {
            roomName = roomName
        });

        public void JoinRoom(string roomId) => _ = SendPacketAsync("c2s_join_room", new JoinRoomRequestDto
        {
            roomId = roomId
        });

        public void LeaveRoom() => _ = SendPacketAsync("c2s_leave_room", new EmptyPayloadDto());

        public void SetReady(bool isReady) => _ = SendPacketAsync("c2s_set_ready", new SetReadyRequestDto
        {
            isReady = isReady
        });

        public void StartGame() => _ = SendPacketAsync("c2s_start_game", new EmptyPayloadDto());

        // ======================== 对局操作指令 ========================

        public void PlayCard(string cardInstanceId, string targetPlayerId = "") =>
            _ = SendPacketAsync("c2s_play_card", new PlayCardRequestDto
            {
                cardInstanceId = cardInstanceId,
                targetPlayerId = targetPlayerId ?? string.Empty
            });

        public void DrawCard() => _ = SendPacketAsync("c2s_draw_card", new EmptyPayloadDto());

        public void SubmitDefuseInsert(int insertIndex) =>
            _ = SendPacketAsync("c2s_defuse_insert", new DefuseInsertRequestDto
            {
                insertIndex = insertIndex
            });

        public void SubmitProphecyReorder(List<string> orderedCardInstanceIds) =>
            _ = SendPacketAsync("c2s_prophecy_reorder", new ProphecyReorderRequestDto
            {
                orderedCardInstanceIds = orderedCardInstanceIds ?? new List<string>()
            });

        public void SubmitDemandGive(string cardInstanceId) =>
            _ = SendPacketAsync("c2s_demand_give", new DemandGiveRequestDto
            {
                cardInstanceId = cardInstanceId
            });

        // ======================== 底层通信实现 ========================

        private async Task ConnectInternalAsync(string ip, int port)
        {
            CleanupSocket();

            _cts = new CancellationTokenSource();
            _socket = new ClientWebSocket();

            var uri = new Uri($"ws://{ip}:{port}{WsPath}");
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                var timeoutSec = networkConfig != null ? networkConfig.ConnectTimeoutSeconds : 8f;
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(Mathf.Max(2f, timeoutSec)));

                await _socket.ConnectAsync(uri, timeoutCts.Token);
                _nextHeartbeatTime = Time.realtimeSinceStartup + HeartbeatInterval;

                EnqueueMainThread(() => OnConnected?.Invoke());

                await SendPacketAsync("c2s_hello", new HelloRequestDto
                {
                    nickname = playerNickname,
                    reconnectToken = ReconnectToken
                });

                await ReceiveLoopAsync(_socket, _cts.Token);
            }
            catch (Exception ex)
            {
                if (!_manualDisconnect)
                {
                    EnqueueMainThread(() => OnDisconnected?.Invoke(ex.Message));
                    await TryAutoReconnectAsync();
                }
            }
        }

        private async Task TryAutoReconnectAsync()
        {
            if (_manualDisconnect || networkConfig == null || !networkConfig.AutoReconnect)
            {
                return;
            }

            var delaySec = Mathf.Max(1f, networkConfig.ReconnectDelaySeconds);
            await Task.Delay(TimeSpan.FromSeconds(delaySec));

            if (!_manualDisconnect && !IsConnected && !string.IsNullOrWhiteSpace(_lastConnectedIp))
            {
                await ConnectInternalAsync(_lastConnectedIp, _lastConnectedPort);
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
        {
            var buffer = new byte[16 * 1024];

            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        EnqueueMainThread(() => OnDisconnected?.Invoke("服务端关闭了连接"));
                        return;
                    }

                    ms.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var rawJson = Encoding.UTF8.GetString(ms.ToArray());
                    DispatchIncomingJson(rawJson);
                }
            }
        }

        private void DispatchIncomingJson(string rawJson)
        {
            var header = JsonUtility.FromJson<PacketHeader>(rawJson);
            if (header == null || string.IsNullOrWhiteSpace(header.type))
            {
                return;
            }

            switch (header.type)
            {
                case "s2c_pong":
                {
                    if (_lastPingSentUtcMs > 0)
                    {
                        var rtt = (int)Math.Clamp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _lastPingSentUtcMs, 1, 9999);
                        LastPingMs = rtt;
                    }
                    break;
                }

                case "s2c_welcome":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<WelcomePayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        PlayerId = pkt.payload.playerId;
                        ReconnectToken = pkt.payload.reconnectToken;
                        EnqueueMainThread(() => OnWelcome?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_room_list":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<RoomListPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        EnqueueMainThread(() => OnRoomListReceived?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_room_state":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<RoomStatePayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        LatestRoomState = pkt.payload;
                        EnqueueMainThread(() => OnRoomStateUpdated?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "RoomPlayersSync":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<RoomPlayersSyncPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        LatestRoomPlayersSync = pkt.payload;
                        EnqueueMainThread(() => OnRoomPlayersSynced?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "TurnStateSync":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<TurnStateSyncPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        LatestTurnStateSync = pkt.payload;
                        EnqueueMainThread(() => OnTurnStateSynced?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "GameOver":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<GameOverPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        LatestGameOver = pkt.payload;
                        EnqueueMainThread(() => OnGameOverReceived?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_game_event":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<GameEventPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        EnqueueMainThread(() => OnGameEventReceived?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_see_future":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<SeeFuturePayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        EnqueueMainThread(() => OnSeeFutureReceived?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_error":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<ErrorPayloadDto>>(rawJson);
                    if (pkt?.payload != null)
                    {
                        EnqueueMainThread(() => OnServerError?.Invoke(pkt.payload));
                    }
                    break;
                }

                case "s2c_kicked":
                {
                    var pkt = JsonUtility.FromJson<PacketWrapper<KickedPayloadDto>>(rawJson);
                    var reason = pkt?.payload?.reason ?? "已被移出房间";
                    EnqueueMainThread(() => OnKicked?.Invoke(reason));
                    break;
                }
            }
        }

        private async Task SendPacketAsync<TPayload>(string type, TPayload payload)
        {
            if (_socket == null || _socket.State != WebSocketState.Open)
            {
                return;
            }

            var wrapper = new PacketWrapper<TPayload>
            {
                type = type,
                seq = Interlocked.Increment(ref _seq),
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                payload = payload
            };

            var json = JsonUtility.ToJson(wrapper);
            var bytes = Encoding.UTF8.GetBytes(json);

            await _sendLock.WaitAsync();
            try
            {
                if (_socket != null && _socket.State == WebSocketState.Open)
                {
                    await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[网络管理器] 发送消息 {type} 失败：{ex.Message}");
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private void CleanupSocket()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            if (_socket != null)
            {
                try
                {
                    _socket.Dispose();
                }
                catch
                {
                    // 忽略释放异常
                }
                _socket = null;
            }
        }

        private void EnqueueMainThread(Action action)
        {
            if (action != null)
            {
                _mainThreadQueue.Enqueue(action);
            }
        }
    }
}
