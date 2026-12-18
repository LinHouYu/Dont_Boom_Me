using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;
using DontBoomMe.Card.Table;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 联机对局交互总控：
    /// 1) 同步服务端权威手牌（myHand）、桌面弃牌与出牌方向（顺/逆时针）；
    /// 2) 拦截联机模式下的上滑出牌与点击牌堆摸牌（含甩锅/甩锅×2/索要/交换复用顶部头像选目标）；
    /// 3) 驱动全部 14 张牌的交互弹窗（炸弹插回面板、牌堆预言面板、牌堆透视面板、索要交牌面板、胜负结算面板）。
    /// </summary>
    public sealed class OnlineMatchController : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private LanNetworkClient networkClient;
        [SerializeField] private HandLayoutController handLayout;
        [SerializeField] private CardDealFlow cardDealFlow;
        [SerializeField] private TopPlayerBarController topPlayerBar;
        [SerializeField] private LanLobbyController lanLobby;

        [Header("手牌发牌与播报微调")]
        [SerializeField, Min(0.05f)] private float onlineDealFlightDuration = 0.34f;
        [SerializeField, Range(0f, 3f)] private float onlineDealArcHeight = 1.0f;
        [SerializeField, Min(1f)] private float toastDurationSeconds = 3.2f;
        [SerializeField, Range(160f, 320f)] private float directionBadgeTopOffset = 206f;
        [SerializeField, Range(210f, 380f)] private float toastBannerTopOffset = 264f;

        [Header("卡通圆角 UI 贴图与配色（可在 Inspector 微调）")]
        [SerializeField] private Sprite cartoonFrameSprite;
        [SerializeField] private Sprite roundedRectSprite;
        [SerializeField] private Color panelBgColor = new Color(0.98f, 0.95f, 0.87f, 0.98f);
        [SerializeField] private Color panelBorderColor = new Color(0.22f, 0.14f, 0.08f, 1f);
        [SerializeField] private Color primaryBtnColor = new Color(0.24f, 0.78f, 0.38f, 1f);
        [SerializeField] private Color accentBtnColor = new Color(0.22f, 0.62f, 0.96f, 1f);
        [SerializeField] private Color dangerBtnColor = new Color(0.92f, 0.28f, 0.24f, 1f);
        [SerializeField] private Color neutralBtnColor = new Color(0.76f, 0.68f, 0.56f, 1f);
        [SerializeField] private Color darkInkColor = new Color(0.18f, 0.12f, 0.08f, 1f);

        private readonly Dictionary<string, CardDataSO> _cardDataByType = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CardView> _handByInstanceId = new();

        private Canvas _uiCanvas;
        private Font _uiFont;

        // 桌面方向与播报条
        private GameObject _directionBadgeObj;
        private Text _directionBadgeText;
        private GameObject _toastBannerObj;
        private Text _toastBannerText;
        private float _toastHideTime;

        // 5 个交互弹窗
        private GameObject _defusePanelRoot;
        private Transform _defuseButtonsContainer;

        private GameObject _prophecyPanelRoot;
        private Transform _prophecyCardsContainer;
        private readonly List<CardInstanceNetDto> _prophecyWorkingList = new();
        private bool _isInspectionPopup;

        private GameObject _seeFuturePanelRoot;
        private Text _seeFutureTitleText;
        private Transform _seeFutureCardsContainer;

        private GameObject _demandGivePanelRoot;
        private Text _demandGiveSubtitleText;
        private Transform _demandGiveCardsContainer;

        private GameObject _gameOverPanelRoot;
        private Text _gameOverTitleText;
        private Text _gameOverSummaryText;
        private Button _rematchButton;
        private RectTransform _rematchButtonRect;
        private RectTransform _returnLobbyButtonRect;

        private string _lastTopDiscardInstanceId = string.Empty;
        private string _lastPendingSignature = string.Empty;
        private bool _wasOnlinePlaying;
        private CardView _pendingTargetCard;

        public bool IsOnlineMatchActive
        {
            get
            {
                if (networkClient == null || !networkClient.IsConnected || networkClient.LatestRoomState == null)
                {
                    return false;
                }

                string state = networkClient.LatestRoomState.state;
                return string.Equals(state, "Playing", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(state, "Finished", StringComparison.OrdinalIgnoreCase);
            }
        }

        private void Awake()
        {
            if (networkClient == null) networkClient = FindAnyObjectByType<LanNetworkClient>();
            if (handLayout == null) handLayout = FindAnyObjectByType<HandLayoutController>();
            if (cardDealFlow == null) cardDealFlow = FindAnyObjectByType<CardDealFlow>();
            if (topPlayerBar == null) topPlayerBar = FindAnyObjectByType<TopPlayerBarController>(FindObjectsInactive.Include);
            if (lanLobby == null) lanLobby = FindAnyObjectByType<LanLobbyController>(FindObjectsInactive.Include);

            BuildCardDataLookup();
            EnsureInteractionUi();
        }

        private void OnEnable()
        {
            if (networkClient != null)
            {
                networkClient.OnRoomStateUpdated += HandleRoomStateUpdated;
                networkClient.OnGameEventReceived += HandleGameEventReceived;
                networkClient.OnSeeFutureReceived += HandleSeeFutureReceived;
                networkClient.OnGameOverReceived += HandleGameOverReceived;
                networkClient.OnServerError += HandleServerError;
                networkClient.OnDisconnected += HandleDisconnected;
            }
        }

        private void OnDisable()
        {
            if (networkClient != null)
            {
                networkClient.OnRoomStateUpdated -= HandleRoomStateUpdated;
                networkClient.OnGameEventReceived -= HandleGameEventReceived;
                networkClient.OnSeeFutureReceived -= HandleSeeFutureReceived;
                networkClient.OnGameOverReceived -= HandleGameOverReceived;
                networkClient.OnServerError -= HandleServerError;
                networkClient.OnDisconnected -= HandleDisconnected;
            }
        }

        private bool _shouldShowDirectionBadge;

        private void Update()
        {
            if (_toastBannerObj != null && _toastBannerObj.activeSelf && Time.unscaledTime >= _toastHideTime)
            {
                _toastBannerObj.SetActive(false);
            }

            if (_directionBadgeObj != null)
            {
                bool targeting = topPlayerBar != null && topPlayerBar.IsTargetSelecting;
                bool desiredActive = _shouldShowDirectionBadge && !targeting;
                if (_directionBadgeObj.activeSelf != desiredActive)
                {
                    _directionBadgeObj.SetActive(desiredActive);
                }
            }
        }

        // ======================== 联机手牌与牌堆交互拦截 ========================

        /// <summary>
        /// 由 CardInputHandler 在上滑出牌达到阈值时调用：
        /// 若处于联机对局则接管出牌逻辑，返回 true 表示已由联机层处理。
        /// </summary>
        public bool TryHandleOnlineCardPlay(CardView card)
        {
            if (!IsOnlineMatchActive || card == null)
            {
                return false;
            }

            RoomStatePayloadDto state = networkClient.LatestRoomState;
            if (state == null || !string.Equals(state.state, "Playing", StringComparison.OrdinalIgnoreCase))
            {
                ShowToast("对局尚未开始或已结束");
                return true;
            }

            if (state.pendingAction != null &&
                !string.IsNullOrEmpty(state.pendingAction.actionType) &&
                !string.Equals(state.pendingAction.actionType, "None", StringComparison.OrdinalIgnoreCase))
            {
                ShowToast("请先完成当前交互弹窗操作");
                return true;
            }

            if (!string.Equals(state.currentTurnPlayerId, networkClient.PlayerId, StringComparison.Ordinal))
            {
                ShowToast("当前不是你的回合，请稍候");
                return true;
            }

            string cardType = card.NetworkCardType ?? string.Empty;
            if (string.IsNullOrEmpty(card.NetworkInstanceId))
            {
                ShowToast("卡牌尚未同步，请稍候");
                return true;
            }

            if (string.Equals(cardType, "Bomb", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cardType, "Defuse", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cardType, "Revive", StringComparison.OrdinalIgnoreCase))
            {
                ShowToast($"【{GetCardChineseName(cardType)}】为被动保命牌，无需主动打出");
                return true;
            }

            if (state.isDeathmatch && string.Equals(cardType, "DrawBottom", StringComparison.OrdinalIgnoreCase))
            {
                ShowToast("残局死斗模式下禁止抽底，请打出过回合牌！");
                return true;
            }

            // 需要指定目标的牌：甩锅 / 甩锅×2 / 索要 / 交换 -> 复用顶部头像栏点选目标
            if (IsTargetableCardType(cardType))
            {
                BeginTargetSelectionForCard(card, cardType, state);
                return true;
            }

            // 非指定目标牌：直接发往服务端打出
            networkClient.PlayCard(card.NetworkInstanceId, string.Empty);
            return true;
        }

        /// <summary>
        /// 由 CardInputHandler 在点击中央牌堆时调用：联机时发送 c2s_draw_card。
        /// </summary>
        public bool TryHandleOnlineDeckDraw()
        {
            if (!IsOnlineMatchActive)
            {
                return false;
            }

            RoomStatePayloadDto state = networkClient.LatestRoomState;
            if (state == null || !string.Equals(state.state, "Playing", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.Equals(state.currentTurnPlayerId, networkClient.PlayerId, StringComparison.Ordinal))
            {
                ShowToast("还没轮到你的回合");
                return true;
            }

            if (state.isDeathmatch)
            {
                ShowToast("残局死斗模式禁止摸牌！请打出跳过/转向/甩锅");
                return true;
            }

            networkClient.DrawCard();
            return true;
        }

        private void BeginTargetSelectionForCard(CardView card, string cardType, RoomStatePayloadDto state)
        {
            var validIds = new List<string>();
            bool requireHand = string.Equals(cardType, "Demand", StringComparison.OrdinalIgnoreCase);

            if (state.players != null)
            {
                for (int i = 0; i < state.players.Count; i++)
                {
                    PlayerPublicNetDto p = state.players[i];
                    if (p == null || !p.isAlive || p.isSpectator || p.playerId == networkClient.PlayerId)
                    {
                        continue;
                    }

                    if (requireHand && p.handCount <= 0)
                    {
                        continue;
                    }

                    validIds.Add(p.playerId);
                }
            }

            if (validIds.Count == 0)
            {
                ShowToast(requireHand ? "没有持有手牌的可索要目标" : "没有可选的存活目标玩家");
                return;
            }

            _pendingTargetCard = card;
            if (topPlayerBar != null)
            {
                topPlayerBar.EnterTargetSelectionMode(
                    GetCardChineseName(cardType),
                    validIds,
                    targetPlayerId =>
                    {
                        if (_pendingTargetCard != null)
                        {
                            string instId = _pendingTargetCard.NetworkInstanceId;
                            _pendingTargetCard = null;
                            networkClient.PlayCard(instId, targetPlayerId);
                        }
                    },
                    () =>
                    {
                        _pendingTargetCard = null;
                        ShowToast("已取消出牌");
                    });
            }
            else
            {
                // 兜底：无顶部栏时直接选第一个合法目标
                networkClient.PlayCard(card.NetworkInstanceId, validIds[0]);
            }
        }

        // ======================== 服务端事件处理 ========================

        private void HandleRoomStateUpdated(RoomStatePayloadDto state)
        {
            if (state == null)
            {
                return;
            }

            bool isPlaying = string.Equals(state.state, "Playing", StringComparison.OrdinalIgnoreCase);
            bool isFinished = string.Equals(state.state, "Finished", StringComparison.OrdinalIgnoreCase);

            if (isPlaying || isFinished)
            {
                if (!_wasOnlinePlaying)
                {
                    _wasOnlinePlaying = true;
                    _lastTopDiscardInstanceId = string.Empty;
                    _lastPendingSignature = string.Empty;
                    cardDealFlow?.CancelOpeningDeal();
                    cardDealFlow?.PlayPile?.ClearPile();
                    if (_gameOverPanelRoot != null) _gameOverPanelRoot.SetActive(false);
                }

                SyncOnlineHand(state.myHand);
                SyncTopDiscardVisual(state.topDiscardCard);
                SyncPendingActionPopup(state);

                if (isFinished)
                {
                    HideMatchBanners();
                    if (_gameOverPanelRoot == null || !_gameOverPanelRoot.activeSelf)
                    {
                        string winnerName = ResolvePlayerName(state, state.winnerPlayerId);
                        ShowGameOverPopup(winnerName, state.isDeathmatch, $"对局结束！胜利者：{winnerName}", state.hostPlayerId == networkClient.PlayerId);
                    }
                }
                else
                {
                    UpdateDirectionBadge(state);
                }
            }
            else
            {
                _wasOnlinePlaying = false;
                HideAllPopups();
                HideMatchBanners();
            }
        }

        private void HandleGameEventReceived(GameEventPayloadDto ev)
        {
            if (ev == null || string.IsNullOrWhiteSpace(ev.summary))
            {
                return;
            }

            // 对局已结束或结算面板已展示时，不再弹出残留的局内播报条
            if (_gameOverPanelRoot != null && _gameOverPanelRoot.activeSelf)
            {
                return;
            }
            if (networkClient != null && networkClient.LatestRoomState != null &&
                string.Equals(networkClient.LatestRoomState.state, "Finished", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ShowToast(ev.summary);
        }

        private void HandleSeeFutureReceived(SeeFuturePayloadDto payload)
        {
            if (payload == null || payload.cards == null)
            {
                return;
            }

            ShowSeeFuturePopup(payload.cards, payload.fromBottom);
        }

        private void HandleGameOverReceived(GameOverPayloadDto payload)
        {
            if (payload == null)
            {
                return;
            }

            bool isHost = networkClient != null &&
                          networkClient.LatestRoomState != null &&
                          networkClient.LatestRoomState.hostPlayerId == networkClient.PlayerId;
            ShowGameOverPopup(payload.winnerName, payload.isDeathmatch, payload.summary, isHost);
        }

        private void HandleServerError(ErrorPayloadDto err)
        {
            if (err != null && !string.IsNullOrWhiteSpace(err.message))
            {
                ShowToast($"提示：{err.message}");
            }
        }

        private void HandleDisconnected(string _)
        {
            _wasOnlinePlaying = false;
            HideAllPopups();
            HideMatchBanners();
        }

        // ======================== 3D 手牌与桌面同步 ========================

        private void SyncOnlineHand(List<CardInstanceNetDto> serverHand)
        {
            if (handLayout == null)
            {
                return;
            }

            var targetIds = new HashSet<string>();
            if (serverHand != null)
            {
                for (int i = 0; i < serverHand.Count; i++)
                {
                    if (serverHand[i] != null && !string.IsNullOrEmpty(serverHand[i].instanceId))
                    {
                        targetIds.Add(serverHand[i].instanceId);
                    }
                }
            }

            // 1) 移除服务端已不存在的手牌（包括离线开局生成的无 NetworkInstanceId 卡牌）
            var activeCopy = new List<CardView>(handLayout.ActiveCards);
            for (int i = 0; i < activeCopy.Count; i++)
            {
                CardView cv = activeCopy[i];
                if (cv == null) continue;
                if (string.IsNullOrEmpty(cv.NetworkInstanceId) || !targetIds.Contains(cv.NetworkInstanceId))
                {
                    if (!string.IsNullOrEmpty(cv.NetworkInstanceId))
                    {
                        _handByInstanceId.Remove(cv.NetworkInstanceId);
                    }
                    handLayout.RemoveCard(cv);
                    Destroy(cv.gameObject);
                }
            }

            // 2) 新增服务端下发的新手牌（从中央牌堆平滑飞入）
            if (serverHand == null)
            {
                return;
            }

            DeckPileController deckPile = cardDealFlow != null ? cardDealFlow.DeckPile : null;
            for (int i = 0; i < serverHand.Count; i++)
            {
                CardInstanceNetDto dto = serverHand[i];
                if (dto == null || string.IsNullOrEmpty(dto.instanceId)) continue;
                if (_handByInstanceId.ContainsKey(dto.instanceId)) continue;

                CardDataSO data = ResolveCardData(dto.cardType);
                CardView spawned;
                if (deckPile != null)
                {
                    deckPile.GetTopCardWorldPose(out Vector3 spawnPos, out Quaternion spawnRot);
                    spawned = handLayout.AddCardFromWorldPose(data, spawnPos, spawnRot, onlineDealFlightDuration, onlineDealArcHeight);
                }
                else
                {
                    spawned = handLayout.AddCard(data, refresh: true);
                }

                if (spawned != null)
                {
                    spawned.NetworkInstanceId = dto.instanceId;
                    spawned.NetworkCardType = dto.cardType ?? string.Empty;
                    _handByInstanceId[dto.instanceId] = spawned;
                }
            }
        }

        private void SyncTopDiscardVisual(CardInstanceNetDto topDiscard)
        {
            if (topDiscard == null || string.IsNullOrEmpty(topDiscard.instanceId))
            {
                return;
            }

            if (topDiscard.instanceId == _lastTopDiscardInstanceId)
            {
                return;
            }

            _lastTopDiscardInstanceId = topDiscard.instanceId;
            if (cardDealFlow == null || cardDealFlow.PlayPile == null || handLayout == null)
            {
                return;
            }

            CardDataSO data = ResolveCardData(topDiscard.cardType);
            if (data == null)
            {
                return;
            }

            // 在左侧出牌区平滑生成一张正面朝上的弃牌视觉
            cardDealFlow.PlayPile.ReserveNextLandingPose(out Vector3 targetPos, out Quaternion targetRot);
            CardView visualCard = handLayout.AddCard(data, refresh: false);
            if (visualCard != null)
            {
                handLayout.RemoveCard(visualCard);
                visualCard.transform.position = targetPos;
                visualCard.transform.rotation = targetRot;
                cardDealFlow.PlayPile.RegisterPlayedCard(visualCard);
            }
        }

        private void UpdateDirectionBadge(RoomStatePayloadDto state)
        {
            if (_directionBadgeObj == null || _directionBadgeText == null)
            {
                return;
            }

            bool isPlaying = string.Equals(state.state, "Playing", StringComparison.OrdinalIgnoreCase);
            _shouldShowDirectionBadge = isPlaying;
            bool targeting = topPlayerBar != null && topPlayerBar.IsTargetSelecting;
            _directionBadgeObj.SetActive(isPlaying && !targeting);
            if (!isPlaying) return;

            string dirStr = state.direction >= 0 ? "顺时针 ↻" : "逆时针 ↺";
            string turnInfo = state.turnsRemaining > 1 ? $"  |  连续摸 {state.turnsRemaining} 次" : string.Empty;
            string modeTag = state.isDeathmatch ? "  |  残局死斗" : string.Empty;
            _directionBadgeText.text = $"{dirStr}{turnInfo}{modeTag}";
        }

        private void SyncPendingActionPopup(RoomStatePayloadDto state)
        {
            if (_isInspectionPopup)
            {
                return;
            }

            PendingActionNetDto pending = state.pendingAction;
            string myId = networkClient != null ? networkClient.PlayerId : string.Empty;
            bool isForMe = pending != null &&
                           !string.IsNullOrEmpty(pending.actionType) &&
                           !string.Equals(pending.actionType, "None", StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(pending.actorPlayerId, myId, StringComparison.Ordinal);

            if (!isForMe)
            {
                _lastPendingSignature = string.Empty;
                if (_defusePanelRoot != null) _defusePanelRoot.SetActive(false);
                if (_prophecyPanelRoot != null) _prophecyPanelRoot.SetActive(false);
                if (_demandGivePanelRoot != null) _demandGivePanelRoot.SetActive(false);
                return;
            }

            string sig = $"{pending.actionType}_{pending.deadlineUtcMs}_{pending.sourcePlayerId}";
            if (sig == _lastPendingSignature)
            {
                return;
            }
            _lastPendingSignature = sig;

            if (string.Equals(pending.actionType, "DefuseInsertBomb", StringComparison.OrdinalIgnoreCase))
            {
                ShowDefuseInsertPopup(state.deckCount);
            }
            else if (string.Equals(pending.actionType, "ProphecyReorder", StringComparison.OrdinalIgnoreCase))
            {
                ShowProphecyPopup(pending.previewCards);
            }
            else if (string.Equals(pending.actionType, "DemandGiveCard", StringComparison.OrdinalIgnoreCase))
            {
                string requesterName = ResolvePlayerName(state, pending.sourcePlayerId);
                ShowDemandGivePopup(requesterName, state.myHand);
            }
        }

        // ======================== 5 个交互弹窗展示 ========================

        private void ShowDefuseInsertPopup(int deckCount)
        {
            EnsureInteractionUi();
            ClearChildren(_defuseButtonsContainer);

            int safeDeck = Mathf.Max(0, deckCount);
            AddPopupActionButton(_defuseButtonsContainer, "插回牌堆顶 第 1 张（下家必中）", dangerBtnColor, () =>
            {
                _defusePanelRoot.SetActive(false);
                networkClient.SubmitDefuseInsert(0);
            });
            AddPopupActionButton(_defuseButtonsContainer, "插回牌堆顶 第 2 张", accentBtnColor, () =>
            {
                _defusePanelRoot.SetActive(false);
                networkClient.SubmitDefuseInsert(Mathf.Min(1, safeDeck));
            });
            AddPopupActionButton(_defuseButtonsContainer, "插回牌堆顶 第 3 张", accentBtnColor, () =>
            {
                _defusePanelRoot.SetActive(false);
                networkClient.SubmitDefuseInsert(Mathf.Min(2, safeDeck));
            });
            AddPopupActionButton(_defuseButtonsContainer, $"插回牌堆最底部（第 {safeDeck + 1} 张）", primaryBtnColor, () =>
            {
                _defusePanelRoot.SetActive(false);
                networkClient.SubmitDefuseInsert(safeDeck);
            });
            AddPopupActionButton(_defuseButtonsContainer, "随机位置插回", neutralBtnColor, () =>
            {
                _defusePanelRoot.SetActive(false);
                networkClient.SubmitDefuseInsert(UnityEngine.Random.Range(0, safeDeck + 1));
            });

            _defusePanelRoot.SetActive(true);
        }

        private void ShowProphecyPopup(List<CardInstanceNetDto> previewCards)
        {
            EnsureInteractionUi();
            _prophecyWorkingList.Clear();
            if (previewCards != null)
            {
                for (int i = 0; i < previewCards.Count; i++)
                {
                    if (previewCards[i] != null)
                    {
                        _prophecyWorkingList.Add(previewCards[i]);
                    }
                }
            }

            RebuildProphecyCardsUI();
            _prophecyPanelRoot.SetActive(true);
        }

        private void RebuildProphecyCardsUI()
        {
            ClearChildren(_prophecyCardsContainer);
            for (int i = 0; i < _prophecyWorkingList.Count; i++)
            {
                int idx = i;
                CardInstanceNetDto card = _prophecyWorkingList[i];
                CreatePreviewCardSlot(_prophecyCardsContainer, card, $"第 {i + 1} 张（{(i == 0 ? "最先摸" : "后续")}）", allowReorder: true,
                    onMoveLeft: idx > 0 ? () =>
                    {
                        (_prophecyWorkingList[idx - 1], _prophecyWorkingList[idx]) = (_prophecyWorkingList[idx], _prophecyWorkingList[idx - 1]);
                        RebuildProphecyCardsUI();
                    } : null,
                    onMoveRight: idx < _prophecyWorkingList.Count - 1 ? () =>
                    {
                        (_prophecyWorkingList[idx + 1], _prophecyWorkingList[idx]) = (_prophecyWorkingList[idx], _prophecyWorkingList[idx + 1]);
                        RebuildProphecyCardsUI();
                    } : null);
            }
        }

        private void ConfirmProphecyOrder()
        {
            var ids = new List<string>(_prophecyWorkingList.Count);
            for (int i = 0; i < _prophecyWorkingList.Count; i++)
            {
                ids.Add(_prophecyWorkingList[i].instanceId);
            }

            _prophecyPanelRoot.SetActive(false);
            if (!_isInspectionPopup && networkClient != null && networkClient.IsConnected)
            {
                networkClient.SubmitProphecyReorder(ids);
            }
        }

        private void ShowSeeFuturePopup(List<CardInstanceNetDto> cards, bool fromBottom)
        {
            EnsureInteractionUi();
            if (_seeFutureTitleText != null)
            {
                _seeFutureTitleText.text = fromBottom ? "牌堆底透视（仅查看）" : "牌堆顶透视（仅查看）";
            }

            ClearChildren(_seeFutureCardsContainer);
            if (cards != null)
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    string orderLabel = fromBottom ? $"倒数第 {i + 1} 张" : $"牌顶第 {i + 1} 张";
                    CreatePreviewCardSlot(_seeFutureCardsContainer, cards[i], orderLabel, allowReorder: false, null, null);
                }
            }

            _seeFuturePanelRoot.SetActive(true);
        }

        private void ShowDemandGivePopup(string requesterName, List<CardInstanceNetDto> myHand)
        {
            EnsureInteractionUi();
            if (_demandGiveSubtitleText != null)
            {
                _demandGiveSubtitleText.text = $"{requesterName} 对你打出了【索要】，请选择 1 张手牌交出：";
            }

            ClearChildren(_demandGiveCardsContainer);
            if (myHand != null)
            {
                for (int i = 0; i < myHand.Count; i++)
                {
                    CardInstanceNetDto c = myHand[i];
                    if (c == null) continue;
                    string capturedId = c.instanceId;
                    AddPopupActionButton(_demandGiveCardsContainer, GetCardChineseName(c.cardType), accentBtnColor, () =>
                    {
                        _demandGivePanelRoot.SetActive(false);
                        networkClient.SubmitDemandGive(capturedId);
                    });
                }
            }

            _demandGivePanelRoot.SetActive(true);
        }

        private void ShowGameOverPopup(string winnerName, bool isDeathmatch, string summary, bool canRematch)
        {
            EnsureInteractionUi();
            HideMatchBanners();
            if (_defusePanelRoot != null) _defusePanelRoot.SetActive(false);
            if (_prophecyPanelRoot != null) _prophecyPanelRoot.SetActive(false);
            if (_seeFuturePanelRoot != null) _seeFuturePanelRoot.SetActive(false);
            if (_demandGivePanelRoot != null) _demandGivePanelRoot.SetActive(false);

            if (_gameOverTitleText != null)
            {
                _gameOverTitleText.text = isDeathmatch ? "残局死斗结算" : "对局结束";
            }

            if (_gameOverSummaryText != null)
            {
                _gameOverSummaryText.text = string.IsNullOrWhiteSpace(summary)
                    ? $"最终胜者：{winnerName}"
                    : summary;
            }

            if (_rematchButton != null)
            {
                _rematchButton.gameObject.SetActive(canRematch);
            }

            if (_rematchButtonRect != null && _returnLobbyButtonRect != null)
            {
                _rematchButtonRect.anchoredPosition = new Vector2(-135f, 24f);
                _returnLobbyButtonRect.anchoredPosition = canRematch ? new Vector2(135f, 24f) : new Vector2(0f, 24f);
            }

            _gameOverPanelRoot.SetActive(true);
        }

        private void HideMatchBanners()
        {
            _shouldShowDirectionBadge = false;
            topPlayerBar?.ExitTargetSelectionMode(false);
            if (_directionBadgeObj != null)
            {
                _directionBadgeObj.SetActive(false);
            }
            if (_toastBannerObj != null)
            {
                _toastBannerObj.SetActive(false);
            }
            _toastHideTime = 0f;
        }

        private void ClearOnlineTableVisuals()
        {
            _lastTopDiscardInstanceId = string.Empty;
            _lastPendingSignature = string.Empty;
            _pendingTargetCard = null;
            _handByInstanceId.Clear();

            if (handLayout != null)
            {
                var activeCopy = new List<CardView>(handLayout.ActiveCards);
                for (int i = 0; i < activeCopy.Count; i++)
                {
                    CardView cv = activeCopy[i];
                    if (cv == null) continue;
                    handLayout.RemoveCard(cv);
                    Destroy(cv.gameObject);
                }
            }

            cardDealFlow?.CancelOpeningDeal();
            cardDealFlow?.PlayPile?.ClearPile();
        }

        // ======================== 视觉自检辅助接口 ========================

        public void ShowInspectionProphecyPopup()
        {
            _isInspectionPopup = true;
            var mockCards = new List<CardInstanceNetDto>
            {
                new() { instanceId = "mock_1", cardType = "Bomb" },
                new() { instanceId = "mock_2", cardType = "Skip" },
                new() { instanceId = "mock_3", cardType = "Defuse" }
            };
            ShowProphecyPopup(mockCards);
        }

        public void ShowInspectionMatchBanners(string directionLabel, string toastMessage)
        {
            EnsureInteractionUi();
            _shouldShowDirectionBadge = !string.IsNullOrEmpty(directionLabel);
            if (_directionBadgeObj != null && _directionBadgeText != null)
            {
                _directionBadgeText.text = directionLabel ?? string.Empty;
                bool targeting = topPlayerBar != null && topPlayerBar.IsTargetSelecting;
                _directionBadgeObj.SetActive(_shouldShowDirectionBadge && !targeting);
            }

            if (!string.IsNullOrEmpty(toastMessage))
            {
                ShowToast(toastMessage);
            }
        }

        public void HideInspectionPopups()
        {
            _isInspectionPopup = false;
            HideAllPopups();
            HideMatchBanners();
        }

        private void HideAllPopups()
        {
            if (_defusePanelRoot != null) _defusePanelRoot.SetActive(false);
            if (_prophecyPanelRoot != null) _prophecyPanelRoot.SetActive(false);
            if (_seeFuturePanelRoot != null) _seeFuturePanelRoot.SetActive(false);
            if (_demandGivePanelRoot != null) _demandGivePanelRoot.SetActive(false);
            if (_gameOverPanelRoot != null) _gameOverPanelRoot.SetActive(false);
        }

        // ======================== 运行时卡通 UI 构建 ========================

        private void EnsureInteractionUi()
        {
            if (_uiCanvas != null)
            {
                return;
            }

            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_uiFont == null)
            {
                _uiFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 24);
            }

            GameObject canvasObj = new GameObject("对局交互画布", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObj.transform.SetParent(transform, false);
            _uiCanvas = canvasObj.GetComponent<Canvas>();
            _uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _uiCanvas.sortingOrder = 160;

            CanvasScaler scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            BuildDirectionAndToastUI(canvasObj.transform);
            BuildDefusePanel(canvasObj.transform);
            BuildProphecyPanel(canvasObj.transform);
            BuildSeeFuturePanel(canvasObj.transform);
            BuildDemandGivePanel(canvasObj.transform);
            BuildGameOverPanel(canvasObj.transform);
        }

        private void BuildDirectionAndToastUI(Transform parent)
        {
            Sprite badgeSprite = ResolveFrameSprite();

            _directionBadgeObj = new GameObject("出牌方向提示", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            _directionBadgeObj.transform.SetParent(parent, false);
            RectTransform dirRt = _directionBadgeObj.GetComponent<RectTransform>();
            dirRt.anchorMin = new Vector2(0.5f, 1f);
            dirRt.anchorMax = new Vector2(0.5f, 1f);
            dirRt.pivot = new Vector2(0.5f, 1f);
            dirRt.anchoredPosition = new Vector2(0f, -directionBadgeTopOffset);
            dirRt.sizeDelta = new Vector2(200f, 42f);

            HorizontalLayoutGroup dirLayout = _directionBadgeObj.GetComponent<HorizontalLayoutGroup>();
            dirLayout.padding = new RectOffset(28, 28, 6, 6);
            dirLayout.childAlignment = TextAnchor.MiddleCenter;
            dirLayout.childControlWidth = true;
            dirLayout.childControlHeight = false;
            dirLayout.childForceExpandWidth = false;
            dirLayout.childForceExpandHeight = false;

            ContentSizeFitter dirFitter = _directionBadgeObj.GetComponent<ContentSizeFitter>();
            dirFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            dirFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            Image dirBg = _directionBadgeObj.GetComponent<Image>();
            ApplyRoundedSprite(dirBg, badgeSprite);
            dirBg.color = new Color(0.98f, 0.94f, 0.84f, 0.95f);
            Shadow dirShadow = _directionBadgeObj.AddComponent<Shadow>();
            dirShadow.effectColor = new Color(0.14f, 0.09f, 0.05f, 0.42f);
            dirShadow.effectDistance = new Vector2(0f, -4f);

            _directionBadgeText = CreateText(_directionBadgeObj.transform, "方向文本", "顺时针 ↻", 20, darkInkColor, TextAnchor.MiddleCenter);
            _directionBadgeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            LayoutElement dirTextLe = _directionBadgeText.gameObject.AddComponent<LayoutElement>();
            dirTextLe.minWidth = 136f;
            dirTextLe.preferredHeight = 30f;
            _directionBadgeObj.SetActive(false);

            _toastBannerObj = new GameObject("对局播报条", typeof(RectTransform), typeof(Image));
            _toastBannerObj.transform.SetParent(parent, false);
            RectTransform toastRt = _toastBannerObj.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 1f);
            toastRt.anchorMax = new Vector2(0.5f, 1f);
            toastRt.pivot = new Vector2(0.5f, 1f);
            toastRt.anchoredPosition = new Vector2(0f, -toastBannerTopOffset);
            toastRt.sizeDelta = new Vector2(720f, 48f);
            Image toastBg = _toastBannerObj.GetComponent<Image>();
            ApplyRoundedSprite(toastBg, badgeSprite);
            toastBg.color = new Color(0.99f, 0.95f, 0.82f, 0.97f);
            Shadow toastShadow = _toastBannerObj.AddComponent<Shadow>();
            toastShadow.effectColor = new Color(0.14f, 0.09f, 0.05f, 0.45f);
            toastShadow.effectDistance = new Vector2(0f, -5f);

            _toastBannerText = CreateText(_toastBannerObj.transform, "播报文本", "", 21, darkInkColor, TextAnchor.MiddleCenter);
            _toastBannerText.resizeTextForBestFit = true;
            _toastBannerText.resizeTextMinSize = 14;
            _toastBannerText.resizeTextMaxSize = 21;
            _toastBannerText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _toastBannerText.verticalOverflow = VerticalWrapMode.Truncate;
            RectTransform toastTxtRt = _toastBannerText.rectTransform;
            toastTxtRt.anchorMin = Vector2.zero;
            toastTxtRt.anchorMax = Vector2.one;
            toastTxtRt.offsetMin = new Vector2(24f, 4f);
            toastTxtRt.offsetMax = new Vector2(-24f, -4f);
            _toastBannerObj.SetActive(false);
        }

        private void BuildDefusePanel(Transform parent)
        {
            _defusePanelRoot = CreateModalFrame(parent, "炸弹插回面板", "拆弹成功！选择炸弹插回位置", 720f, 520f, out Transform body);
            VerticalLayoutGroup vlg = body.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.padding = new RectOffset(28, 28, 12, 16);
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            _defuseButtonsContainer = body;
            _defusePanelRoot.SetActive(false);
        }

        private void BuildProphecyPanel(Transform parent)
        {
            _prophecyPanelRoot = CreateModalFrame(parent, "牌堆预言面板", "预言：查看并重排牌堆顶（左=最先摸）", 880f, 520f, out Transform body);

            GameObject rowObj = new GameObject("预言卡牌行", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            rowObj.transform.SetParent(body, false);
            RectTransform rowRt = rowObj.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 0.22f);
            rowRt.anchorMax = new Vector2(1f, 0.96f);
            rowRt.offsetMin = new Vector2(24f, 8f);
            rowRt.offsetMax = new Vector2(-24f, -8f);
            HorizontalLayoutGroup hlg = rowObj.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            _prophecyCardsContainer = rowObj.transform;

            GameObject confirmBtn = CreateButton(body, "确认重排按钮", "确认顺序", primaryBtnColor, ConfirmProphecyOrder);
            RectTransform btnRt = confirmBtn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0.5f, 0f);
            btnRt.anchorMax = new Vector2(0.5f, 0f);
            btnRt.pivot = new Vector2(0.5f, 0f);
            btnRt.anchoredPosition = new Vector2(0f, 18f);
            btnRt.sizeDelta = new Vector2(260f, 60f);

            _prophecyPanelRoot.SetActive(false);
        }

        private void BuildSeeFuturePanel(Transform parent)
        {
            _seeFuturePanelRoot = CreateModalFrame(parent, "牌堆透视面板", "牌堆顶透视（仅查看）", 860f, 480f, out Transform body, out _seeFutureTitleText);

            GameObject rowObj = new GameObject("透视卡牌行", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            rowObj.transform.SetParent(body, false);
            RectTransform rowRt = rowObj.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 0.22f);
            rowRt.anchorMax = new Vector2(1f, 0.96f);
            rowRt.offsetMin = new Vector2(24f, 8f);
            rowRt.offsetMax = new Vector2(-24f, -8f);
            HorizontalLayoutGroup hlg = rowObj.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            _seeFutureCardsContainer = rowObj.transform;

            GameObject closeBtn = CreateButton(body, "关闭透视按钮", "知道了", accentBtnColor, () => _seeFuturePanelRoot.SetActive(false));
            RectTransform btnRt = closeBtn.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0.5f, 0f);
            btnRt.anchorMax = new Vector2(0.5f, 0f);
            btnRt.pivot = new Vector2(0.5f, 0f);
            btnRt.anchoredPosition = new Vector2(0f, 18f);
            btnRt.sizeDelta = new Vector2(240f, 58f);

            _seeFuturePanelRoot.SetActive(false);
        }

        private void BuildDemandGivePanel(Transform parent)
        {
            _demandGivePanelRoot = CreateModalFrame(parent, "索要交牌面板", "回应索要", 740f, 520f, out Transform body);
            _demandGiveSubtitleText = CreateText(body, "索要说明", "请选择 1 张手牌交出：", 24, darkInkColor, TextAnchor.MiddleCenter);
            RectTransform subRt = _demandGiveSubtitleText.rectTransform;
            subRt.anchorMin = new Vector2(0f, 1f);
            subRt.anchorMax = new Vector2(1f, 1f);
            subRt.pivot = new Vector2(0.5f, 1f);
            subRt.anchoredPosition = new Vector2(0f, -6f);
            subRt.sizeDelta = new Vector2(-40f, 44f);

            GameObject listObj = new GameObject("交牌按钮列表", typeof(RectTransform), typeof(VerticalLayoutGroup));
            listObj.transform.SetParent(body, false);
            RectTransform listRt = listObj.GetComponent<RectTransform>();
            listRt.anchorMin = new Vector2(0f, 0f);
            listRt.anchorMax = new Vector2(1f, 1f);
            listRt.offsetMin = new Vector2(28f, 18f);
            listRt.offsetMax = new Vector2(-28f, -56f);
            VerticalLayoutGroup vlg = listObj.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            _demandGiveCardsContainer = listObj.transform;

            _demandGivePanelRoot.SetActive(false);
        }

        private void BuildGameOverPanel(Transform parent)
        {
            _gameOverPanelRoot = CreateModalFrame(parent, "胜负结算面板", "对局结束", 680f, 380f, out Transform body, out _gameOverTitleText);
            _gameOverSummaryText = CreateText(body, "胜者说明", "", 30, darkInkColor, TextAnchor.MiddleCenter);
            RectTransform sumRt = _gameOverSummaryText.rectTransform;
            sumRt.anchorMin = new Vector2(0f, 0.36f);
            sumRt.anchorMax = new Vector2(1f, 0.92f);
            sumRt.offsetMin = new Vector2(28f, 0f);
            sumRt.offsetMax = new Vector2(-28f, 0f);

            GameObject rematchObj = CreateButton(body, "再来一局按钮", "再来一局", primaryBtnColor, () =>
            {
                _gameOverPanelRoot.SetActive(false);
                HideMatchBanners();
                networkClient?.StartGame();
            });
            RectTransform rematchRt = rematchObj.GetComponent<RectTransform>();
            rematchRt.anchorMin = new Vector2(0.5f, 0f);
            rematchRt.anchorMax = new Vector2(0.5f, 0f);
            rematchRt.pivot = new Vector2(0.5f, 0f);
            rematchRt.anchoredPosition = new Vector2(-135f, 24f);
            rematchRt.sizeDelta = new Vector2(220f, 62f);
            _rematchButton = rematchObj.GetComponent<Button>();
            _rematchButtonRect = rematchRt;

            GameObject lobbyObj = CreateButton(body, "返回大厅按钮", "返回大厅", neutralBtnColor, () =>
            {
                _gameOverPanelRoot.SetActive(false);
                _wasOnlinePlaying = false;
                HideMatchBanners();
                ClearOnlineTableVisuals();
                lanLobby?.OpenLobby(FindAnyObjectByType<PauseMenuController>(FindObjectsInactive.Include));
            });
            RectTransform lobbyRt = lobbyObj.GetComponent<RectTransform>();
            lobbyRt.anchorMin = new Vector2(0.5f, 0f);
            lobbyRt.anchorMax = new Vector2(0.5f, 0f);
            lobbyRt.pivot = new Vector2(0.5f, 0f);
            lobbyRt.anchoredPosition = new Vector2(135f, 24f);
            lobbyRt.sizeDelta = new Vector2(220f, 62f);
            _returnLobbyButtonRect = lobbyRt;

            _gameOverPanelRoot.SetActive(false);
        }

        private void CreatePreviewCardSlot(
            Transform parent,
            CardInstanceNetDto card,
            string orderCaption,
            bool allowReorder,
            Action onMoveLeft,
            Action onMoveRight)
        {
            GameObject slot = new GameObject($"预览卡牌_{card.cardType}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            slot.transform.SetParent(parent, false);
            float slotHeight = allowReorder ? 305f : 270f;
            RectTransform slotRt = slot.GetComponent<RectTransform>();
            slotRt.sizeDelta = new Vector2(220f, slotHeight);
            LayoutElement le = slot.GetComponent<LayoutElement>();
            le.preferredWidth = 220f;
            le.preferredHeight = slotHeight;

            Image bg = slot.GetComponent<Image>();
            ApplyRoundedSprite(bg, ResolveFrameSprite());
            bg.color = new Color(0.96f, 0.92f, 0.82f, 1f);
            Shadow slotShadow = slot.AddComponent<Shadow>();
            slotShadow.effectColor = new Color(0.18f, 0.12f, 0.06f, 0.35f);
            slotShadow.effectDistance = new Vector2(0f, -5f);

            Text cap = CreateText(slot.transform, "顺位标签", orderCaption, 18, darkInkColor, TextAnchor.MiddleCenter);
            RectTransform capRt = cap.rectTransform;
            capRt.anchorMin = new Vector2(0f, 1f);
            capRt.anchorMax = new Vector2(1f, 1f);
            capRt.pivot = new Vector2(0.5f, 1f);
            capRt.anchoredPosition = new Vector2(0f, -6f);
            capRt.sizeDelta = new Vector2(-12f, 28f);

            CardDataSO data = ResolveCardData(card.cardType);
            GameObject imgObj = new GameObject("牌面贴图", typeof(RectTransform), typeof(RawImage));
            imgObj.transform.SetParent(slot.transform, false);
            RectTransform imgRt = imgObj.GetComponent<RectTransform>();
            imgRt.anchorMin = new Vector2(0.5f, 1f);
            imgRt.anchorMax = new Vector2(0.5f, 1f);
            imgRt.pivot = new Vector2(0.5f, 1f);
            imgRt.anchoredPosition = new Vector2(0f, -38f);
            imgRt.sizeDelta = new Vector2(132f, 176f);
            RawImage raw = imgObj.GetComponent<RawImage>();
            if (data != null && data.FrontTexture != null)
            {
                raw.texture = data.FrontTexture;
                raw.color = Color.white;
            }
            else
            {
                raw.color = string.Equals(card.cardType, "Bomb", StringComparison.OrdinalIgnoreCase)
                    ? dangerBtnColor
                    : accentBtnColor;
            }

            Text nameTxt = CreateText(slot.transform, "牌名文本", GetCardChineseName(card.cardType), 22, darkInkColor, TextAnchor.MiddleCenter);
            RectTransform nameRt = nameTxt.rectTransform;
            nameRt.anchorMin = new Vector2(0f, 0f);
            nameRt.anchorMax = new Vector2(1f, 0f);
            nameRt.pivot = new Vector2(0.5f, 0f);
            nameRt.anchoredPosition = new Vector2(0f, allowReorder ? 46f : 12f);
            nameRt.sizeDelta = new Vector2(-12f, 32f);

            if (allowReorder)
            {
                if (onMoveLeft != null)
                {
                    GameObject lBtn = CreateButton(slot.transform, "左移按钮", "← 左移", accentBtnColor, onMoveLeft);
                    RectTransform lRt = lBtn.GetComponent<RectTransform>();
                    lRt.anchorMin = new Vector2(0f, 0f);
                    lRt.anchorMax = new Vector2(0f, 0f);
                    lRt.pivot = new Vector2(0f, 0f);
                    lRt.anchoredPosition = new Vector2(10f, 8f);
                    lRt.sizeDelta = new Vector2(94f, 34f);
                }

                if (onMoveRight != null)
                {
                    GameObject rBtn = CreateButton(slot.transform, "右移按钮", "右移 →", accentBtnColor, onMoveRight);
                    RectTransform rRt = rBtn.GetComponent<RectTransform>();
                    rRt.anchorMin = new Vector2(1f, 0f);
                    rRt.anchorMax = new Vector2(1f, 0f);
                    rRt.pivot = new Vector2(1f, 0f);
                    rRt.anchoredPosition = new Vector2(-10f, 8f);
                    rRt.sizeDelta = new Vector2(94f, 34f);
                }
            }
        }

        private GameObject CreateModalFrame(Transform parent, string rootName, string title, float width, float height, out Transform bodyContainer)
        {
            return CreateModalFrame(parent, rootName, title, width, height, out bodyContainer, out _);
        }

        private GameObject CreateModalFrame(Transform parent, string rootName, string title, float width, float height, out Transform bodyContainer, out Text titleText)
        {
            GameObject overlay = new GameObject(rootName, typeof(RectTransform), typeof(Image));
            overlay.transform.SetParent(parent, false);
            StretchFull(overlay.GetComponent<RectTransform>());
            overlay.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.56f);

            GameObject window = new GameObject("弹窗主体", typeof(RectTransform), typeof(Image));
            window.transform.SetParent(overlay.transform, false);
            RectTransform winRt = window.GetComponent<RectTransform>();
            winRt.anchorMin = new Vector2(0.5f, 0.5f);
            winRt.anchorMax = new Vector2(0.5f, 0.5f);
            winRt.pivot = new Vector2(0.5f, 0.5f);
            winRt.sizeDelta = new Vector2(width, height);
            Image winBg = window.GetComponent<Image>();
            ApplyRoundedSprite(winBg, ResolveFrameSprite());
            winBg.color = panelBgColor;

            Shadow winShadow = window.AddComponent<Shadow>();
            winShadow.effectColor = new Color(0.12f, 0.08f, 0.04f, 0.50f);
            winShadow.effectDistance = new Vector2(0f, -8f);

            titleText = CreateText(window.transform, "弹窗标题", title, 30, darkInkColor, TextAnchor.MiddleCenter);
            RectTransform titleRt = titleText.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -14f);
            titleRt.sizeDelta = new Vector2(-40f, 48f);

            GameObject body = new GameObject("弹窗内容区", typeof(RectTransform));
            body.transform.SetParent(window.transform, false);
            RectTransform bodyRt = body.GetComponent<RectTransform>();
            bodyRt.anchorMin = Vector2.zero;
            bodyRt.anchorMax = Vector2.one;
            bodyRt.offsetMin = new Vector2(0f, 0f);
            bodyRt.offsetMax = new Vector2(0f, -68f);
            bodyContainer = body.transform;

            return overlay;
        }

        private void AddPopupActionButton(Transform parent, string label, Color bgColor, Action onClick)
        {
            GameObject btnObj = CreateButton(parent, $"选项_{label}", label, bgColor, onClick);
            LayoutElement le = btnObj.AddComponent<LayoutElement>();
            le.preferredHeight = 58f;
            le.minHeight = 52f;
        }

        private GameObject CreateButton(Transform parent, string name, string label, Color bgColor, Action onClick)
        {
            GameObject btnObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            Image bg = btnObj.GetComponent<Image>();
            ApplyRoundedSprite(bg, ResolveFrameSprite());
            bg.color = bgColor;

            Shadow btnShadow = btnObj.AddComponent<Shadow>();
            btnShadow.effectColor = new Color(0.16f, 0.10f, 0.06f, 0.45f);
            btnShadow.effectDistance = new Vector2(0f, -5f);

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = bg;
            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            Text txt = CreateText(btnObj.transform, "按钮文本", label, 23, Color.white, TextAnchor.MiddleCenter);
            Outline txtOutline = txt.gameObject.AddComponent<Outline>();
            txtOutline.effectColor = new Color(0.18f, 0.12f, 0.08f, 0.85f);
            txtOutline.effectDistance = new Vector2(1.5f, -1.5f);
            StretchFull(txt.rectTransform);
            return btnObj;
        }

        private Sprite ResolveFrameSprite()
        {
            if (cartoonFrameSprite != null) return cartoonFrameSprite;
            if (roundedRectSprite != null) return roundedRectSprite;
            return null;
        }

        private static void ApplyRoundedSprite(Image img, Sprite sprite)
        {
            if (img == null || sprite == null) return;
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
        }

        private Text CreateText(Transform parent, string name, string content, int fontSize, Color color, TextAnchor alignment)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.font = _uiFont;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.color = color;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private void ShowToast(string message)
        {
            EnsureInteractionUi();
            if (_toastBannerObj == null || _toastBannerText == null) return;
            _toastBannerText.text = message;
            _toastBannerObj.SetActive(true);
            _toastHideTime = Time.unscaledTime + toastDurationSeconds;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }
        }

        // ======================== 14 张牌数据映射 ========================

        private void BuildCardDataLookup()
        {
            _cardDataByType.Clear();
            if (cardDealFlow == null)
            {
                cardDealFlow = FindAnyObjectByType<CardDealFlow>();
            }

            IReadOnlyList<CardDataSO> pool = cardDealFlow != null ? cardDealFlow.CardPool : null;
            if (pool == null)
            {
                return;
            }

            for (int i = 0; i < pool.Count; i++)
            {
                CardDataSO so = pool[i];
                if (so == null) continue;
                string matchedType = MapCardDataToServerType(so);
                if (!string.IsNullOrEmpty(matchedType) && !_cardDataByType.ContainsKey(matchedType))
                {
                    _cardDataByType[matchedType] = so;
                }
            }
        }

        private CardDataSO ResolveCardData(string serverCardType)
        {
            if (string.IsNullOrEmpty(serverCardType)) return null;
            if (_cardDataByType.Count == 0) BuildCardDataLookup();
            if (_cardDataByType.TryGetValue(serverCardType, out CardDataSO found))
            {
                return found;
            }

            return cardDealFlow != null && cardDealFlow.CardPool != null && cardDealFlow.CardPool.Count > 0
                ? cardDealFlow.CardPool[0]
                : null;
        }

        private static string MapCardDataToServerType(CardDataSO so)
        {
            string key = $"{so.CardId}_{so.CardName}_{so.name}";
            if (key.Contains("爆炸") || key.Contains("炸弹") || key.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0) return "Bomb";
            if (key.Contains("拆除") || key.IndexOf("Defuse", StringComparison.OrdinalIgnoreCase) >= 0) return "Defuse";
            if (key.Contains("预言") || key.IndexOf("Prophecy", StringComparison.OrdinalIgnoreCase) >= 0) return "Prophecy";
            if (key.Contains("透视") || key.IndexOf("SeeFuture", StringComparison.OrdinalIgnoreCase) >= 0) return "SeeFuture";
            if (key.Contains("跳过") || key.IndexOf("Skip", StringComparison.OrdinalIgnoreCase) >= 0) return "Skip";
            if (key.Contains("转向") || key.IndexOf("Reverse", StringComparison.OrdinalIgnoreCase) >= 0) return "Reverse";
            if (key.Contains("甩锅x2") || key.Contains("甩锅×2") || key.IndexOf("PassTheBuckX2", StringComparison.OrdinalIgnoreCase) >= 0) return "PassTheBuckX2";
            if (key.Contains("甩锅") || key.IndexOf("PassTheBuck", StringComparison.OrdinalIgnoreCase) >= 0) return "PassTheBuck";
            if (key.Contains("洗牌") || key.IndexOf("Shuffle", StringComparison.OrdinalIgnoreCase) >= 0) return "Shuffle";
            if (key.Contains("抽底") || key.IndexOf("DrawBottom", StringComparison.OrdinalIgnoreCase) >= 0) return "DrawBottom";
            if (key.Contains("索要") || key.IndexOf("Demand", StringComparison.OrdinalIgnoreCase) >= 0) return "Demand";
            if (key.Contains("交换") || key.IndexOf("Swap", StringComparison.OrdinalIgnoreCase) >= 0) return "Swap";
            if (key.Contains("复活") || key.IndexOf("Revive", StringComparison.OrdinalIgnoreCase) >= 0) return "Revive";
            if (key.Contains("强欲") || key.IndexOf("Greed", StringComparison.OrdinalIgnoreCase) >= 0) return "Greed";
            return string.Empty;
        }

        private static bool IsTargetableCardType(string cardType)
        {
            return string.Equals(cardType, "PassTheBuck", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cardType, "PassTheBuckX2", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cardType, "Demand", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cardType, "Swap", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetCardChineseName(string cardType)
        {
            return cardType switch
            {
                "Bomb" => "炸弹",
                "Defuse" => "拆除",
                "Prophecy" => "预言",
                "SeeFuture" => "透视",
                "Skip" => "跳过",
                "Reverse" => "转向",
                "PassTheBuck" => "甩锅",
                "PassTheBuckX2" => "甩锅×2",
                "Shuffle" => "洗牌",
                "DrawBottom" => "抽底",
                "Demand" => "索要",
                "Swap" => "交换",
                "Revive" => "复活",
                "Greed" => "强欲",
                _ => cardType
            };
        }

        private static string ResolvePlayerName(RoomStatePayloadDto state, string playerId)
        {
            if (state?.players != null && !string.IsNullOrEmpty(playerId))
            {
                for (int i = 0; i < state.players.Count; i++)
                {
                    if (state.players[i].playerId == playerId)
                    {
                        return state.players[i].nickname;
                    }
                }
            }
            return string.IsNullOrEmpty(playerId) ? "未知玩家" : playerId;
        }
    }
}
