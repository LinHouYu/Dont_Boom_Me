using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 底部居中燃烧引线计时器（卡通粗黑边麻绳 + 燃烧灰烬 Shader + 红转蓝像素方块火焰 + 飘落灰烬粒子）：
    /// 接收服务端权威 TurnStateSync 后本地平滑递减；剩余时间低于 criticalThreshold 时从修长红火切换为
    /// 更宽、更短、更高密且伴随高频震动的危急蓝火。
    /// </summary>
    public sealed class FuseTimerController : MonoBehaviour
    {
        private static readonly int ProgressPropId = Shader.PropertyToID("_Progress");
        private static readonly int CriticalFactorPropId = Shader.PropertyToID("_CriticalFactor");
        private static readonly int AshLengthPropId = Shader.PropertyToID("_AshLength");
        private static readonly int EmberWidthPropId = Shader.PropertyToID("_EmberWidth");
        private static readonly int NoiseAmpPropId = Shader.PropertyToID("_NoiseAmp");
        private static readonly int ScrollSpeedPropId = Shader.PropertyToID("_ScrollSpeed");
        private static readonly int NormalEmberColorPropId = Shader.PropertyToID("_NormalEmberColor");
        private static readonly int CriticalEmberColorPropId = Shader.PropertyToID("_CriticalEmberColor");
        private static readonly int AshColorPropId = Shader.PropertyToID("_AshColor");
        private static readonly int HdrIntensityPropId = Shader.PropertyToID("_HdrIntensity");

        [Header("核心引用")]
        [SerializeField] private LanNetworkClient networkClient;
        [SerializeField] private FuseVfxConfigSO vfxConfig;
        [SerializeField] private GameObject timerRoot;
        [SerializeField] private RectTransform ropeContainerRect;
        [SerializeField] private Image cartoonRopeImage;
        [SerializeField] private RectTransform burnPointRect;
        [SerializeField] private ParticleSystem pixelFireParticles;
        [SerializeField] private ParticleSystem fallingAshParticles;
        [SerializeField] private Text turnPromptText;
        [SerializeField] private Text remainingSecondsText;

        [Header("燃烧点偏移微调（可在 Inspector 微调）")]
        [SerializeField] private Vector2 burnPointOffset = new Vector2(0f, 3f);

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
        private bool _isManualInspectionOverride;
        private float _criticalBlend;

        private Material _runtimeRopeMaterial;
        private Material _runtimeFireMaterial;
        private Vector2 _baseRopeAnchoredPos;
        private bool _hasCachedBaseRopePos;
        private bool _lastAppliedCriticalGradient;
        private bool _gradientInitialized;

        public float CurrentRatio => _turnDuration > 0.001f ? Mathf.Clamp01(_remainingSeconds / _turnDuration) : 0f;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            EnsureRuntimeMaterials();
            CacheBaseLayout();
        }

        private void OnEnable()
        {
            BindNetworkEvents();
            RefreshInitialState();
        }

        private void OnDisable()
        {
            UnbindNetworkEvents();
            StopAllParticles();
        }

        private void OnDestroy()
        {
            if (_runtimeRopeMaterial != null)
            {
                Destroy(_runtimeRopeMaterial);
            }

            if (_runtimeFireMaterial != null)
            {
                Destroy(_runtimeFireMaterial);
            }
        }

        private void Update()
        {
            if (_isManualInspectionOverride)
            {
                UpdateVisuals(Time.unscaledDeltaTime);
                return;
            }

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

            if (!_isRunning || !IsTimerVisualVisible())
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

        /// <summary>
        /// 供自动化视觉自检工具调用：强制锁定在指定进度并立即应用红/蓝火焰参数与粒子预热。
        /// </summary>
        public void SetInspectionState(float normalizedProgress, string promptLabel, float simulateWarmupSeconds = 1.4f, bool isSuddenDeath = false)
        {
            EnsureRuntimeMaterials();
            CacheBaseLayout();

            _isManualInspectionOverride = true;
            _isRunning = true;
            _turnDuration = 30f;
            _remainingSeconds = Mathf.Clamp01(normalizedProgress) * _turnDuration;
            _isSuddenDeath = isSuddenDeath;
            _isLocalPlayerTurn = true;
            _currentActorName = isSuddenDeath ? "残局死斗" : "自检模式";

            if (timerRoot != null && timerRoot != gameObject && !timerRoot.activeSelf)
            {
                timerRoot.SetActive(true);
            }
            SetVisualChildrenActive(true);

            if (turnPromptText != null && !string.IsNullOrEmpty(promptLabel))
            {
                turnPromptText.text = promptLabel;
            }

            float threshold = vfxConfig != null ? vfxConfig.criticalThreshold : 0.30f;
            _criticalBlend = (isSuddenDeath || normalizedProgress <= threshold) ? 1f : 0f;
            _gradientInitialized = false;

            UpdateVisuals(10f);

            if (simulateWarmupSeconds > 0f)
            {
                WarmupParticles(simulateWarmupSeconds);
            }
        }

        /// <summary>
        /// 退出视觉自检覆盖模式，恢复正常网络或离线预览驱动。
        /// </summary>
        public void ClearInspectionState()
        {
            _isManualInspectionOverride = false;
            RefreshInitialState();
        }

        private void WarmupParticles(float seconds)
        {
            if (pixelFireParticles != null)
            {
                pixelFireParticles.Clear(true);
                pixelFireParticles.Simulate(seconds, true, true, true);
                pixelFireParticles.Play(true);
            }

            if (fallingAshParticles != null)
            {
                fallingAshParticles.Clear(true);
                fallingAshParticles.Simulate(seconds, true, true, true);
                fallingAshParticles.Play(true);
            }
        }

        private void EnsureRuntimeMaterials()
        {
            if (cartoonRopeImage != null && _runtimeRopeMaterial == null && cartoonRopeImage.material != null)
            {
                _runtimeRopeMaterial = new Material(cartoonRopeImage.material)
                {
                    name = "Mat_CartoonFuseBurn_Runtime"
                };
                cartoonRopeImage.material = _runtimeRopeMaterial;
            }

            if (pixelFireParticles != null && _runtimeFireMaterial == null)
            {
                var renderer = pixelFireParticles.GetComponent<ParticleSystemRenderer>();
                if (renderer != null && renderer.sharedMaterial != null)
                {
                    _runtimeFireMaterial = new Material(renderer.sharedMaterial)
                    {
                        name = "Mat_PixelFireAdditive_Runtime"
                    };
                    renderer.material = _runtimeFireMaterial;
                }
            }
        }

        private void CacheBaseLayout()
        {
            if (!_hasCachedBaseRopePos && ropeContainerRect != null)
            {
                _baseRopeAnchoredPos = ropeContainerRect.anchoredPosition;
                _hasCachedBaseRopePos = true;
            }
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
            if (_isManualInspectionOverride)
            {
                return;
            }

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
            if (_isManualInspectionOverride)
            {
                return;
            }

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

            if (timerRoot != null && timerRoot != gameObject && !timerRoot.activeSelf)
            {
                timerRoot.SetActive(true);
            }
            SetVisualChildrenActive(true);

            UpdatePromptLabel(payload.turnsRemaining);
            UpdateVisuals(1f);
        }

        private void HandleDisconnected(string _)
        {
            if (_isManualInspectionOverride)
            {
                return;
            }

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
            if (!_isManualInspectionOverride)
            {
                HideTimer();
            }
        }

        private void StartPreviewLoop()
        {
            _turnDuration = Mathf.Max(5f, previewTurnDuration);
            _remainingSeconds = _turnDuration;
            _isSuddenDeath = previewSuddenDeath;
            _isLocalPlayerTurn = true;
            _currentActorName = "阿喵";
            _isRunning = true;

            if (timerRoot != null && timerRoot != gameObject)
            {
                timerRoot.SetActive(true);
            }
            SetVisualChildrenActive(true);

            UpdatePromptLabel(1);
            UpdateVisuals(1f);
        }

        private void HideTimer()
        {
            _isRunning = false;
            StopAllParticles();
            if (timerRoot != null && timerRoot != gameObject)
            {
                timerRoot.SetActive(false);
            }
            else
            {
                SetVisualChildrenActive(false);
            }
        }

        private bool IsTimerVisualVisible()
        {
            if (timerRoot != null && timerRoot != gameObject)
            {
                return timerRoot.activeSelf;
            }

            return ropeContainerRect != null && ropeContainerRect.gameObject.activeSelf;
        }

        private void SetVisualChildrenActive(bool active)
        {
            int childCount = transform.childCount;
            for (int i = 0; i < childCount; i++)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if (child.activeSelf != active)
                {
                    child.SetActive(active);
                }
            }
        }

        private void StopAllParticles()
        {
            if (pixelFireParticles != null && pixelFireParticles.isPlaying)
            {
                pixelFireParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            if (fallingAshParticles != null && fallingAshParticles.isPlaying)
            {
                fallingAshParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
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
            turnPromptText.text = _isLocalPlayerTurn
                ? $"你的回合{multiTurnTag}{modeTag}"
                : $"{_currentActorName} 思考中{multiTurnTag}{modeTag}";

            if (vfxConfig != null)
            {
                turnPromptText.color = _isSuddenDeath ? vfxConfig.suddenDeathPromptColor : vfxConfig.normalPromptColor;
            }
        }

        private void UpdateVisuals(float dt)
        {
            float ratio = CurrentRatio;
            float threshold = vfxConfig != null ? vfxConfig.criticalThreshold : 0.30f;
            bool isCritical = _isSuddenDeath || ratio <= threshold;

            float blendSpeed = vfxConfig != null ? vfxConfig.stateTransitionSpeed : 8f;
            float targetBlend = isCritical ? 1f : 0f;
            float lerpT = dt >= 1f ? 1f : (1f - Mathf.Exp(-Mathf.Max(1f, blendSpeed) * dt));
            _criticalBlend = Mathf.Lerp(_criticalBlend, targetBlend, lerpT);

            ApplyRopeShaderParams(ratio);
            UpdateSecondsText(isCritical);
            UpdateBurnPointAndShake(ratio);
            UpdateFireParticles(ratio, isCritical);
            UpdateAshParticles(ratio);
        }

        private void ApplyRopeShaderParams(float ratio)
        {
            Material mat = _runtimeRopeMaterial != null
                ? _runtimeRopeMaterial
                : (cartoonRopeImage != null ? cartoonRopeImage.material : null);
            if (mat == null)
            {
                return;
            }

            mat.SetFloat(ProgressPropId, ratio);
            mat.SetFloat(CriticalFactorPropId, _criticalBlend);

            if (vfxConfig != null)
            {
                mat.SetFloat(AshLengthPropId, vfxConfig.ashLength);
                mat.SetFloat(EmberWidthPropId, vfxConfig.emberWidth);
                mat.SetFloat(NoiseAmpPropId, vfxConfig.jaggedNoiseAmp);
                mat.SetFloat(ScrollSpeedPropId, Mathf.Lerp(vfxConfig.normalFlickerSpeed, vfxConfig.criticalFlickerSpeed, _criticalBlend));
                mat.SetColor(NormalEmberColorPropId, vfxConfig.normalEmberHdrColor);
                mat.SetColor(CriticalEmberColorPropId, vfxConfig.criticalEmberHdrColor);
                mat.SetColor(AshColorPropId, vfxConfig.ashColor);
            }
        }

        private void UpdateSecondsText(bool isCritical)
        {
            if (remainingSecondsText == null)
            {
                return;
            }

            remainingSecondsText.text = $"{Mathf.CeilToInt(_remainingSeconds)}s";
            if (vfxConfig != null)
            {
                remainingSecondsText.color = isCritical ? vfxConfig.criticalSecondsColor : vfxConfig.normalSecondsColor;
            }
            else
            {
                remainingSecondsText.color = isCritical ? new Color(0.32f, 0.90f, 1.00f, 1f) : Color.white;
            }
        }

        private void UpdateBurnPointAndShake(float ratio)
        {
            if (cartoonRopeImage == null || burnPointRect == null)
            {
                return;
            }

            Rect ropeRect = cartoonRopeImage.rectTransform.rect;
            float tipX = ropeRect.xMin + ropeRect.width * ratio;

            Vector2 ropeShake = Vector2.zero;
            Vector2 burnShake = Vector2.zero;

            if (_criticalBlend > 0.01f && vfxConfig != null)
            {
                float freq = vfxConfig.criticalShakeFrequency;
                float t = Time.unscaledTime * freq;
                float sx = Mathf.Sin(t * 1.13f) + 0.5f * Mathf.Cos(t * 2.41f);
                float sy = Mathf.Cos(t * 1.37f) + 0.5f * Mathf.Sin(t * 2.17f);

                ropeShake = new Vector2(sx * 0.45f, sy * 0.75f) * (vfxConfig.criticalRopeShakeAmp * _criticalBlend);
                burnShake = new Vector2(sx * 0.85f, sy * 0.85f) * (vfxConfig.criticalBurnPointShakeAmp * _criticalBlend);
            }

            if (ropeContainerRect != null && _hasCachedBaseRopePos)
            {
                ropeContainerRect.anchoredPosition = _baseRopeAnchoredPos + ropeShake;
            }

            burnPointRect.anchoredPosition = new Vector2(tipX + burnPointOffset.x + burnShake.x, burnPointOffset.y + burnShake.y);
        }

        private void UpdateFireParticles(float ratio, bool isCritical)
        {
            if (pixelFireParticles == null)
            {
                return;
            }

            bool active = ratio > 0.005f;
            if (!active)
            {
                if (pixelFireParticles.isPlaying)
                {
                    pixelFireParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
                return;
            }

            if (!pixelFireParticles.isPlaying)
            {
                pixelFireParticles.Play(true);
            }

            FuseFireStateParams red = vfxConfig != null ? vfxConfig.normalFire : FuseVfxConfigSO.CreateDefaultNormalFire();
            FuseFireStateParams blue = vfxConfig != null ? vfxConfig.criticalFire : FuseVfxConfigSO.CreateDefaultCriticalFire();
            float k = _criticalBlend;

            var main = pixelFireParticles.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(
                Mathf.Lerp(red.lifetimeMin, blue.lifetimeMin, k),
                Mathf.Lerp(red.lifetimeMax, blue.lifetimeMax, k));
            main.startSpeed = new ParticleSystem.MinMaxCurve(
                Mathf.Lerp(red.startSpeedMin, blue.startSpeedMin, k),
                Mathf.Lerp(red.startSpeedMax, blue.startSpeedMax, k));
            main.startSize = new ParticleSystem.MinMaxCurve(
                Mathf.Lerp(red.sizeMin, blue.sizeMin, k),
                Mathf.Lerp(red.sizeMax, blue.sizeMax, k));

            var emission = pixelFireParticles.emission;
            emission.rateOverTime = Mathf.Lerp(red.emissionRate, blue.emissionRate, k);

            var shape = pixelFireParticles.shape;
            // 像素火焰粒子朝向为 (0, 90, 0) 水平向右喷射：X 为纵深、Y 为火焰上下粗细、Z 为沿麻绳厚度
            shape.scale = new Vector3(
                1f,
                Mathf.Lerp(red.emitterWidth, blue.emitterWidth, k),
                Mathf.Lerp(red.emitterHeight, blue.emitterHeight, k));

            var noise = pixelFireParticles.noise;
            noise.enabled = true;
            noise.separateAxes = true;
            float noiseStrength = Mathf.Lerp(red.noiseStrength, blue.noiseStrength, k);
            noise.strengthX = 0f;
            noise.strengthY = noiseStrength;
            noise.strengthZ = noiseStrength * 0.35f;
            noise.frequency = Mathf.Lerp(red.noiseFrequency, blue.noiseFrequency, k);
            noise.scrollSpeed = Mathf.Lerp(red.noiseScrollSpeed, blue.noiseScrollSpeed, k);

            if (_runtimeFireMaterial != null)
            {
                _runtimeFireMaterial.SetFloat(HdrIntensityPropId, Mathf.Lerp(red.hdrIntensity, blue.hdrIntensity, k));
            }

            if (!_gradientInitialized || _lastAppliedCriticalGradient != isCritical)
            {
                _gradientInitialized = true;
                _lastAppliedCriticalGradient = isCritical;
                var col = pixelFireParticles.colorOverLifetime;
                col.enabled = true;
                Gradient targetGrad = isCritical ? blue.colorOverLifetime : red.colorOverLifetime;
                if (targetGrad != null)
                {
                    col.color = new ParticleSystem.MinMaxGradient(targetGrad);
                }
            }
        }

        private void UpdateAshParticles(float ratio)
        {
            if (fallingAshParticles == null)
            {
                return;
            }

            bool active = ratio > 0.005f;
            if (!active)
            {
                if (fallingAshParticles.isPlaying)
                {
                    fallingAshParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
                return;
            }

            if (!fallingAshParticles.isPlaying)
            {
                fallingAshParticles.Play(true);
            }

            if (vfxConfig != null)
            {
                var emission = fallingAshParticles.emission;
                emission.rateOverTime = Mathf.Lerp(vfxConfig.ashNormalEmissionRate, vfxConfig.ashCriticalEmissionRate, _criticalBlend);

                var main = fallingAshParticles.main;
                main.startSize = new ParticleSystem.MinMaxCurve(vfxConfig.ashSizeMin, vfxConfig.ashSizeMax);
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            LanNetworkClient client,
            FuseVfxConfigSO config,
            GameObject root,
            RectTransform ropeContainer,
            Image ropeImg,
            RectTransform burnPoint,
            ParticleSystem firePs,
            ParticleSystem ashPs,
            Text promptText,
            Text secondsText)
        {
            networkClient = client;
            vfxConfig = config;
            timerRoot = root;
            ropeContainerRect = ropeContainer;
            cartoonRopeImage = ropeImg;
            burnPointRect = burnPoint;
            pixelFireParticles = firePs;
            fallingAshParticles = ashPs;
            turnPromptText = promptText;
            remainingSecondsText = secondsText;
        }
#endif
    }
}
