using System;
using UnityEngine;

namespace DontBoomMe.Card.Animation
{
    /// <summary>
    /// 3D 卡牌动效控制器，支持：
    /// 1) 手牌静置与拿起之间的平滑阻尼过渡
    /// 2) 拿起后的上滑拖动预览与回弹
    /// 3) 发牌飞入手牌的 3D 抛物线 + 180° 翻转动画
    /// 4) 打出飞向出牌区的先快后慢抛物线轻落动画
    /// </summary>
    public sealed class CardAnimator : MonoBehaviour
    {
        private enum MotionMode
        {
            HandFollow,
            DealToHand,
            PlayToWorld,
            Settled
        }

        [Header("目标引用")]
        [SerializeField] private Transform visualRoot;

        [Header("手牌阻尼参数")]
        [Tooltip("位置平滑响应速度")]
        [SerializeField, Min(1f)] private float positionSmoothSpeed = 16f;
        [Tooltip("旋转平滑响应速度")]
        [SerializeField, Min(1f)] private float rotationSmoothSpeed = 16f;
        [Tooltip("缩放平滑响应速度")]
        [SerializeField, Min(1f)] private float scaleSmoothSpeed = 16f;
        [Tooltip("拿起时的放大倍率")]
        [SerializeField, Min(1f)] private float liftedScaleMultiplier = 1.28f;
        [Tooltip("位置吸附阈值")]
        [SerializeField, Min(0.0001f)] private float snapEpsilon = 0.001f;

        private MotionMode motionMode = MotionMode.HandFollow;

        private Vector3 targetSlotLocalPos;
        private Quaternion targetSlotLocalRot = Quaternion.identity;

        private Vector3 targetVisualLocalPos;
        private Quaternion targetVisualLocalRot = Quaternion.identity;
        private Vector3 targetVisualLocalScale = Vector3.one;

        private Vector3 dragPreviewLocalPos;
        private Quaternion dragPreviewLocalRot = Quaternion.identity;
        private bool hasDragPreview;

        private Vector3 baseVisualScale = Vector3.one;
        private bool isLifted;
        private bool hasInitialized;

        // 抛物线飞行状态（发牌 / 出牌共用）
        private Vector3 flightStartWorldPos;
        private Quaternion flightStartWorldRot = Quaternion.identity;
        private Vector3 flightStartWorldScale = Vector3.one;
        private Vector3 flightStartVisualScale = Vector3.one;
        private Vector3 flightEndWorldPos;
        private Quaternion flightEndWorldRot = Quaternion.identity;
        private Vector3 flightEndWorldScale = Vector3.one;
        private float flightDuration = 0.4f;
        private float flightElapsed;
        private float flightArcHeight = 1.2f;
        private Action onFlightComplete;

        public bool IsLifted => isLifted;
        public bool IsFlying => motionMode == MotionMode.DealToHand || motionMode == MotionMode.PlayToWorld;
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
                ClearDragPreview();
            }

            // 如果正在发牌飞行中，允许动态更新目标槽位，不打断抛物线飞行
            if (motionMode == MotionMode.DealToHand)
            {
                hasInitialized = true;
                return;
            }

            if (motionMode == MotionMode.PlayToWorld || motionMode == MotionMode.Settled)
            {
                return;
            }

            if (instant || !hasInitialized)
            {
                hasInitialized = true;
                SnapToTargets();
            }
        }

        /// <summary>
        /// 设置拿起状态下向上滑动时的跟手视觉偏移（在手牌父级空间下计算）。
        /// </summary>
        public void SetDragPreviewOffset(Vector3 handSpaceOffset, float extraPitchX)
        {
            if (!isLifted)
            {
                return;
            }

            Quaternion invSlotRot = Quaternion.Inverse(targetSlotLocalRot);
            dragPreviewLocalPos = invSlotRot * handSpaceOffset;
            dragPreviewLocalRot = Quaternion.Euler(extraPitchX, 0f, 0f);
            hasDragPreview = true;
        }

        /// <summary>
        /// 清除上滑拖动偏移，使卡牌平滑回弹回拿起位置。
        /// </summary>
        public void ClearDragPreview()
        {
            hasDragPreview = false;
            dragPreviewLocalPos = Vector3.zero;
            dragPreviewLocalRot = Quaternion.identity;
        }

        /// <summary>
        /// 启动“从牌堆顶飞入手牌”的 3D 抛物线 + 180° 翻转动画，飞行途中会实时追踪手牌重排后的目标槽位。
        /// </summary>
        public void PlayDealArcFromWorld(
            Vector3 startWorldPos,
            Quaternion startWorldRot,
            float duration,
            float arcHeight,
            Action onComplete = null)
        {
            hasInitialized = true;
            motionMode = MotionMode.DealToHand;
            flightStartWorldPos = startWorldPos;
            flightStartWorldRot = startWorldRot;
            flightDuration = Mathf.Max(0.05f, duration);
            flightElapsed = 0f;
            flightArcHeight = arcHeight;
            onFlightComplete = onComplete;

            ClearDragPreview();
            transform.SetPositionAndRotation(startWorldPos, startWorldRot);

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = Vector3.zero;
                visualRoot.localRotation = Quaternion.identity;
                visualRoot.localScale = baseVisualScale;
            }
        }

        /// <summary>
        /// 启动“打出到出牌区”的先快后慢 3D 抛物线动画，抵达后停留在世界目标位姿。
        /// </summary>
        public void PlayToWorldArc(
            Vector3 endWorldPos,
            Quaternion endWorldRot,
            float duration,
            float arcHeight,
            Action onComplete = null,
            Vector3? endWorldScale = null)
        {
            hasInitialized = true;
            isLifted = false;
            ClearDragPreview();

            // 将 VisualRoot 当前的世界位姿合并到根节点，避免脱离手牌时出现一帧跳变
            Vector3 startPos = visualRoot != null ? visualRoot.position : transform.position;
            Quaternion startRot = visualRoot != null ? visualRoot.rotation : transform.rotation;
            Vector3 startScale = visualRoot != null ? visualRoot.localScale : baseVisualScale;

            transform.SetParent(null, true);
            transform.SetPositionAndRotation(startPos, startRot);

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = Vector3.zero;
                visualRoot.localRotation = Quaternion.identity;
                visualRoot.localScale = startScale;
            }

            motionMode = MotionMode.PlayToWorld;
            flightStartWorldPos = startPos;
            flightStartWorldRot = startRot;
            flightStartWorldScale = transform.localScale;
            flightStartVisualScale = startScale;
            flightEndWorldPos = endWorldPos;
            flightEndWorldRot = endWorldRot;
            flightEndWorldScale = endWorldScale ?? flightStartWorldScale;
            flightDuration = Mathf.Max(0.05f, duration);
            flightElapsed = 0f;
            flightArcHeight = arcHeight;
            onFlightComplete = onComplete;
        }

        public void SnapToTargets()
        {
            transform.localPosition = targetSlotLocalPos;
            transform.localRotation = targetSlotLocalRot;

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = GetEffectiveVisualTargetPos();
                visualRoot.localRotation = GetEffectiveVisualTargetRot();
                visualRoot.localScale = targetVisualLocalScale;
            }
        }

        private void Update()
        {
            if (!hasInitialized)
            {
                return;
            }

            switch (motionMode)
            {
                case MotionMode.HandFollow:
                    UpdateHandFollow(Time.deltaTime);
                    break;
                case MotionMode.DealToHand:
                    UpdateDealFlight(Time.deltaTime);
                    break;
                case MotionMode.PlayToWorld:
                    UpdatePlayFlight(Time.deltaTime);
                    break;
                case MotionMode.Settled:
                    break;
            }
        }

        private void UpdateHandFollow(float dt)
        {
            float posT = 1f - Mathf.Exp(-positionSmoothSpeed * dt);
            float rotT = 1f - Mathf.Exp(-rotationSmoothSpeed * dt);
            float scaleT = 1f - Mathf.Exp(-scaleSmoothSpeed * dt);

            transform.localPosition = LerpOrSnap(transform.localPosition, targetSlotLocalPos, posT);
            transform.localRotation = SlerpOrSnap(transform.localRotation, targetSlotLocalRot, rotT);

            if (visualRoot != null && visualRoot != transform)
            {
                Vector3 desiredVisualPos = GetEffectiveVisualTargetPos();
                Quaternion desiredVisualRot = GetEffectiveVisualTargetRot();

                visualRoot.localPosition = LerpOrSnap(visualRoot.localPosition, desiredVisualPos, posT);
                visualRoot.localRotation = SlerpOrSnap(visualRoot.localRotation, desiredVisualRot, rotT);
                visualRoot.localScale = LerpOrSnap(visualRoot.localScale, targetVisualLocalScale, scaleT);
            }
        }

        private void UpdateDealFlight(float dt)
        {
            flightElapsed += dt;
            float rawT = Mathf.Clamp01(flightElapsed / flightDuration);
            // 先快后慢的平滑缓动，使发牌落入手牌区有自然收尾感
            float easedT = EaseOutCubic(rawT);

            Transform parent = transform.parent;
            Vector3 endWorldPos = parent != null ? parent.TransformPoint(targetSlotLocalPos) : targetSlotLocalPos;
            Quaternion endWorldRot = parent != null ? parent.rotation * targetSlotLocalRot : targetSlotLocalRot;

            Vector3 pos = Vector3.Lerp(flightStartWorldPos, endWorldPos, easedT);
            pos.y += 4f * flightArcHeight * rawT * (1f - rawT);

            // 飞行中平滑完成 180° 翻转露出正面
            float rotT = SmoothStep(rawT);
            Quaternion rot = Quaternion.Slerp(flightStartWorldRot, endWorldRot, rotT);

            transform.SetPositionAndRotation(pos, rot);

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localPosition = Vector3.Lerp(visualRoot.localPosition, targetVisualLocalPos, easedT);
                visualRoot.localRotation = Quaternion.Slerp(visualRoot.localRotation, targetVisualLocalRot, easedT);
                visualRoot.localScale = Vector3.Lerp(baseVisualScale, targetVisualLocalScale, easedT);
            }

            if (rawT >= 1f)
            {
                motionMode = MotionMode.HandFollow;
                Action callback = onFlightComplete;
                onFlightComplete = null;
                callback?.Invoke();
            }
        }

        private void UpdatePlayFlight(float dt)
        {
            flightElapsed += dt;
            float rawT = Mathf.Clamp01(flightElapsed / flightDuration);
            float easedT = EaseOutCubic(rawT);

            Vector3 pos = Vector3.Lerp(flightStartWorldPos, flightEndWorldPos, easedT);
            // 前半段拉高弧线、后半段平稳轻落桌面
            float arcWeight = Mathf.Sin(rawT * Mathf.PI) * (1f - 0.25f * rawT);
            pos.y += flightArcHeight * arcWeight;

            Quaternion rot = Quaternion.Slerp(flightStartWorldRot, flightEndWorldRot, easedT);
            transform.SetPositionAndRotation(pos, rot);
            transform.localScale = Vector3.Lerp(flightStartWorldScale, flightEndWorldScale, easedT);

            if (visualRoot != null && visualRoot != transform)
            {
                visualRoot.localScale = Vector3.Lerp(flightStartVisualScale, baseVisualScale, easedT);
            }

            if (rawT >= 1f)
            {
                transform.SetPositionAndRotation(flightEndWorldPos, flightEndWorldRot);
                transform.localScale = flightEndWorldScale;
                if (visualRoot != null && visualRoot != transform)
                {
                    visualRoot.localScale = baseVisualScale;
                }

                motionMode = MotionMode.Settled;
                Action callback = onFlightComplete;
                onFlightComplete = null;
                callback?.Invoke();
            }
        }

        private Vector3 GetEffectiveVisualTargetPos()
        {
            return hasDragPreview ? targetVisualLocalPos + dragPreviewLocalPos : targetVisualLocalPos;
        }

        private Quaternion GetEffectiveVisualTargetRot()
        {
            return hasDragPreview ? targetVisualLocalRot * dragPreviewLocalRot : targetVisualLocalRot;
        }

        private static float EaseOutCubic(float t)
        {
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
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
