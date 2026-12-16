using System;
using UnityEngine;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;

namespace DontBoomMe.Core
{
    /// <summary>
    /// 牌桌当前交互模式。
    /// </summary>
    public enum CardInteractionMode
    {
        Idle,
        Pressing,
        Scrubbing,
        DraggingToPlay
    }

    /// <summary>
    /// 牌桌核心会话状态管理器，负责记录当前选中的手牌与交互模式。
    /// </summary>
    public sealed class CardGameSession : MonoBehaviour
    {
        [Header("场景引用")]
        [SerializeField] private HandLayoutController handLayout;

        [Header("运行态信息（只读）")]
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
