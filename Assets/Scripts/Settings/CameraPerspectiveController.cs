using UnityEngine;
using DontBoomMe.Card.Layout;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 第一人称摄像机视角控制器：
    /// 负责应用 FOV、摄像机高度（Y 轴）与俯仰角度（仅限 Rotation X 轴），并保持手牌处于正常第一人称姿态。
    /// </summary>
    public sealed class CameraPerspectiveController : MonoBehaviour
    {
        [Header("场景引用")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private HandLayoutController handLayout;

        [Header("摄像机位置基准（X/Z 固定，Y 由设置控制）")]
        [Tooltip("第一人称视角下的摄像机 X/Z 基准坐标")]
        [SerializeField] private Vector2 firstPersonCameraXZ = new Vector2(0f, -7.85f);

        [Header("视角过渡参数")]
        [Tooltip("相机平滑过渡速度（越大越快，使用不受暂停影响的 unscaledDeltaTime）")]
        [SerializeField, Min(1f)] private float cameraLerpSpeed = 12f;

        private Vector3 targetCamPos;
        private Quaternion targetCamRot;
        private float targetCamFov = CameraModeSettings.DefaultFov;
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
        /// 应用视角设置到主摄像机。
        /// </summary>
        public void ApplySettings(GameSettingsData settings, bool instant = false)
        {
            if (settings == null || settings.firstPerson == null)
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

            CameraModeSettings fp = settings.firstPerson;
            targetCamPos = new Vector3(firstPersonCameraXZ.x, fp.cameraHeight, firstPersonCameraXZ.y);
            targetCamRot = Quaternion.Euler(fp.cameraPitchX, 0f, 0f);
            targetCamFov = fp.fov;
            hasTarget = true;

            if (instant && targetCamera != null)
            {
                targetCamera.transform.SetPositionAndRotation(targetCamPos, targetCamRot);
                targetCamera.fieldOfView = targetCamFov;
            }

            if (handLayout != null)
            {
                handLayout.RestoreFirstPersonPresentation(firstPersonHandWorldPosition, instant);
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
