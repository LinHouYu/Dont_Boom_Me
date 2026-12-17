using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 底部居中燃烧引线计时器（炸弹猫风格）：
    /// 位于屏幕底部居中、手牌区域正上方，接收服务端权威 TurnStateSync 后本地平滑递减，
    /// 引线从右向左燃烧缩短并在燃烧末端实时驱动火花闪烁特效，剩余时间低于危机阈值时变红加速闪烁。
    /// </summary>
    public sealed class FuseTimerController : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private LanNetworkClient networkClient;
        [SerializeField] private GameObject timerRoot;
        [SerializeField] private Image fuseTrackImage;
        [SerializeField] private Image fuseFillImage;
        [SerializeField] private RectTransform fuseFillRect;
        [SerializeField] private RectTransform sparkRect;
        [SerializeField] private Image sparkOuterGlowImage;
        [SerializeField] private Image sparkCoreImage;
        [SerializeField] private Text turnPromptText;
        [SerializeField] private Text remainingSecondsText;

        [Header("引线与火花视觉参数（可在 Inspector 微调）")]
        [SerializeField, Range(0.05f, 0.6f)] private float dangerThreshold = 0.30f;
        [SerializeField] private Color normalFuseColor = new Color(0.95f, 0.72f, 0.34f, 1f);
        [SerializeField] private Color dangerFuseColor = new Color(0.96f, 0.24f, 0.20f, 1f);
        [SerializeField] private Color suddenDeathFuseColor = new Color(0.92f, 0.16f, 0.42f, 1f);
        [SerializeField] private Color normalSparkOuterColor = new Color(1.00f, 0.68f, 0.16f, 0.92f);
        [SerializeField] private Color dangerSparkOuterColor = new Color(1.00f, 0.22f, 0.14f, 1.00f);
        [SerializeField] private Color normalSparkCoreColor = new Color(1.00f, 0.98f, 0.80f, 1f);
        [SerializeField] private Color dangerSparkCoreColor = new Color(1.00f, 0.92f, 0.62f, 1f);

        [Header("火花闪烁与平滑参数（可在 Inspector 微调）")]
        [SerializeField, Range(2f, 20f)] private float normalFlickerSpeed = 10f;
        [SerializeField, Range(8f, 40f)] private float dangerFlickerSpeed = 24f;
        [SerializeField, Range(0.1f, 0.6f)] private float sparkScaleJitter = 0.26f;
        [SerializeField, Range(1f, 25f)] private float colorSmoothSpeed = 8f;
        [SerializeField] private Vector2 sparkOffset = Vector2.zero;

        [Header("离线预览模式（仅未联机时生效，方便本地调参）")]
        [SerializeField] private bool offlinePreviewMode;
        [SerializeField, Range(5f, 60f)] private float previewTurnDuration = 15f;
        [SerializeField] private bool previewSuddenDeath;

        private bool _isRunning;
        private bool _isSuddenDeath;
        private bool _isLocalPlayerTurn;
        private string _currentActorName = string.Empty;
        private float _turnDuration = 30f;
        private float _remainingSeconds;
        private bool _wasPreviewMode;
        private Color _currentFuseColor;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            _currentFuseColor = normalFuseColor;
            ConfigureFillImageMode();
        }

        private void OnEnable()
        {
            BindNetworkEvents();
            RefreshInitialState();
        }

        private void OnDisable()
        {
            UnbindNetworkEvents();
        }

        private void Update()
        {
            bool hasOnlineTurn = networkClient != null && networkClient.IsConnected && networkClient.LatestTurnStateSync != null;
            if (!hasOnlineTurn)
            {
                if (offlinePreviewMode)
                {
                    if (!_wasPreviewMode)
                    {
                        _wasPreviewMode = true;
                        StartPreviewLoop();
                    }
                }
                else if (_wasPreviewMode)
                {
                    _wasPreviewMode = false;
                    HideTimer();
                    return;
                }
            }
            else
            {
                _wasPreviewMode = false;
            }

            if (!_isRunning || timerRoot == null || !timerRoot.activeSelf)
            {
                return;
            }

            _remainingSeconds = Mathf.Max(0f, _remainingSeconds - Time.deltaTime);

            if (!hasOnlineTurn && offlinePreviewMode && _remainingSeconds <= 0.01f)
            {
                StartPreviewLoop();
            }

            UpdateVisuals(Time.unscaledDeltaTime);
        }

        private void BindNetworkEvents()
        {
            if (networkClient == null)
            {
                return;
            }

            networkClient.OnTurnStateSynced -= HandleTurnStateSynced;
            networkClient.OnTurnStateSynced += HandleTurnStateSynced;

            networkClient.OnDisconnected -= HandleDisconnected;
            networkClient.OnDisconnected += HandleDisconnected;

            networkClient.OnKicked -= HandleKicked;
            networkClient.OnKicked += HandleKicked;
        }

        private void UnbindNetworkEvents()
        {
            if (networkClient == null)
            {
                return;
            }

            networkClient.OnTurnStateSynced -= HandleTurnStateSynced;
            networkClient.OnDisconnected -= HandleDisconnected;
            networkClient.OnKicked -= HandleKicked;
        }

        private void RefreshInitialState()
        {
            if (networkClient != null && networkClient.IsConnected && networkClient.LatestTurnStateSync != null)
            {
                HandleTurnStateSynced(networkClient.LatestTurnStateSync);
                return;
            }

            if (offlinePreviewMode)
            {
                _wasPreviewMode = true;
                StartPreviewLoop();
            }
            else
            {
                HideTimer();
            }
        }

        private void HandleTurnStateSynced(TurnStateSyncPayloadDto payload)
        {
            if (payload == null)
            {
                HideTimer();
                return;
            }

            bool isPlaying = string.Equals(payload.roomState, "Playing", System.StringComparison.OrdinalIgnoreCase);
            if (!isPlaying || payload.turnDuration <= 0.05f || string.IsNullOrEmpty(payload.currentPlayerId))
            {
                HideTimer();
                return;
            }

            _turnDuration = Mathf.Max(1f, payload.turnDuration);
            _remainingSeconds = Mathf.Clamp(payload.remainingSeconds, 0f, _turnDuration);
            _isSuddenDeath = payload.isSuddenDeath;
            _isLocalPlayerTurn = networkClient != null && payload.currentPlayerId == networkClient.PlayerId;
            _currentActorName = string.IsNullOrWhiteSpace(payload.currentPlayerName) ? "玩家" : payload.currentPlayerName.Trim();
            _isRunning = true;

            if (timerRoot != null && !timerRoot.activeSelf)
            {
                timerRoot.SetActive(true);
            }

            UpdatePromptLabel(payload.turnsRemaining);
            UpdateVisuals(1f);
        }

        private void HandleDisconnected(string _)
        {
            if (offlinePreviewMode)
            {
                StartPreviewLoop();
            }
            else
            {
                HideTimer();
            }
        }

        private void HandleKicked(string _)
        {
            HideTimer();
        }

        private void StartPreviewLoop()
        {
            _turnDuration = Mathf.Max(5f, previewTurnDuration);
            _remainingSeconds = _turnDuration;
            _isSuddenDeath = previewSuddenDeath;
            _isLocalPlayerTurn = true;
            _currentActorName = "阿喵";
            _isRunning = true;

            if (timerRoot != null)
            {
                timerRoot.SetActive(true);
            }

            UpdatePromptLabel(1);
            UpdateVisuals(1f);
        }

        private void HideTimer()
        {
            _isRunning = false;
            if (timerRoot != null)
            {
                timerRoot.SetActive(false);
            }
        }

        private void UpdatePromptLabel(int turnsRemaining)
        {
            if (turnPromptText == null)
            {
                return;
            }

            string multiTurnTag = turnsRemaining > 1 ? $" x{turnsRemaining}" : string.Empty;
            string modeTag = _isSuddenDeath ? " · 死斗" : string.Empty;

            if (_isLocalPlayerTurn)
            {
                turnPromptText.text = $"你的回合{multiTurnTag}{modeTag}";
            }
            else
            {
                turnPromptText.text = $"{_currentActorName} 思考中{multiTurnTag}{modeTag}";
            }
        }

        private void UpdateVisuals(float dt)
        {
            float ratio = _turnDuration > 0.001f ? Mathf.Clamp01(_remainingSeconds / _turnDuration) : 0f;
            bool isDanger = ratio <= dangerThreshold;

            if (fuseFillImage != null)
            {
                fuseFillImage.fillAmount = ratio;

                Color targetColor = isDanger
                    ? dangerFuseColor
                    : (_isSuddenDeath ? suddenDeathFuseColor : normalFuseColor);

                if (isDanger)
                {
                    float dangerPulse = 0.72f + 0.28f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * dangerFlickerSpeed * 0.5f));
                    targetColor = Color.Lerp(targetColor, Color.white, (1f - dangerPulse) * 0.35f);
                }

                float lerpT = 1f - Mathf.Exp(-Mathf.Max(1f, colorSmoothSpeed) * dt);
                _currentFuseColor = Color.Lerp(_currentFuseColor, targetColor, lerpT);
                fuseFillImage.color = _currentFuseColor;
            }

            if (remainingSecondsText != null)
            {
                remainingSecondsText.text = $"{Mathf.CeilToInt(_remainingSeconds)}s";
                remainingSecondsText.color = isDanger ? dangerFuseColor : Color.white;
            }

            UpdateSparkVisual(ratio, isDanger);
        }

        private void UpdateSparkVisual(float ratio, bool isDanger)
        {
            if (sparkRect == null || fuseFillRect == null)
            {
                return;
            }

            bool showSpark = ratio > 0.005f;
            if (sparkRect.gameObject.activeSelf != showSpark)
            {
                sparkRect.gameObject.SetActive(showSpark);
            }

            if (!showSpark)
            {
                return;
            }

            Rect rect = fuseFillRect.rect;
            float tipX = rect.xMin + rect.width * ratio;
            sparkRect.anchoredPosition = new Vector2(tipX + sparkOffset.x, sparkOffset.y);

            float speed = isDanger ? dangerFlickerSpeed : normalFlickerSpeed;
            float t = Time.unscaledTime * speed;
            float waveA = Mathf.Sin(t);
            float waveB = Mathf.Cos(t * 1.73f);
            float scaleBoost = isDanger ? 1.24f : 1.0f;
            float dynamicScale = scaleBoost + (waveA * 0.6f + waveB * 0.4f) * sparkScaleJitter;

            sparkRect.localScale = new Vector3(dynamicScale, dynamicScale, 1f);
            sparkRect.localRotation = Quaternion.Euler(0f, 0f, waveB * (isDanger ? 26f : 14f));

            if (sparkOuterGlowImage != null)
            {
                Color outer = isDanger ? dangerSparkOuterColor : normalSparkOuterColor;
                outer.a = Mathf.Clamp01(0.75f + 0.25f * waveA);
                sparkOuterGlowImage.color = outer;
            }

            if (sparkCoreImage != null)
            {
                Color core = isDanger ? dangerSparkCoreColor : normalSparkCoreColor;
                core.a = Mathf.Clamp01(0.85f + 0.15f * waveB);
                sparkCoreImage.color = core;
            }
        }

        private void ConfigureFillImageMode()
        {
            if (fuseFillImage == null)
            {
                return;
            }

            fuseFillImage.type = Image.Type.Filled;
            fuseFillImage.fillMethod = Image.FillMethod.Horizontal;
            fuseFillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            LanNetworkClient client,
            GameObject root,
            Image trackImg,
            Image fillImg,
            RectTransform fillRect,
            RectTransform spark,
            Image sparkOuter,
            Image sparkCore,
            Text promptText,
            Text secondsText)
        {
            networkClient = client;
            timerRoot = root;
            fuseTrackImage = trackImg;
            fuseFillImage = fillImg;
            fuseFillRect = fillRect;
            sparkRect = spark;
            sparkOuterGlowImage = sparkOuter;
            sparkCoreImage = sparkCore;
            turnPromptText = promptText;
            remainingSecondsText = secondsText;
        }
#endif
    }
}
