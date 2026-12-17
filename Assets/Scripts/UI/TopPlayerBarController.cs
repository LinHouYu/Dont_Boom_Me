using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 顶部横向玩家头像栏控制器（参考 UNO 风格）：
    /// 监听服务端广播的 RoomPlayersSync 与 TurnStateSync，动态增删和更新 2~5 名玩家头像，
    /// 支持在未联机时默认隐藏，并提供 Inspector「离线预览模式」开关便于本地调试动画与排版。
    /// </summary>
    public sealed class TopPlayerBarController : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private LanNetworkClient networkClient;
        [SerializeField] private GameObject barRoot;
        [SerializeField] private Transform avatarContainer;
        [SerializeField] private PlayerAvatarItemView avatarItemPrefab;

        [Header("统一视觉微调（实时同步到所有头像项）")]
        [SerializeField, Range(1.0f, 1.35f)] private float activeTurnScale = 1.12f;
        [SerializeField] private Color turnHighlightColor = new Color(1.00f, 0.86f, 0.22f, 1f);
        [SerializeField, Range(1f, 25f)] private float animationSmoothSpeed = 10f;
        [Tooltip("可选：按 avatarIndex 替换默认头像贴图（留空则显示彩色卡通底 + 昵称首字）")]
        [SerializeField] private Sprite[] customAvatarSprites;

        [Header("离线预览模式（仅未联机时生效，方便本地调参）")]
        [SerializeField] private bool offlinePreviewMode;
        [SerializeField, Range(2, 5)] private int previewPlayerCount = 4;
        [SerializeField, Range(0, 4)] private int previewActiveSeatIndex = 1;

        private readonly Dictionary<string, PlayerAvatarItemView> _itemsByPlayerId = new();
        private readonly List<string> _orderedIds = new();

        private string _currentTurnPlayerId = string.Empty;
        private bool _isGamePlaying;
        private bool _wasPreviewMode;
        private int _lastPreviewCount = -1;
        private int _lastPreviewSeat = -1;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }
        }

        private void OnEnable()
        {
            BindNetworkEvents();
            RefreshInitialState();
        }

        private void OnDisable()
        {
            UnbindNetworkEvents();
        }

        private void Update()
        {
            bool isConnectedOnline = networkClient != null && networkClient.IsConnected && networkClient.LatestRoomPlayersSync != null;
            if (isConnectedOnline)
            {
                _wasPreviewMode = false;
                return;
            }

            if (offlinePreviewMode)
            {
                if (!_wasPreviewMode || _lastPreviewCount != previewPlayerCount || _lastPreviewSeat != previewActiveSeatIndex)
                {
                    _wasPreviewMode = true;
                    _lastPreviewCount = previewPlayerCount;
                    _lastPreviewSeat = previewActiveSeatIndex;
                    ApplyOfflinePreviewData();
                }
            }
            else if (_wasPreviewMode)
            {
                _wasPreviewMode = false;
                ClearAndHide();
            }
        }

        private void BindNetworkEvents()
        {
            if (networkClient == null)
            {
                return;
            }

            networkClient.OnRoomPlayersSynced -= HandleRoomPlayersSynced;
            networkClient.OnRoomPlayersSynced += HandleRoomPlayersSynced;

            networkClient.OnTurnStateSynced -= HandleTurnStateSynced;
            networkClient.OnTurnStateSynced += HandleTurnStateSynced;

            networkClient.OnDisconnected -= HandleDisconnected;
            networkClient.OnDisconnected += HandleDisconnected;

            networkClient.OnKicked -= HandleKicked;
            networkClient.OnKicked += HandleKicked;
        }

        private void UnbindNetworkEvents()
        {
            if (networkClient == null)
            {
                return;
            }

            networkClient.OnRoomPlayersSynced -= HandleRoomPlayersSynced;
            networkClient.OnTurnStateSynced -= HandleTurnStateSynced;
            networkClient.OnDisconnected -= HandleDisconnected;
            networkClient.OnKicked -= HandleKicked;
        }

        private void RefreshInitialState()
        {
            if (networkClient != null && networkClient.IsConnected)
            {
                if (networkClient.LatestTurnStateSync != null)
                {
                    _currentTurnPlayerId = networkClient.LatestTurnStateSync.currentPlayerId ?? string.Empty;
                    _isGamePlaying = string.Equals(networkClient.LatestTurnStateSync.roomState, "Playing", System.StringComparison.OrdinalIgnoreCase);
                }

                if (networkClient.LatestRoomPlayersSync != null)
                {
                    HandleRoomPlayersSynced(networkClient.LatestRoomPlayersSync);
                    return;
                }
            }

            if (offlinePreviewMode)
            {
                _wasPreviewMode = true;
                _lastPreviewCount = previewPlayerCount;
                _lastPreviewSeat = previewActiveSeatIndex;
                ApplyOfflinePreviewData();
            }
            else
            {
                ClearAndHide();
            }
        }

        private void HandleRoomPlayersSynced(RoomPlayersSyncPayloadDto payload)
        {
            if (payload == null || payload.players == null || payload.players.Count == 0)
            {
                ClearAndHide();
                return;
            }

            _isGamePlaying = string.Equals(payload.roomState, "Playing", System.StringComparison.OrdinalIgnoreCase);
            string localPlayerId = networkClient != null ? networkClient.PlayerId : string.Empty;
            RenderPlayerList(payload.players, localPlayerId);
        }

        private void HandleTurnStateSynced(TurnStateSyncPayloadDto payload)
        {
            if (payload == null)
            {
                return;
            }

            _isGamePlaying = string.Equals(payload.roomState, "Playing", System.StringComparison.OrdinalIgnoreCase);
            _currentTurnPlayerId = _isGamePlaying ? (payload.currentPlayerId ?? string.Empty) : string.Empty;

            foreach (var kvp in _itemsByPlayerId)
            {
                bool isTurn = _isGamePlaying && !string.IsNullOrEmpty(_currentTurnPlayerId) && kvp.Key == _currentTurnPlayerId;
                kvp.Value.SetActiveTurn(isTurn, _isGamePlaying);
            }
        }

        private void HandleDisconnected(string _)
        {
            if (offlinePreviewMode)
            {
                ApplyOfflinePreviewData();
            }
            else
            {
                ClearAndHide();
            }
        }

        private void HandleKicked(string _)
        {
            ClearAndHide();
        }

        private void RenderPlayerList(List<RoomPlayerSyncItemDto> players, string localPlayerId)
        {
            if (avatarContainer == null || avatarItemPrefab == null)
            {
                return;
            }

            if (barRoot != null && !barRoot.activeSelf)
            {
                barRoot.SetActive(true);
            }

            var sorted = new List<RoomPlayerSyncItemDto>(players);
            sorted.Sort((a, b) => a.seatIndex.CompareTo(b.seatIndex));

            var activeIds = new HashSet<string>();
            _orderedIds.Clear();

            for (int i = 0; i < sorted.Count; i++)
            {
                RoomPlayerSyncItemDto p = sorted[i];
                if (p == null || string.IsNullOrEmpty(p.playerId))
                {
                    continue;
                }

                activeIds.Add(p.playerId);
                _orderedIds.Add(p.playerId);

                if (!_itemsByPlayerId.TryGetValue(p.playerId, out PlayerAvatarItemView view) || view == null)
                {
                    view = Instantiate(avatarItemPrefab, avatarContainer);
                    view.name = $"玩家头像项_{p.playerName}";
                    _itemsByPlayerId[p.playerId] = view;
                }

                view.transform.SetSiblingIndex(i);
                view.ApplyVisualTuning(activeTurnScale, turnHighlightColor, animationSmoothSpeed, customAvatarSprites);

                bool isLocal = !string.IsNullOrEmpty(localPlayerId) && p.playerId == localPlayerId;
                bool isTurn = _isGamePlaying && !string.IsNullOrEmpty(_currentTurnPlayerId) && p.playerId == _currentTurnPlayerId;
                view.BindPlayerData(p, isLocal, isTurn, _isGamePlaying);
            }

            var toRemove = new List<string>();
            foreach (var kvp in _itemsByPlayerId)
            {
                if (!activeIds.Contains(kvp.Key))
                {
                    toRemove.Add(kvp.Key);
                }
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                string id = toRemove[i];
                if (_itemsByPlayerId.TryGetValue(id, out PlayerAvatarItemView oldView) && oldView != null)
                {
                    Destroy(oldView.gameObject);
                }
                _itemsByPlayerId.Remove(id);
            }
        }

        private void ApplyOfflinePreviewData()
        {
            int count = Mathf.Clamp(previewPlayerCount, 2, 5);
            int activeSeat = Mathf.Clamp(previewActiveSeatIndex, 0, count - 1);
            string[] sampleNames = { "阿喵", "炸弹王", "小狐狸", "拆弹手", "幸运星" };

            var mockList = new List<RoomPlayerSyncItemDto>(count);
            for (int i = 0; i < count; i++)
            {
                mockList.Add(new RoomPlayerSyncItemDto
                {
                    playerId = $"preview_{i}",
                    playerName = sampleNames[i % sampleNames.Length],
                    seatIndex = i,
                    avatarIndex = i,
                    handCount = 5 - (i % 3),
                    isAlive = i != count - 1 || count <= 2,
                    isOnline = true,
                    isSpectator = false
                });
            }

            _isGamePlaying = true;
            _currentTurnPlayerId = $"preview_{activeSeat}";
            RenderPlayerList(mockList, "preview_0");
        }

        private void ClearAndHide()
        {
            foreach (var kvp in _itemsByPlayerId)
            {
                if (kvp.Value != null)
                {
                    Destroy(kvp.Value.gameObject);
                }
            }

            _itemsByPlayerId.Clear();
            _orderedIds.Clear();
            _currentTurnPlayerId = string.Empty;
            _isGamePlaying = false;

            if (barRoot != null)
            {
                barRoot.SetActive(false);
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            LanNetworkClient client,
            GameObject root,
            Transform container,
            PlayerAvatarItemView prefab)
        {
            networkClient = client;
            barRoot = root;
            avatarContainer = container;
            avatarItemPrefab = prefab;
        }
#endif
    }
}
