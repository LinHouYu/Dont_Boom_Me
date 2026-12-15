using System;
using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Card.Data;

namespace DontBoomMe.Card.Layout
{
    /// <summary>
    /// Computes a spacious, mobile-friendly 3D arc hand layout and manages the currently lifted card.
    /// </summary>
    public sealed class HandLayoutController : MonoBehaviour
    {
        [Header("Setup")]
        [SerializeField] private CardView cardPrefab;
        [SerializeField] private Transform handContainer;
        [SerializeField] private bool spawnOnStart = true;
        [SerializeField] private List<CardDataSO> startingHandCards = new();

        [Header("Arc Layout (Mobile Friendly)")]
        [SerializeField, Min(0.1f)] private float cardSpacing = 1.55f;
        [SerializeField, Min(1f)] private float maxHandWidth = 9.5f;
        [SerializeField, Range(0f, 2f)] private float arcHeight = 0.42f;
        [SerializeField, Range(0f, 15f)] private float fanAnglePerCard = 4.2f;
        [SerializeField, Range(0f, 45f)] private float maxTotalFanAngle = 24f;
        [SerializeField] private float depthStepPerCard = -0.02f;
        [SerializeField, Range(-45f, 45f)] private float basePitchX = -10f;

        [Header("Lifted Card Presentation")]
        [SerializeField] private float liftHeightOffset = 0.95f;
        [SerializeField] private float liftForwardOffset = -0.75f;
        [SerializeField, Range(-45f, 45f)] private float liftedPitchX = 0f;
        [SerializeField, Min(0f)] private float neighborPushOffset = 0.32f;

        private readonly List<CardView> activeCards = new();
        private CardView selectedCard;

        public IReadOnlyList<CardView> ActiveCards => activeCards;
        public CardView SelectedCard => selectedCard;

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
                Debug.LogWarning("[HandLayoutController] cardPrefab is not assigned.", this);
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

        public void ClearHand()
        {
            DeselectCurrentCard();

            for (int i = activeCards.Count - 1; i >= 0; i--)
            {
                if (activeCards[i] != null)
                {
                    Destroy(activeCards[i].gameObject);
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

                float normalized = count == 1 ? 0f : ((float)i / (count - 1)) * 2f - 1f; // -1..+1
                float centeredIndex = i - (count - 1) * 0.5f;

                float x = centeredIndex * effectiveSpacing;
                float y = -arcHeight * normalized * normalized;
                float z = i * depthStepPerCard;

                if (selectedIndex >= 0 && i != selectedIndex && neighborPushOffset > 0f)
                {
                    float direction = i < selectedIndex ? -1f : 1f;
                    int distance = Mathf.Abs(i - selectedIndex);
                    float falloff = 1f / distance;
                    x += direction * neighborPushOffset * falloff;
                }

                float rollZ = -normalized * (totalFan * 0.5f);
                Quaternion slotRotation = Quaternion.Euler(basePitchX, 0f, rollZ);
                Vector3 slotPosition = new Vector3(x, y, z);

                bool isLifted = (i == selectedIndex);
                Vector3 liftedVisualLocalPos = Vector3.zero;
                Quaternion liftedVisualLocalRot = Quaternion.identity;

                if (isLifted)
                {
                    // Compute local offset so the lifted card rises cleanly in hand space and faces straight ahead.
                    Quaternion invSlotRot = Quaternion.Inverse(slotRotation);
                    Vector3 handSpaceLiftDelta = new Vector3(0f, liftHeightOffset - y, liftForwardOffset - z);
                    liftedVisualLocalPos = invSlotRot * handSpaceLiftDelta;

                    Quaternion desiredHandSpaceRot = Quaternion.Euler(liftedPitchX, 0f, 0f);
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
