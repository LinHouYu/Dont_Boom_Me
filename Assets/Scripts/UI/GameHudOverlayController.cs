using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;
using DontBoomMe.Settings;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 卡通像素风格游戏内信息 HUD 控制器：
    /// 实时显示 FPS、PING、玩家人数、幸存玩家、观战玩家，
    /// 支持根据「UI设置」动态开关各项显示、调整缩放/透明度与屏幕四角停靠，
    /// 并在 Inspector 中暴露自定义像素字体字段方便随时替换。
    /// </summary>
    public sealed class GameHudOverlayController : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private GameSettingsManager settingsManager;
        [SerializeField] private LanNetworkClient networkClient;

        [Header("HUD 根容器与样式（可在 Inspector 微调）")]
        [SerializeField] private GameObject hudRoot;
        [SerializeField] private RectTransform hudPanelRect;
        [SerializeField] private CanvasGroup hudCanvasGroup;
        [Tooltip("卡通像素字体（留空则保持预设字体；可随时拖入自定义像素 .ttf）")]
        [SerializeField] private Font hudPixelFont;
        [Tooltip("停靠屏幕角落时的边距（X=水平边距，Y=垂直边距）")]
        [SerializeField] private Vector2 cornerPadding = new Vector2(24f, 24f);
        [Tooltip("停靠左上角时避开左上角设置按钮的额外下移偏移")]
        [SerializeField] private float topLeftGearAvoidOffsetY = 104f;
        [Tooltip("FPS 数值刷新间隔（秒）")]
        [SerializeField, Min(0.1f)] private float fpsRefreshInterval = 0.35f;

        [Header("5 项信息行与文本引用")]
        [SerializeField] private GameObject fpsRow;
        [SerializeField] private Text fpsValueText;
        [SerializeField] private GameObject pingRow;
        [SerializeField] private Text pingValueText;
        [SerializeField] private GameObject totalPlayersRow;
        [SerializeField] private Text totalPlayersValueText;
        [SerializeField] private GameObject alivePlayersRow;
        [SerializeField] private Text alivePlayersValueText;
        [SerializeField] private GameObject spectatorsRow;
        [SerializeField] private Text spectatorsValueText;

        [Header("状态配色")]
        [SerializeField] private Color goodMetricColor = new Color(0.24f, 0.85f, 0.42f, 1f);
        [SerializeField] private Color warnMetricColor = new Color(0.99f, 0.78f, 0.22f, 1f);
        [SerializeField] private Color badMetricColor = new Color(0.96f, 0.34f, 0.32f, 1f);
        [SerializeField] private Color neutralMetricColor = new Color(0.99f, 0.96f, 0.88f, 1f);

        private HudDisplaySettings _currentSettings = HudDisplaySettings.CreateDefault();
        private float _fpsAccum;
        private int _fpsFrames;
        private float _fpsTimer;
        private int _cachedFps = 60;

        private void Awake()
        {
            if (settingsManager == null)
            {
                settingsManager = FindAnyObjectByType<GameSettingsManager>();
            }

            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            ApplyCustomFontIfAssigned();
        }

        private void OnEnable()
        {
            if (settingsManager != null)
            {
                settingsManager.OnSettingsApplied += HandleSettingsApplied;
                if (settingsManager.SavedSettings != null)
                {
                    ApplyHudSettings(settingsManager.SavedSettings.hud);
                }
            }
        }

        private void OnDisable()
        {
            if (settingsManager != null)
            {
                settingsManager.OnSettingsApplied -= HandleSettingsApplied;
            }
        }

        private void Update()
        {
            if (hudRoot == null || !hudRoot.activeSelf)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f)
            {
                _fpsAccum += 1f / dt;
                _fpsFrames++;
                _fpsTimer += dt;

                if (_fpsTimer >= fpsRefreshInterval)
                {
                    _cachedFps = Mathf.RoundToInt(_fpsAccum / Mathf.Max(1, _fpsFrames));
                    _fpsAccum = 0f;
                    _fpsFrames = 0;
                    _fpsTimer = 0f;
                }
            }

            RefreshMetricTexts();
        }

        private void HandleSettingsApplied(GameSettingsData data)
        {
            if (data != null)
            {
                ApplyHudSettings(data.hud);
            }
        }

        /// <summary>
        /// 将 HUD 显示设置实时应用到画面（支持预览模式与正式保存）。
        /// </summary>
        public void ApplyHudSettings(HudDisplaySettings settings)
        {
            _currentSettings = settings != null ? settings.Clone() : HudDisplaySettings.CreateDefault();

            bool anyVisible = _currentSettings.showFps
                || _currentSettings.showPing
                || _currentSettings.showTotalPlayers
                || _currentSettings.showAlivePlayers
                || _currentSettings.showSpectators;

            if (hudRoot != null)
            {
                hudRoot.SetActive(anyVisible);
            }

            SetRowActive(fpsRow, _currentSettings.showFps);
            SetRowActive(pingRow, _currentSettings.showPing);
            SetRowActive(totalPlayersRow, _currentSettings.showTotalPlayers);
            SetRowActive(alivePlayersRow, _currentSettings.showAlivePlayers);
            SetRowActive(spectatorsRow, _currentSettings.showSpectators);

            if (hudPanelRect != null)
            {
                float scale = Mathf.Clamp(_currentSettings.hudScale, 0.7f, 1.45f);
                hudPanelRect.localScale = new Vector3(scale, scale, 1f);
                ApplyCornerAnchor(_currentSettings.cornerAnchor);
            }

            if (hudCanvasGroup != null)
            {
                hudCanvasGroup.alpha = Mathf.Clamp(_currentSettings.hudOpacity, 0.35f, 1f);
            }

            RefreshMetricTexts();
        }

        private void ApplyCornerAnchor(HudCornerAnchor anchor)
        {
            if (hudPanelRect == null)
            {
                return;
            }

            switch (anchor)
            {
                case HudCornerAnchor.TopLeft:
                    hudPanelRect.anchorMin = new Vector2(0f, 1f);
                    hudPanelRect.anchorMax = new Vector2(0f, 1f);
                    hudPanelRect.pivot = new Vector2(0f, 1f);
                    hudPanelRect.anchoredPosition = new Vector2(cornerPadding.x, -(cornerPadding.y + topLeftGearAvoidOffsetY));
                    break;

                case HudCornerAnchor.BottomLeft:
                    hudPanelRect.anchorMin = new Vector2(0f, 0f);
                    hudPanelRect.anchorMax = new Vector2(0f, 0f);
                    hudPanelRect.pivot = new Vector2(0f, 0f);
                    hudPanelRect.anchoredPosition = new Vector2(cornerPadding.x, cornerPadding.y);
                    break;

                case HudCornerAnchor.BottomRight:
                    hudPanelRect.anchorMin = new Vector2(1f, 0f);
                    hudPanelRect.anchorMax = new Vector2(1f, 0f);
                    hudPanelRect.pivot = new Vector2(1f, 0f);
                    hudPanelRect.anchoredPosition = new Vector2(-cornerPadding.x, cornerPadding.y);
                    break;

                case HudCornerAnchor.TopRight:
                default:
                    hudPanelRect.anchorMin = new Vector2(1f, 1f);
                    hudPanelRect.anchorMax = new Vector2(1f, 1f);
                    hudPanelRect.pivot = new Vector2(1f, 1f);
                    hudPanelRect.anchoredPosition = new Vector2(-cornerPadding.x, -cornerPadding.y);
                    break;
            }
        }

        private void RefreshMetricTexts()
        {
            if (fpsValueText != null && _currentSettings.showFps)
            {
                fpsValueText.text = $"{_cachedFps}";
                fpsValueText.color = _cachedFps >= 50 ? goodMetricColor : (_cachedFps >= 30 ? warnMetricColor : badMetricColor);
            }

            if (pingValueText != null && _currentSettings.showPing)
            {
                if (networkClient != null && networkClient.IsConnected && networkClient.LastPingMs >= 0)
                {
                    int ping = networkClient.LastPingMs;
                    pingValueText.text = $"{ping}ms";
                    pingValueText.color = ping <= 60 ? goodMetricColor : (ping <= 150 ? warnMetricColor : badMetricColor);
                }
                else
                {
                    pingValueText.text = "--ms";
                    pingValueText.color = neutralMetricColor;
                }
            }

            var room = networkClient != null && networkClient.IsConnected ? networkClient.LatestRoomState : null;
            int totalPlayers = room != null ? Mathf.Max(room.totalPlayerCount, room.players != null ? room.players.Count : 0) : 1;
            int alivePlayers = room != null ? room.alivePlayerCount : 1;
            int spectators = room != null ? room.spectatorCount : 0;

            if (totalPlayersValueText != null && _currentSettings.showTotalPlayers)
            {
                totalPlayersValueText.text = $"{totalPlayers}";
                totalPlayersValueText.color = neutralMetricColor;
            }

            if (alivePlayersValueText != null && _currentSettings.showAlivePlayers)
            {
                alivePlayersValueText.text = $"{alivePlayers}";
                alivePlayersValueText.color = goodMetricColor;
            }

            if (spectatorsValueText != null && _currentSettings.showSpectators)
            {
                spectatorsValueText.text = $"{spectators}";
                spectatorsValueText.color = spectators > 0 ? warnMetricColor : neutralMetricColor;
            }
        }

        private void ApplyCustomFontIfAssigned()
        {
            if (hudPixelFont == null || hudRoot == null)
            {
                return;
            }

            Text[] allTexts = hudRoot.GetComponentsInChildren<Text>(includeInactive: true);
            for (int i = 0; i < allTexts.Length; i++)
            {
                allTexts[i].font = hudPixelFont;
            }
        }

        private static void SetRowActive(GameObject row, bool active)
        {
            if (row != null && row.activeSelf != active)
            {
                row.SetActive(active);
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameSettingsManager manager,
            LanNetworkClient client,
            GameObject root,
            RectTransform panelRect,
            CanvasGroup canvasGroup,
            Font pixelFont,
            GameObject fpsObj,
            Text fpsText,
            GameObject pingObj,
            Text pingText,
            GameObject totalObj,
            Text totalText,
            GameObject aliveObj,
            Text aliveText,
            GameObject specObj,
            Text specText)
        {
            settingsManager = manager;
            networkClient = client;
            hudRoot = root;
            hudPanelRect = panelRect;
            hudCanvasGroup = canvasGroup;
            hudPixelFont = pixelFont;
            fpsRow = fpsObj;
            fpsValueText = fpsText;
            pingRow = pingObj;
            pingValueText = pingText;
            totalPlayersRow = totalObj;
            totalPlayersValueText = totalText;
            alivePlayersRow = aliveObj;
            alivePlayersValueText = aliveText;
            spectatorsRow = specObj;
            spectatorsValueText = specText;
        }
#endif
    }
}
