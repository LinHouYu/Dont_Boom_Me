using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;
using DontBoomMe.Core;

namespace DontBoomMe.Card.Input
{
    /// <summary>
    /// Pure New Input System handler supporting:
    /// 1) Tap to lift / tap again or blank table to put down
    /// 2) iPod-style Hold & Scrub across cards, keeping the final card lifted on release.
    /// </summary>
    public sealed class CardInputHandler : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera raycastCamera;
        [SerializeField] private HandLayoutController handLayout;
        [SerializeField] private CardGameSession gameSession;

        [Header("Gesture Tuning")]
        [SerializeField, Min(0.02f)] private float holdThresholdSeconds = 0.15f;
        [SerializeField, Min(2f)] private float dragThresholdPixels = 16f;
        [SerializeField] private LayerMask cardLayerMask = ~0;
        [SerializeField, Min(1f)] private float maxRayDistance = 100f;

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

        private bool isPointerDown;
        private bool isScrubbing;
        private float pressStartTime;
        private Vector2 pressStartScreenPos;
        private CardView pressedCard;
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
        }

        private void OnEnable()
        {
            EnhancedTouchSupport.Enable();
        }

        private void OnDisable()
        {
            EnhancedTouchSupport.Disable();
            ResetGestureState();
        }

        private void Update()
        {
            Pointer pointer = Pointer.current;
            if (pointer == null || handLayout == null || raycastCamera == null)
            {
                return;
            }

            Vector2 screenPos = pointer.position.ReadValue();

            if (pointer.press.wasPressedThisFrame)
            {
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

        private void BeginPress(Vector2 screenPos)
        {
            isPointerDown = true;
            isScrubbing = false;
            pressStartTime = Time.unscaledTime;
            pressStartScreenPos = screenPos;

            pressedCard = RaycastCard(screenPos, preferSlotCollider: false);
            wasSelectedOnPressDown = pressedCard != null && pressedCard == handLayout.SelectedCard;

            gameSession?.SetInteractionMode(CardInteractionMode.Pressing);
        }

        private void ContinuePress(Vector2 screenPos)
        {
            float heldDuration = Time.unscaledTime - pressStartTime;
            float dragDistance = Vector2.Distance(screenPos, pressStartScreenPos);

            if (!isScrubbing)
            {
                bool triggeredByHold = pressedCard != null && heldDuration >= holdThresholdSeconds;
                bool triggeredByDrag = dragDistance >= dragThresholdPixels;

                if (triggeredByHold || triggeredByDrag)
                {
                    isScrubbing = true;
                    gameSession?.SetInteractionMode(CardInteractionMode.Scrubbing);
                    UpdateScrubSelection(screenPos);
                }
            }
            else
            {
                UpdateScrubSelection(screenPos);
            }
        }

        private void EndPress(Vector2 screenPos)
        {
            if (isScrubbing)
            {
                // Final scrub check at release point; the card under the finger stays lifted.
                UpdateScrubSelection(screenPos);
            }
            else
            {
                // Quick tap behavior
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
                if (card == null)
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
                // Prefer rest-slot colliders during scrubbing to avoid lift-induced flicker.
                if (bestSlotCard != null)
                {
                    return bestSlotCard;
                }

                return selectedVisualCard != null ? selectedVisualCard : bestVisualCard;
            }

            // During tap, prioritize the lifted card's visual collider so tapping it always registers cleanly.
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

        private void ResetGestureState()
        {
            isPointerDown = false;
            isScrubbing = false;
            pressedCard = null;
            wasSelectedOnPressDown = false;
            gameSession?.SetInteractionMode(CardInteractionMode.Idle);
        }
    }
}
