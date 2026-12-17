using System;
using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Card.Data;

namespace DontBoomMe.Card.Layout
{
    /// <summary>
    /// 移动端友好型 3D 弧形手牌布局控制器，负责动态扇形排版、居中重排及当前拿起卡牌状态管理。
    /// </summary>
    public sealed class HandLayoutController : MonoBehaviour
    {
        [Header("基础配置")]
        [SerializeField] private CardView cardPrefab;
        [SerializeField] private Transform handContainer;
        [Tooltip("是否在 Start 时直接瞬间生成起始手牌（开启发牌动画流程时保持关闭）")]
        [SerializeField] private bool spawnOnStart = false;
        [SerializeField] private List<CardDataSO> startingHandCards = new();

        [Header("弧形手牌排版（移动端友好）")]
        [Tooltip("相邻两张卡牌的理想间距")]
        [SerializeField, Min(0.1f)] private float cardSpacing = 0.98f;
        [Tooltip("整副手牌的最大水平宽度，超出时自动按比例压缩间距")]
        [SerializeField, Min(1f)] private float maxHandWidth = 7.1f;
        [Tooltip("手牌弧形拱起高度")]
        [SerializeField, Range(0f, 2f)] private float arcHeight = 0.26f;
        [Tooltip("每张卡牌贡献的扇形展开角度")]
        [SerializeField, Range(0f, 15f)] private float fanAnglePerCard = 3.2f;
        [Tooltip("手牌整体最大扇形展开角度")]
        [SerializeField, Range(0f, 45f)] private float maxTotalFanAngle = 18f;
        [Tooltip("相邻卡牌的深度阶梯偏移，防止穿模")]
        [SerializeField] private float depthStepPerCard = -0.025f;
        [Tooltip("手牌基础俯仰角（X 轴）")]
        [SerializeField, Range(-45f, 45f)] private float basePitchX = 22f;

        [Header("拿起展示效果")]
        [Tooltip("拿起时的上浮高度")]
        [SerializeField] private float liftHeightOffset = 0.42f;
        [Tooltip("拿起时靠近相机的前移偏移")]
        [SerializeField] private float liftForwardOffset = -0.32f;
        [Tooltip("拿起时的俯仰角（X 轴）")]
        [SerializeField, Range(-45f, 45f)] private float liftedPitchX = 26f;
        [Tooltip("拿起某张牌时，左右相邻卡牌让开的推开距离")]
        [SerializeField, Min(0f)] private float neighborPushOffset = 0.26f;

        private readonly List<CardView> activeCards = new();
        private CardView selectedCard;

        private bool useTopDownOverride;
        private float overrideBasePitchX;
        private float overrideLiftedPitchX;
        private float overrideLiftHeightOffset;
        private float overrideLiftForwardOffset;

        public IReadOnlyList<CardView> ActiveCards => activeCards;
        public CardView SelectedCard => selectedCard;
        public int HandCount => activeCards.Count;

        public event Action<CardView, CardView> OnSelectionChanged;

        private void Awake()
        {
            if (handContainer == null)
            {
                handContainer = transform;
            }
        }

        private void Start()
        {
            if (spawnOnStart && activeCards.Count == 0 && startingHandCards.Count > 0)
            {
                SpawnStartingHand();
            }
        }

        private void OnValidate()
        {
            if (Application.isPlaying && activeCards.Count > 0)
            {
                RefreshLayout(false);
            }
        }

        public void SpawnStartingHand()
        {
            ClearHand();

            if (cardPrefab == null)
            {
                Debug.LogWarning("[HandLayoutController] 未配置 cardPrefab，无法生成手牌。", this);
                return;
            }

            for (int i = 0; i < startingHandCards.Count; i++)
            {
                AddCard(startingHandCards[i], refresh: false);
            }

            RefreshLayout(instant: true);
        }

        public CardView AddCard(CardDataSO data, bool refresh = true)
        {
            if (cardPrefab == null)
            {
                return null;
            }

            Transform parent = handContainer != null ? handContainer : transform;
            CardView card = Instantiate(cardPrefab, parent);
            card.Initialize(data, activeCards.Count);
            activeCards.Add(card);

            if (refresh)
            {
                RefreshLayout(instant: false);
            }

            return card;
        }

        /// <summary>
        /// 从指定世界位姿（例如中央牌堆顶）发一张新牌进入手牌，飞行途中实时重排所有手牌。
        /// </summary>
        public CardView AddCardFromWorldPose(
            CardDataSO data,
            Vector3 startWorldPos,
            Quaternion startWorldRot,
            float flightDuration,
            float flightArcHeight)
        {
            if (cardPrefab == null)
            {
                return null;
            }

            Transform parent = handContainer != null ? handContainer : transform;
            CardView card = Instantiate(cardPrefab, startWorldPos, startWorldRot, parent);
            card.Initialize(data, activeCards.Count);
            activeCards.Add(card);

            if (card.Animator != null)
            {
                card.Animator.PlayDealArcFromWorld(
                    startWorldPos,
                    startWorldRot,
                    flightDuration,
                    flightArcHeight);
            }

            RefreshLayout(instant: false);
            return card;
        }

        /// <summary>
        /// 将指定卡牌移出手牌列表，并立即平滑重排其余手牌向中间靠拢。
        /// </summary>
        public bool RemoveCard(CardView card)
        {
            if (card == null)
            {
                return false;
            }

            int index = activeCards.IndexOf(card);
            if (index < 0)
            {
                return false;
            }

            bool wasSelected = (selectedCard == card);
            activeCards.RemoveAt(index);
            card.HandIndex = -1;

            if (wasSelected)
            {
                selectedCard = null;
                OnSelectionChanged?.Invoke(card, null);
            }

            RefreshLayout(instant: false);
            return true;
        }

        public bool HasCard(CardView card)
        {
            return card != null && activeCards.Contains(card);
        }

        public void ClearHand()
        {
            DeselectCurrentCard();

            for (int i = activeCards.Count - 1; i >= 0; i--)
            {
                if (activeCards[i] != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(activeCards[i].gameObject);
                    }
                    else
                    {
                        DestroyImmediate(activeCards[i].gameObject);
                    }
                }
            }

            activeCards.Clear();
        }

        public void SelectCard(CardView card)
        {
            if (card == null || !activeCards.Contains(card))
            {
                DeselectCurrentCard();
                return;
            }

            if (selectedCard == card)
            {
                return;
            }

            CardView previous = selectedCard;
            selectedCard = card;
            RefreshLayout(instant: false);
            OnSelectionChanged?.Invoke(previous, selectedCard);
        }

        public void DeselectCurrentCard()
        {
            if (selectedCard == null)
            {
                return;
            }

            CardView previous = selectedCard;
            selectedCard = null;
            RefreshLayout(instant: false);
            OnSelectionChanged?.Invoke(previous, null);
        }

        /// <summary>
        /// 切换为纯垂直正俯视手牌姿态：手牌平铺于桌面底部正面朝向俯视镜头，拿起时向镜头方向抬升。
        /// </summary>
        public void SetTopDownPresentation(
            Vector3 worldPosition,
            float topDownBasePitch,
            float topDownLiftedPitch,
            float topDownLiftHeight,
            float topDownLiftForward,
            bool instant = false)
        {
            useTopDownOverride = true;
            overrideBasePitchX = topDownBasePitch;
            overrideLiftedPitchX = topDownLiftedPitch;
            overrideLiftHeightOffset = topDownLiftHeight;
            overrideLiftForwardOffset = topDownLiftForward;

            Transform container = handContainer != null ? handContainer : transform;
            container.position = worldPosition;
            RefreshLayout(instant);
        }

        /// <summary>
        /// 恢复为第一人称默认手牌姿态与坐标。
        /// </summary>
        public void RestoreFirstPersonPresentation(Vector3 originalWorldPosition, bool instant = false)
        {
            useTopDownOverride = false;
            Transform container = handContainer != null ? handContainer : transform;
            container.position = originalWorldPosition;
            RefreshLayout(instant);
        }

        public void RefreshLayout(bool instant = false)
        {
            int count = activeCards.Count;
            if (count == 0)
            {
                return;
            }

            float effectiveSpacing = cardSpacing;
            if (count > 1)
            {
                float totalWidth = (count - 1) * cardSpacing;
                if (totalWidth > maxHandWidth)
                {
                    effectiveSpacing = maxHandWidth / (count - 1);
                }
            }

            float totalFan = Mathf.Min((count - 1) * fanAnglePerCard, maxTotalFanAngle);
            int selectedIndex = selectedCard != null ? activeCards.IndexOf(selectedCard) : -1;

            for (int i = 0; i < count; i++)
            {
                CardView card = activeCards[i];
                if (card == null || card.Animator == null)
                {
                    continue;
                }

                card.HandIndex = i;

                float normalized = count == 1 ? 0f : ((float)i / (count - 1)) * 2f - 1f;
                float centeredIndex = i - (count - 1) * 0.5f;

                float x = centeredIndex * effectiveSpacing;
                float y;
                float z;
                Quaternion slotRotation;

                float activeBasePitch = useTopDownOverride ? overrideBasePitchX : basePitchX;
                float activeLiftedPitch = useTopDownOverride ? overrideLiftedPitchX : liftedPitchX;
                float activeLiftHeight = useTopDownOverride ? overrideLiftHeightOffset : liftHeightOffset;
                float activeLiftForward = useTopDownOverride ? overrideLiftForwardOffset : liftForwardOffset;

                if (useTopDownOverride)
                {
                    // 纯垂直俯视下：手牌平铺于桌面，沿 Z 轴形成柔和弧形，沿 Y 轴微增层高防穿模
                    y = i * Mathf.Abs(depthStepPerCard);
                    z = -arcHeight * normalized * normalized;
                }
                else
                {
                    y = -arcHeight * normalized * normalized;
                    z = i * depthStepPerCard;
                }

                if (selectedIndex >= 0 && i != selectedIndex && neighborPushOffset > 0f)
                {
                    float direction = i < selectedIndex ? -1f : 1f;
                    int distance = Mathf.Abs(i - selectedIndex);
                    float falloff = 1f / distance;
                    x += direction * neighborPushOffset * falloff;
                }

                float fanAngle = normalized * (totalFan * 0.5f);
                if (useTopDownOverride)
                {
                    // 俯视下绕世界 Y 轴展开扇形，再沿局部 X 轴翻平正面朝向俯视镜头
                    slotRotation = Quaternion.Euler(0f, fanAngle, 0f) * Quaternion.Euler(activeBasePitch, 0f, 0f);
                }
                else
                {
                    slotRotation = Quaternion.Euler(activeBasePitch, 0f, -fanAngle);
                }

                Vector3 slotPosition = new Vector3(x, y, z);

                bool isLifted = (i == selectedIndex);
                Vector3 liftedVisualLocalPos = Vector3.zero;
                Quaternion liftedVisualLocalRot = Quaternion.identity;

                if (isLifted)
                {
                    Quaternion invSlotRot = Quaternion.Inverse(slotRotation);
                    Vector3 handSpaceLiftDelta = new Vector3(0f, activeLiftHeight - y, activeLiftForward - z);
                    liftedVisualLocalPos = invSlotRot * handSpaceLiftDelta;

                    Quaternion desiredHandSpaceRot = Quaternion.Euler(activeLiftedPitch, 0f, 0f);
                    liftedVisualLocalRot = invSlotRot * desiredHandSpaceRot;
                }

                card.Animator.SetTargets(
                    slotPosition,
                    slotRotation,
                    isLifted,
                    liftedVisualLocalPos,
                    liftedVisualLocalRot,
                    instant);
            }
        }

#if UNITY_EDITOR
        public void EditorConfigure(CardView prefab, List<CardDataSO> initialCards)
        {
            cardPrefab = prefab;
            startingHandCards = initialCards ?? new List<CardDataSO>();
        }
#endif
    }
}
