using UnityEngine;
using DontBoomMe.Card.Layout;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 摄像机视角与手牌姿态同步控制器：
    /// 支持「第一人称视角」与「纯垂直正俯视视角」切换，独立应用 FOV、高度、Rotation X 轴角度，
    /// 并在俯视模式下自动调整手牌位置与仰角，使手牌正面朝向俯视镜头便于阅读与操作。
    /// </summary>
    public sealed class CameraPerspectiveController : MonoBehaviour
    {
        [Header("场景引用")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private HandLayoutController handLayout;

        [Header("摄像机位置基准（X/Z 固定，Y 由设置控制）")]
        [Tooltip("第一人称视角下的摄像机 X/Z 基准坐标")]
        [SerializeField] private Vector2 firstPersonCameraXZ = new Vector2(0f, -7.85f);
        [Tooltip("俯视视角下的摄像机 X/Z 基准坐标（正对牌桌与手牌中心）")]
        [SerializeField] private Vector2 topDownCameraXZ = new Vector2(0f, -0.35f);

        [Header("俯视视角手牌适配参数（面向垂直俯视镜头）")]
        [Tooltip("俯视视角下 HandController 的世界坐标（平铺于桌面下方）")]
        [SerializeField] private Vector3 topDownHandWorldPosition = new Vector3(0f, 0.45f, -3.15f);
        [Tooltip("俯视视角下手牌的基础 X 轴俯仰角（约 88° 正面朝向俯视镜头）")]
        [SerializeField, Range(60f, 95f)] private float topDownBasePitchX = 88f;
        [Tooltip("俯视视角下拿起卡牌时的 X 轴俯仰角")]
        [SerializeField, Range(60f, 95f)] private float topDownLiftedPitchX = 88f;
        [Tooltip("俯视视角下拿起卡牌时向镜头方向抬升的 Y 轴高度")]
        [SerializeField] private float topDownLiftHeightOffset = 1.65f;
        [Tooltip("俯视视角下拿起卡牌时的 Z 轴前移偏移")]
        [SerializeField] private float topDownLiftForwardOffset = 0.25f;

        [Header("视角切换过渡")]
        [Tooltip("相机平滑过渡速度（越大越快，使用不受暂停影响的 unscaledDeltaTime）")]
        [SerializeField, Min(1f)] private float cameraLerpSpeed = 12f;

        private Vector3 targetCamPos;
        private Quaternion targetCamRot;
        private float targetCamFov = 42f;
        private bool hasTarget;

        private Vector3 firstPersonHandWorldPosition;
        private bool capturedFirstPersonHandPose;

        private void Awake()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }

            if (handLayout == null)
            {
                handLayout = FindAnyObjectByType<HandLayoutController>();
            }

            CaptureInitialHandPose();
        }

        private void Update()
        {
            if (!hasTarget || targetCamera == null)
            {
                return;
            }

            float t = 1f - Mathf.Exp(-cameraLerpSpeed * Time.unscaledDeltaTime);
            targetCamera.transform.position = Vector3.Lerp(targetCamera.transform.position, targetCamPos, t);
            targetCamera.transform.rotation = Quaternion.Slerp(targetCamera.transform.rotation, targetCamRot, t);
            targetCamera.fieldOfView = Mathf.Lerp(targetCamera.fieldOfView, targetCamFov, t);
        }

        /// <summary>
        /// 应用完整游戏设置到主摄像机与手牌布局控制器。
        /// </summary>
        public void ApplySettings(GameSettingsData settings, bool instant = false)
        {
            if (settings == null)
            {
                return;
            }

            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }

            if (handLayout == null)
            {
                handLayout = FindAnyObjectByType<HandLayoutController>();
            }

            CaptureInitialHandPose();

            CameraModeSettings modeSettings = settings.GetModeSettings(settings.perspectiveMode);
            bool isTopDown = settings.perspectiveMode == CameraPerspectiveMode.TopDown;

            Vector2 xz = isTopDown ? topDownCameraXZ : firstPersonCameraXZ;
            targetCamPos = new Vector3(xz.x, modeSettings.cameraHeight, xz.y);
            targetCamRot = Quaternion.Euler(modeSettings.cameraPitchX, 0f, 0f);
            targetCamFov = modeSettings.fov;
            hasTarget = true;

            if (instant && targetCamera != null)
            {
                targetCamera.transform.SetPositionAndRotation(targetCamPos, targetCamRot);
                targetCamera.fieldOfView = targetCamFov;
            }

            if (handLayout != null)
            {
                if (isTopDown)
                {
                    handLayout.SetTopDownPresentation(
                        topDownHandWorldPosition,
                        topDownBasePitchX,
                        topDownLiftedPitchX,
                        topDownLiftHeightOffset,
                        topDownLiftForwardOffset,
                        instant);
                }
                else
                {
                    handLayout.RestoreFirstPersonPresentation(firstPersonHandWorldPosition, instant);
                }
            }
        }

        private void CaptureInitialHandPose()
        {
            if (capturedFirstPersonHandPose || handLayout == null)
            {
                return;
            }

            firstPersonHandWorldPosition = handLayout.transform.position;
            capturedFirstPersonHandPose = true;
        }
    }
}
