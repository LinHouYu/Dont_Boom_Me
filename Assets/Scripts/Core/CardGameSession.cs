using System;
using UnityEngine;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;

namespace DontBoomMe.Core
{
    public enum CardInteractionMode
    {
        Idle,
        Pressing,
        Scrubbing
    }

    /// <summary>
    /// Core session state for the card table, tracking active selection and interaction mode.
    /// </summary>
    public sealed class CardGameSession : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private HandLayoutController handLayout;

        [Header("Runtime State (Read Only)")]
        [SerializeField] private CardInteractionMode currentMode = CardInteractionMode.Idle;

        public CardInteractionMode CurrentMode => currentMode;
        public CardView SelectedCard => handLayout != null ? handLayout.SelectedCard : null;

        public event Action<CardView> OnCardSelected;
        public event Action<CardView> OnCardDeselected;
        public event Action<CardInteractionMode> OnInteractionModeChanged;

        private void Awake()
        {
            if (handLayout == null)
            {
                handLayout = FindAnyObjectByType<HandLayoutController>();
            }
        }

        private void OnEnable()
        {
            if (handLayout != null)
            {
                handLayout.OnSelectionChanged += HandleSelectionChanged;
            }
        }

        private void OnDisable()
        {
            if (handLayout != null)
            {
                handLayout.OnSelectionChanged -= HandleSelectionChanged;
            }
        }

        public void SetInteractionMode(CardInteractionMode mode)
        {
            if (currentMode == mode)
            {
                return;
            }

            currentMode = mode;
            OnInteractionModeChanged?.Invoke(currentMode);
        }

        private void HandleSelectionChanged(CardView previous, CardView current)
        {
            if (previous != null)
            {
                OnCardDeselected?.Invoke(previous);
            }

            if (current != null)
            {
                OnCardSelected?.Invoke(current);
            }
        }
    }
}
