using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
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

        [Header("卡通圆角 UI 贴图（可在 Inspector 替换）")]
        [SerializeField] private Sprite cartoonFrameSprite;
        [SerializeField] private Sprite roundedRectSprite;

        [Header("统一视觉微调（实时同步到所有头像项）")]
        [SerializeField, Range(1.0f, 1.35f)] private float activeTurnScale = 1.12f;
        [SerializeField] private Color turnHighlightColor = new Color(1.00f, 0.86f, 0.22f, 1f);
        [SerializeField, Range(1f, 25f)] private float animationSmoothSpeed = 10f;
        [SerializeField, Range(160f, 320f)] private float targetPromptTopOffset = 206f;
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
        private bool _isInspectionOverride;

        private bool _isTargetSelecting;
        private readonly HashSet<string> _validTargetIds = new();
        private System.Action<string> _onTargetSelected;
        private System.Action _onTargetCancelled;
        private GameObject _targetPromptRoot;
        private Text _targetPromptText;
        private CanvasGroup _barCanvasGroup;

        public bool IsTargetSelecting => _isTargetSelecting;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            EnsureBarCanvasGroup();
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
            if (_isInspectionOverride)
            {
                return;
            }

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

            SetBarVisible(true);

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

                if (_isTargetSelecting)
                {
                    view.SetTargetSelectionState(true, _validTargetIds.Contains(p.playerId), HandleTargetAvatarClicked);
                }
                else
                {
                    view.SetTargetSelectionState(false, false, null);
                }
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

        /// <summary>
        /// 进入顶部头像点选目标模式（甩锅 / 甩锅×2 / 索要 / 交换复用）。
        /// </summary>
        public void EnterTargetSelectionMode(
            string cardDisplayName,
            IEnumerable<string> validTargetIds,
            System.Action<string> onTargetSelected,
            System.Action onCancelled)
        {
            _validTargetIds.Clear();
            if (validTargetIds != null)
            {
                foreach (string id in validTargetIds)
                {
                    if (!string.IsNullOrEmpty(id))
                    {
                        _validTargetIds.Add(id);
                    }
                }
            }

            _isTargetSelecting = true;
            _onTargetSelected = onTargetSelected;
            _onTargetCancelled = onCancelled;

            foreach (var kvp in _itemsByPlayerId)
            {
                if (kvp.Value != null)
                {
                    kvp.Value.SetTargetSelectionState(true, _validTargetIds.Contains(kvp.Key), HandleTargetAvatarClicked);
                }
            }

            EnsureTargetPromptBanner();
            if (_targetPromptText != null)
            {
                _targetPromptText.text = $"打出【{cardDisplayName}】：请点击顶部高亮玩家头像选择目标";
            }
            if (_targetPromptRoot != null)
            {
                _targetPromptRoot.SetActive(true);
            }
        }

        public void ExitTargetSelectionMode(bool invokeCancel = false)
        {
            if (!_isTargetSelecting)
            {
                return;
            }

            var cancelCb = _onTargetCancelled;
            _isTargetSelecting = false;
            _validTargetIds.Clear();
            _onTargetSelected = null;
            _onTargetCancelled = null;

            foreach (var kvp in _itemsByPlayerId)
            {
                if (kvp.Value != null)
                {
                    kvp.Value.SetTargetSelectionState(false, false, null);
                }
            }

            if (_targetPromptRoot != null)
            {
                _targetPromptRoot.SetActive(false);
            }

            if (invokeCancel)
            {
                cancelCb?.Invoke();
            }
        }

        /// <summary>
        /// 供自动截图自检工具直接设置 5 人（含 bot）高亮与选目标展示状态。
        /// </summary>
        public void SetInspectionState(
            List<RoomPlayerSyncItemDto> players,
            string localPlayerId,
            string activeTurnPlayerId,
            bool targetingMode = false,
            string targetingCardName = "甩锅")
        {
            _isInspectionOverride = true;
            _isGamePlaying = true;
            _currentTurnPlayerId = activeTurnPlayerId ?? string.Empty;
            RenderPlayerList(players, localPlayerId ?? string.Empty);

            if (targetingMode)
            {
                var validTargets = new List<string>();
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        var p = players[i];
                        if (p != null && p.isAlive && !p.isSpectator && p.playerId != localPlayerId)
                        {
                            validTargets.Add(p.playerId);
                        }
                    }
                }
                EnterTargetSelectionMode(targetingCardName, validTargets, null, null);
            }
            else
            {
                ExitTargetSelectionMode(false);
            }
        }

        public void ClearInspectionState()
        {
            _isInspectionOverride = false;
            ExitTargetSelectionMode(false);
            RefreshInitialState();
        }

        private void HandleTargetAvatarClicked(string targetPlayerId)
        {
            if (!_isTargetSelecting || !_validTargetIds.Contains(targetPlayerId))
            {
                return;
            }

            var cb = _onTargetSelected;
            ExitTargetSelectionMode(false);
            cb?.Invoke(targetPlayerId);
        }

        private void EnsureTargetPromptBanner()
        {
            if (_targetPromptRoot != null || barRoot == null)
            {
                return;
            }

            Transform parent = barRoot.transform.parent != null ? barRoot.transform.parent : barRoot.transform;
            GameObject banner = new GameObject("目标选择提示", typeof(RectTransform), typeof(Image));
            banner.transform.SetParent(parent, false);
            RectTransform rt = banner.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -targetPromptTopOffset);
            rt.sizeDelta = new Vector2(700f, 52f);

            Image bg = banner.GetComponent<Image>();
            ApplyRoundedSprite(bg, cartoonFrameSprite != null ? cartoonFrameSprite : roundedRectSprite);
            bg.color = new Color(0.99f, 0.96f, 0.87f, 0.98f);

            Shadow bannerShadow = banner.AddComponent<Shadow>();
            bannerShadow.effectColor = new Color(0.14f, 0.09f, 0.05f, 0.45f);
            bannerShadow.effectDistance = new Vector2(0f, -5f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) font = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 24);

            GameObject textObj = new GameObject("提示文本", typeof(RectTransform), typeof(Text));
            textObj.transform.SetParent(banner.transform, false);
            RectTransform textRt = textObj.GetComponent<RectTransform>();
            textRt.anchorMin = new Vector2(0f, 0f);
            textRt.anchorMax = new Vector2(1f, 1f);
            textRt.offsetMin = new Vector2(24f, 4f);
            textRt.offsetMax = new Vector2(-132f, -4f);

            Text txt = textObj.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = 22;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = new Color(0.20f, 0.13f, 0.08f, 1f);

            GameObject cancelObj = new GameObject("取消目标按钮", typeof(RectTransform), typeof(Image), typeof(Button));
            cancelObj.transform.SetParent(banner.transform, false);
            RectTransform cancelRt = cancelObj.GetComponent<RectTransform>();
            cancelRt.anchorMin = new Vector2(1f, 0.5f);
            cancelRt.anchorMax = new Vector2(1f, 0.5f);
            cancelRt.pivot = new Vector2(1f, 0.5f);
            cancelRt.anchoredPosition = new Vector2(-12f, 0f);
            cancelRt.sizeDelta = new Vector2(108f, 40f);

            Image cancelBg = cancelObj.GetComponent<Image>();
            ApplyRoundedSprite(cancelBg, cartoonFrameSprite != null ? cartoonFrameSprite : roundedRectSprite);
            cancelBg.color = new Color(0.92f, 0.30f, 0.26f, 1f);
            Button cancelBtn = cancelObj.GetComponent<Button>();
            cancelBtn.targetGraphic = cancelBg;
            cancelBtn.onClick.AddListener(() => ExitTargetSelectionMode(invokeCancel: true));

            GameObject cancelLblObj = new GameObject("取消文本", typeof(RectTransform), typeof(Text));
            cancelLblObj.transform.SetParent(cancelObj.transform, false);
            RectTransform cancelLblRt = cancelLblObj.GetComponent<RectTransform>();
            cancelLblRt.anchorMin = Vector2.zero;
            cancelLblRt.anchorMax = Vector2.one;
            cancelLblRt.offsetMin = Vector2.zero;
            cancelLblRt.offsetMax = Vector2.zero;

            Text cancelTxt = cancelLblObj.GetComponent<Text>();
            cancelTxt.font = font;
            cancelTxt.fontSize = 21;
            cancelTxt.fontStyle = FontStyle.Bold;
            cancelTxt.alignment = TextAnchor.MiddleCenter;
            cancelTxt.color = Color.white;
            cancelTxt.text = "取消";
            Outline cancelTxtOutline = cancelLblObj.AddComponent<Outline>();
            cancelTxtOutline.effectColor = new Color(0.22f, 0.10f, 0.08f, 0.9f);
            cancelTxtOutline.effectDistance = new Vector2(1.5f, -1.5f);

            _targetPromptRoot = banner;
            _targetPromptText = txt;
        }

        private void ClearAndHide()
        {
            ExitTargetSelectionMode(false);
            foreach (var kvp in _itemsByPlayerId)
            {
                if (kvp.Value != null)
                {
                    if (Application.isPlaying) Destroy(kvp.Value.gameObject);
                    else DestroyImmediate(kvp.Value.gameObject);
                }
            }

            // 清理 Edit Mode 自检残留的子节点
            if (avatarContainer != null)
            {
                for (int i = avatarContainer.childCount - 1; i >= 0; i--)
                {
                    GameObject child = avatarContainer.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(child);
                    else DestroyImmediate(child);
                }
            }

            if (!Application.isPlaying && _targetPromptRoot != null)
            {
                DestroyImmediate(_targetPromptRoot);
                _targetPromptRoot = null;
                _targetPromptText = null;
            }

            _itemsByPlayerId.Clear();
            _orderedIds.Clear();
            _currentTurnPlayerId = string.Empty;
            _isGamePlaying = false;

            SetBarVisible(false);
        }

        private void EnsureBarCanvasGroup()
        {
            GameObject target = barRoot != null ? barRoot : gameObject;
            if (target == null) return;
            _barCanvasGroup = target.GetComponent<CanvasGroup>();
            if (_barCanvasGroup == null)
            {
                _barCanvasGroup = target.AddComponent<CanvasGroup>();
            }
        }

        /// <summary>
        /// 控制顶部玩家栏可见性：严禁将挂载控制器自身的 GameObject SetActive(false)，
        /// 否则会触发 OnDisable 解绑联机事件导致头像栏永远无法被网络消息唤醒。
        /// </summary>
        private void SetBarVisible(bool visible)
        {
            if (barRoot != null && barRoot != gameObject)
            {
                if (barRoot.activeSelf != visible)
                {
                    barRoot.SetActive(visible);
                }
                return;
            }

            EnsureBarCanvasGroup();
            if (_barCanvasGroup != null)
            {
                _barCanvasGroup.alpha = visible ? 1f : 0f;
                _barCanvasGroup.interactable = visible;
                _barCanvasGroup.blocksRaycasts = visible;
            }
        }

        private static void ApplyRoundedSprite(Image img, Sprite sprite)
        {
            if (img == null || sprite == null) return;
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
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
