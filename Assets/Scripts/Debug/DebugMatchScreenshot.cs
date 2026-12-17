using System.IO;
using UnityEngine;
using DontBoomMe.Network;

namespace DontBoomMe.Debugging
{
    /// <summary>
    /// 可开关的联机对局调试截图脚本：
    /// 勾选 enableAutoCapture 后，在进入联机对局（RoomState == Playing）满 delaySeconds 秒时，
    /// 自动调用 ScreenCapture.CaptureScreenshot 保存截图到项目根目录下的 Docs/debug_screenshot.png。
    /// </summary>
    public sealed class DebugMatchScreenshot : MonoBehaviour
    {
        [Header("自动截图开关与参数（可在 Inspector 调整）")]
        [SerializeField] private bool enableAutoCapture = false;
        [SerializeField, Range(0.5f, 15f)] private float delaySeconds = 3.0f;
        [SerializeField] private string outputRelativePath = "Docs/debug_screenshot.png";
        [SerializeField] private LanNetworkClient networkClient;

        private bool _hasCaptured;
        private float _playingElapsed;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }
        }

        private void Update()
        {
            if (!enableAutoCapture || _hasCaptured || networkClient == null || !networkClient.IsConnected)
            {
                return;
            }

            var turnSync = networkClient.LatestTurnStateSync;
            bool isPlaying = turnSync != null &&
                             string.Equals(turnSync.roomState, "Playing", System.StringComparison.OrdinalIgnoreCase);
            if (!isPlaying)
            {
                _playingElapsed = 0f;
                return;
            }

            _playingElapsed += Time.unscaledDeltaTime;
            if (_playingElapsed < delaySeconds)
            {
                return;
            }

            _hasCaptured = true;
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string fullPath = Path.Combine(projectRoot, outputRelativePath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            ScreenCapture.CaptureScreenshot(fullPath);
            Debug.Log($"[DebugMatchScreenshot] 已自动捕获联机对局画面并保存至: {fullPath}");
        }
    }
}
