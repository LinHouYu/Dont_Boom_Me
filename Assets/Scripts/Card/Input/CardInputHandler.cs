using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;
using DontBoomMe.Card.Table;
using DontBoomMe.Core;
using DontBoomMe.UI;

namespace DontBoomMe.Card.Input
{
    /// <summary>
    /// 纯新输入系统（UnityEngine.InputSystem）牌桌交互处理器，完整支持：
    /// 1) 单次点击：拿起卡牌 / 再次点击或点空白处放下
    /// 2) iPod 式长按横向滑动选牌：滑出即放下、滑入即拿起，松手保留最后指到的卡牌
    /// 3) 拿起后上滑出牌：按住已拿起卡牌向上滑动超过阈值瞬间立即打出，未达阈值松手回弹
    /// 4) 点击中央牌堆（DrawPile）：顺滑摸 1 张牌进入手牌
    /// </summary>
    public sealed class CardInputHandler : MonoBehaviour
    {
        [Header("场景引用")]
        [SerializeField] private Camera raycastCamera;
        [SerializeField] private HandLayoutController handLayout;
        [SerializeField] private CardGameSession gameSession;
        [SerializeField] private CardDealFlow cardDealFlow;
        [SerializeField] private OnlineMatchController onlineMatchController;

        [Header("基础手势判定")]
        [Tooltip("按住卡牌进入 iPod 滑动选牌模式的长按阈值（秒）")]
        [SerializeField, Min(0.02f)] private float holdThresholdSeconds = 0.15f;
        [Tooltip("拖动进入滑动模式的像素阈值")]
        [SerializeField, Min(2f)] private float dragThresholdPixels = 16f;
        [Tooltip("射线检测层级")]
        [SerializeField] private LayerMask cardLayerMask = ~0;
        [Tooltip("射线最大检测距离")]
        [SerializeField, Min(1f)] private float maxRayDistance = 100f;

        [Header("上滑出牌手感（防与 iPod 滑动冲突）")]
        [Tooltip("已拿起卡牌上滑多少像素后开始进入上滑出牌预览状态")]
        [SerializeField, Min(4f)] private float swipeUpStartPixels = 18f;
        [Tooltip("已拿起卡牌上滑达到该像素阈值瞬间立即触发出牌")]
        [SerializeField, Min(30f)] private float swipeUpPlayThresholdPixels = 110f;
        [Tooltip("纵向向上位移必须大于横向位移的倍数（防止左右 iPod 滑动误触出牌）")]
        [SerializeField, Range(1f, 3f)] private float swipeUpDirectionRatio = 1.35f;
        [Tooltip("上滑拖动预览时，卡牌跟随抬起的最大高度")]
        [SerializeField, Range(0f, 1.5f)] private float swipePreviewMaxLiftY = 0.42f;
        [Tooltip("上滑拖动预览时，卡牌跟随前推的最大位移")]
        [SerializeField, Range(0f, 1.5f)] private float swipePreviewMaxForwardZ = 0.25f;
        [Tooltip("上滑拖动预览时，卡牌微微前倾的最大额外角度（度）")]
        [SerializeField, Range(0f, 30f)] private float swipePreviewMaxPitchX = 12f;

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

        private bool isInputBlocked;
        private bool isPointerDown;
        private bool isScrubbing;
        private bool isDraggingToPlay;
        private bool isGestureConsumed;
        private float pressStartTime;
        private Vector2 pressStartScreenPos;
        private CardView pressedCard;
        private DeckPileController pressedDeckPile;
        private bool wasSelectedOnPressDown;

        private void Awake()
        {
            if (raycastCamera == null)
            {
                raycastCamera = Camera.main;
            }

            if (handLayout == null)
            {
                handLayout = FindAnyObjectByType<HandLayoutController>();
            }

            if (gameSession == null)
            {
                gameSession = FindAnyObjectByType<CardGameSession>();
            }

            if (cardDealFlow == null)
            {
                cardDealFlow = FindAnyObjectByType<CardDealFlow>();
            }

            if (onlineMatchController == null)
            {
                onlineMatchController = FindAnyObjectByType<OnlineMatchController>();
            }
        }

        private void OnEnable()
        {
            EnhancedTouchSupport.Enable();
        }

        private void OnDisable()
        {
            EnhancedTouchSupport.Disable();
            ClearActiveDragPreview();
            ResetGestureState();
        }

        /// <summary>
        /// 由暂停菜单或设置面板调用：打开界面时屏蔽 3D 牌桌输入，关闭后恢复。
        /// </summary>
        public void SetInputBlocked(bool blocked)
        {
            isInputBlocked = blocked;
            if (blocked)
            {
                ClearActiveDragPreview();
                ResetGestureState();
            }
        }

        private void Update()
        {
            if (isInputBlocked)
            {
                return;
            }

            Pointer pointer = Pointer.current;
            if (pointer == null || handLayout == null || raycastCamera == null)
            {
                return;
            }

            Vector2 screenPos = pointer.position.ReadValue();

            if (pointer.press.wasPressedThisFrame)
            {
                if (IsPointerOverUI(pointer))
                {
                    return;
                }

                BeginPress(screenPos);
            }
            else if (isPointerDown && pointer.press.isPressed)
            {
                ContinuePress(screenPos);
            }

            if (isPointerDown && pointer.press.wasReleasedThisFrame)
            {
                EndPress(screenPos);
            }
        }

        private static bool IsPointerOverUI(Pointer pointer)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                return false;
            }

            if (pointer != null && eventSystem.IsPointerOverGameObject(pointer.deviceId))
            {
                return true;
            }

            return eventSystem.IsPointerOverGameObject();
        }

        private void BeginPress(Vector2 screenPos)
        {
            isPointerDown = true;
            isScrubbing = false;
            isDraggingToPlay = false;
            isGestureConsumed = false;
            pressStartTime = Time.unscaledTime;
            pressStartScreenPos = screenPos;

            pressedCard = RaycastCard(screenPos, preferSlotCollider: false);
            pressedDeckPile = pressedCard == null ? RaycastDeckPile(screenPos) : null;
            wasSelectedOnPressDown = pressedCard != null && pressedCard == handLayout.SelectedCard;

            gameSession?.SetInteractionMode(CardInteractionMode.Pressing);
        }

        private void ContinuePress(Vector2 screenPos)
        {
            if (isGestureConsumed)
            {
                return;
            }

            Vector2 delta = screenPos - pressStartScreenPos;
            float heldDuration = Time.unscaledTime - pressStartTime;
            float dragDistance = delta.magnitude;

            // 1. 若正在执行已拿起卡牌的“上滑出牌”拖动
            if (isDraggingToPlay)
            {
                UpdateSwipeUpToPlay(delta);
                return;
            }

            // 2. 若已在 iPod 滑动选牌模式，持续跟手切牌
            if (isScrubbing)
            {
                UpdateScrubSelection(screenPos);
                return;
            }

            // 3. 若按下的是已经拿起的卡牌，优先判断是否明显向上滑动（进入上滑出牌模式）
            if (wasSelectedOnPressDown && pressedCard != null && handLayout.HasCard(pressedCard))
            {
                bool isClearlyUpward = delta.y >= swipeUpStartPixels
                    && delta.y >= Mathf.Abs(delta.x) * swipeUpDirectionRatio;

                if (isClearlyUpward)
                {
                    isDraggingToPlay = true;
                    gameSession?.SetInteractionMode(CardInteractionMode.DraggingToPlay);
                    UpdateSwipeUpToPlay(delta);
                    return;
                }
            }

            // 4. 若按下的是中央牌堆，拖动时不误进入手牌滑动
            if (pressedDeckPile != null)
            {
                return;
            }

            // 5. 保留原有 iPod 式长按/横向拖动滑动选牌判定
            bool triggeredByHold = pressedCard != null && heldDuration >= holdThresholdSeconds;
            bool triggeredByDrag = dragDistance >= dragThresholdPixels;

            if (triggeredByHold || triggeredByDrag)
            {
                isScrubbing = true;
                gameSession?.SetInteractionMode(CardInteractionMode.Scrubbing);
                UpdateScrubSelection(screenPos);
            }
        }

        private void UpdateSwipeUpToPlay(Vector2 delta)
        {
            if (pressedCard == null || !handLayout.HasCard(pressedCard))
            {
                isDraggingToPlay = false;
                return;
            }

            float upwardPixels = Mathf.Max(0f, delta.y);
            float progress = Mathf.Clamp01(upwardPixels / swipeUpPlayThresholdPixels);

            // 跟手微微上抬、前推并略微前倾，给出“准备打出”的反馈
            if (pressedCard.Animator != null)
            {
                Vector3 handSpaceOffset = new Vector3(
                    0f,
                    progress * swipePreviewMaxLiftY,
                    progress * swipePreviewMaxForwardZ);
                float extraPitch = progress * swipePreviewMaxPitchX;
                pressedCard.Animator.SetDragPreviewOffset(handSpaceOffset, extraPitch);
            }

            // 达到阈值且向上位移明显大于横向位移时，瞬间立即打出
            bool passesDirection = delta.y >= Mathf.Abs(delta.x) * swipeUpDirectionRatio;
            if (upwardPixels >= swipeUpPlayThresholdPixels && passesDirection)
            {
                CardView cardToPlay = pressedCard;
                cardToPlay.Animator?.ClearDragPreview();

                bool handledOnline = onlineMatchController != null && onlineMatchController.TryHandleOnlineCardPlay(cardToPlay);
                if (handledOnline || (cardDealFlow != null && cardDealFlow.PlayCardToTable(cardToPlay)))
                {
                    isDraggingToPlay = false;
                    isGestureConsumed = true;
                    pressedCard = null;
                    wasSelectedOnPressDown = false;
                    gameSession?.SetInteractionMode(CardInteractionMode.Idle);
                }
            }
        }

        private void EndPress(Vector2 screenPos)
        {
            if (isGestureConsumed)
            {
                ResetGestureState();
                return;
            }

            if (isDraggingToPlay)
            {
                // 未拉够阈值即松手：平滑回弹回拿起状态，不放下卡牌
                ClearActiveDragPreview();
            }
            else if (isScrubbing)
            {
                // iPod 滑动松手：最后指到的卡牌保持拿起状态
                UpdateScrubSelection(screenPos);
            }
            else if (pressedDeckPile != null)
            {
                // 点击中央牌堆：松手时仍在牌堆上则顺滑摸 1 张牌（联机模式走权威摸牌指令）
                if (RaycastDeckPile(screenPos) == pressedDeckPile)
                {
                    if (onlineMatchController == null || !onlineMatchController.TryHandleOnlineDeckDraw())
                    {
                        cardDealFlow?.TryDrawOneCard();
                    }
                }
            }
            else
            {
                // 单次点击行为：点击未拿起卡牌则拿起；再点已拿起卡牌或点空白桌面则放下
                if (pressedCard != null)
                {
                    if (wasSelectedOnPressDown)
                    {
                        handLayout.DeselectCurrentCard();
                    }
                    else
                    {
                        handLayout.SelectCard(pressedCard);
                    }
                }
                else
                {
                    handLayout.DeselectCurrentCard();
                }
            }

            ResetGestureState();
        }

        private void UpdateScrubSelection(Vector2 screenPos)
        {
            CardView hoveredCard = RaycastCard(screenPos, preferSlotCollider: true);
            if (hoveredCard != null)
            {
                handLayout.SelectCard(hoveredCard);
            }
            else
            {
                handLayout.DeselectCurrentCard();
            }
        }

        private CardView RaycastCard(Vector2 screenPos, bool preferSlotCollider)
        {
            Ray ray = raycastCamera.ScreenPointToRay(screenPos);
            int hitCount = Physics.RaycastNonAlloc(ray, hitBuffer, maxRayDistance, cardLayerMask, QueryTriggerInteraction.Collide);
            if (hitCount <= 0)
            {
                return null;
            }

            CardView bestSlotCard = null;
            float bestSlotDist = float.MaxValue;

            CardView bestVisualCard = null;
            float bestVisualDist = float.MaxValue;

            CardView selectedVisualCard = null;
            float selectedVisualDist = float.MaxValue;

            CardView currentSelected = handLayout.SelectedCard;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = hitBuffer[i];
                CardView card = hit.collider.GetComponentInParent<CardView>();
                if (card == null || !handLayout.HasCard(card))
                {
                    continue;
                }

                if (card.IsSlotCollider(hit.collider))
                {
                    if (hit.distance < bestSlotDist)
                    {
                        bestSlotDist = hit.distance;
                        bestSlotCard = card;
                    }
                }
                else
                {
                    if (card == currentSelected && hit.distance < selectedVisualDist)
                    {
                        selectedVisualDist = hit.distance;
                        selectedVisualCard = card;
                    }

                    if (hit.distance < bestVisualDist)
                    {
                        bestVisualDist = hit.distance;
                        bestVisualCard = card;
                    }
                }
            }

            if (preferSlotCollider)
            {
                if (bestSlotCard != null)
                {
                    return bestSlotCard;
                }

                return selectedVisualCard != null ? selectedVisualCard : bestVisualCard;
            }

            if (selectedVisualCard != null)
            {
                return selectedVisualCard;
            }

            if (bestVisualCard != null)
            {
                return bestVisualCard;
            }

            return bestSlotCard;
        }

        private DeckPileController RaycastDeckPile(Vector2 screenPos)
        {
            Ray ray = raycastCamera.ScreenPointToRay(screenPos);
            int hitCount = Physics.RaycastNonAlloc(ray, hitBuffer, maxRayDistance, cardLayerMask, QueryTriggerInteraction.Collide);
            if (hitCount <= 0)
            {
                return null;
            }

            DeckPileController bestDeck = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = hitBuffer[i];
                DeckPileController deck = hit.collider.GetComponentInParent<DeckPileController>();
                if (deck != null && hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    bestDeck = deck;
                }
            }

            return bestDeck;
        }

        private void ClearActiveDragPreview()
        {
            if (pressedCard != null && pressedCard.Animator != null)
            {
                pressedCard.Animator.ClearDragPreview();
            }
        }

        private void ResetGestureState()
        {
            isPointerDown = false;
            isScrubbing = false;
            isDraggingToPlay = false;
            isGestureConsumed = false;
            pressedCard = null;
            pressedDeckPile = null;
            wasSelectedOnPressDown = false;
            gameSession?.SetInteractionMode(CardInteractionMode.Idle);
        }

#if UNITY_EDITOR
        public void EditorSetDealFlow(CardDealFlow dealFlow)
        {
            cardDealFlow = dealFlow;
        }
#endif
    }
}
