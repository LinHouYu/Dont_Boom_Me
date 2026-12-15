using UnityEngine;

namespace DontBoomMe.Card.Animation
{
    /// <summary>
    /// Smoothly animates a card's visual root between its resting hand pose and lifted focus pose.
    /// </summary>
    public sealed class CardAnimator : MonoBehaviour
    {
        [Header("Target References")]
        [SerializeField] private Transform visualRoot;

        [Header("Motion Tuning")]
        [SerializeField, Min(1f)] private float positionSmoothSpeed = 16f;
        [SerializeField, Min(1f)] private float rotationSmoothSpeed = 16f;
        [SerializeField, Min(1f)] private float scaleSmoothSpeed = 16f;
        [SerializeField, Min(1f)] private float liftedScaleMultiplier = 1.28f;
        [SerializeField, Min(0.0001f)] private float snapEpsilon = 0.001f;

        private Vector3 targetSlotLocalPos;
        private Quaternion targetSlotLocalRot = Quaternion.identity;

        private Vector3 targetVisualLocalPos;
        private Quaternion targetVisualLocalRot = Quaternion.identity;
        private Vector3 targetVisualLocalScale = Vector3.one;

        private Vector3 baseVisualScale = Vector3.one;
        private bool isLifted;
        private bool hasInitialized;

        public bool IsLifted => isLifted;
        public float LiftedScaleMultiplier => liftedScaleMultiplier;

        private void Awake()
        {
            if (visualRoot == null)
            {
                visualRoot = transform.childCount > 0 ? transform.GetChild(0) : transform;
            }

            baseVisualScale = visualRoot.localScale;
            targetVisualLocalScale = baseVisualScale;
        }

        public void SetTargets(
            Vector3 slotLocalPos,
            Quaternion slotLocalRot,
            bool lifted,
            Vector3 liftedVisualLocalPos,
            Quaternion liftedVisualLocalRot,
            bool instant = false)
        {
            targetSlotLocalPos = slotLocalPos;
            targetSlotLocalRot = slotLocalRot;
            isLifted = lifted;

            if (lifted)
            {
                targetVisualLocalPos = liftedVisualLocalPos;
                targetVisualLocalRot = liftedVisualLocalRot;
                targetVisualLocalScale = baseVisualScale * liftedScaleMultiplier;
            }
            else
            {
                targetVisualLocalPos = Vector3.zero;
                targetVisualLocalRot = Quaternion.identity;
                targetVisualLocalScale = baseVisualScale;
            }

            if (instant || !hasInitialized)
            {
                hasInitialized = true;
                SnapToTargets();
            }
        }

        public void SnapToTargets()
        {
            transform.localPosition = targetSlotLocalPos;
            transform.localRotation = targetSlotLocalRot;

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = targetVisualLocalPos;
                visualRoot.localRotation = targetVisualLocalRot;
                visualRoot.localScale = targetVisualLocalScale;
            }
        }

        private void Update()
        {
            if (!hasInitialized)
            {
                return;
            }

            float dt = Time.deltaTime;
            float posT = 1f - Mathf.Exp(-positionSmoothSpeed * dt);
            float rotT = 1f - Mathf.Exp(-rotationSmoothSpeed * dt);
            float scaleT = 1f - Mathf.Exp(-scaleSmoothSpeed * dt);

            transform.localPosition = LerpOrSnap(transform.localPosition, targetSlotLocalPos, posT);
            transform.localRotation = SlerpOrSnap(transform.localRotation, targetSlotLocalRot, rotT);

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = LerpOrSnap(visualRoot.localPosition, targetVisualLocalPos, posT);
                visualRoot.localRotation = SlerpOrSnap(visualRoot.localRotation, targetVisualLocalRot, rotT);
                visualRoot.localScale = LerpOrSnap(visualRoot.localScale, targetVisualLocalScale, scaleT);
            }
        }

        private Vector3 LerpOrSnap(Vector3 current, Vector3 target, float t)
        {
            if ((current - target).sqrMagnitude <= snapEpsilon * snapEpsilon)
            {
                return target;
            }

            return Vector3.Lerp(current, target, t);
        }

        private Quaternion SlerpOrSnap(Quaternion current, Quaternion target, float t)
        {
            if (Quaternion.Angle(current, target) <= 0.05f)
            {
                return target;
            }

            return Quaternion.Slerp(current, target, t);
        }

#if UNITY_EDITOR
        public void EditorSetVisualRoot(Transform visual)
        {
            visualRoot = visual;
        }
#endif
    }
}
