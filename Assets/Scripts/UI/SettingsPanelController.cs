using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Settings;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 全屏掉落设置面板控制器：
    /// 1) 从上往下掉落覆盖整个游戏画面，关闭时向上移出画面
    /// 2) 顶部居中切页栏支持「视角设置」与「UI设置」左右切换（已彻底移除俯视视角）
    /// 3) 「视角设置」页调节第一人称 FOV、摄像机高度、摄像机角度（仅限 Rotation X 轴）
    /// 4) 「UI设置」页调节 5 项 HUD 显示开关（FPS / PING / 玩家人数 / 幸存玩家 / 观战玩家）、HUD 位置、缩放与透明度
    /// 5) 两个页面均支持「预览画面」（隐藏面板并在预览条中实时微调）、重置（带确认弹窗）、保存和应用（写入本地 JSON）与未保存离开确认
    /// </summary>
    public sealed class SettingsPanelController : MonoBehaviour
    {
        [Header("核心管理器引用")]
        [SerializeField] private GameSettingsManager settingsManager;

        [Header("全屏设置面板根与动画")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private RectTransform panelRect;
        [Tooltip("面板从顶部掉落覆盖画面的动画时长（秒）")]
        [SerializeField, Min(0.05f)] private float dropInDuration = 0.36f;
        [Tooltip("面板向上移出画面的动画时长（秒）")]
        [SerializeField, Min(0.05f)] private float slideOutDuration = 0.28f;

        [Header("顶部与底部主功能按钮")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button resetButton;
        [SerializeField] private Button previewButton;
        [SerializeField] private Button saveAndApplyButton;
        [SerializeField] private Text statusHintText;

        [Header("设置分页左右切换（PerspectiveModeRow 居中，无 ModeCaption）")]
        [SerializeField] private Button prevPageButton;
        [SerializeField] private Button nextPageButton;
        [SerializeField] private Text pageLabelText;

        [Header("分页容器")]
        [SerializeField] private GameObject perspectivePageRoot;
        [SerializeField] private GameObject uiSettingsPageRoot;

        [Header("视角设置：摄像机参数滑条与数值显示")]
        [SerializeField] private Slider fovSlider;
        [SerializeField] private Text fovValueText;
        [SerializeField] private Slider heightSlider;
        [SerializeField] private Text heightValueText;
        [SerializeField] private Slider pitchXSlider;
        [SerializeField] private Text pitchXValueText;

        [Header("第一人称滑条范围（可在 Inspector 微调）")]
        [SerializeField] private Vector2 firstPersonFovRange = new Vector2(28f, 75f);
        [SerializeField] private Vector2 firstPersonHeightRange = new Vector2(2.5f, 9.5f);
        [SerializeField] private Vector2 firstPersonPitchRange = new Vector2(10f, 65f);

        [Header("UI设置：5 项显示开关按钮")]
        [SerializeField] private Button toggleFpsButton;
        [SerializeField] private Text toggleFpsStateText;
        [SerializeField] private Button togglePingButton;
        [SerializeField] private Text togglePingStateText;
        [SerializeField] private Button toggleTotalPlayersButton;
        [SerializeField] private Text toggleTotalPlayersStateText;
        [SerializeField] private Button toggleAlivePlayersButton;
        [SerializeField] private Text toggleAlivePlayersStateText;
        [SerializeField] private Button toggleSpectatorsButton;
        [SerializeField] private Text toggleSpectatorsStateText;

        [Header("UI设置：HUD 角落位置与缩放/透明度")]
        [SerializeField] private Button prevHudCornerButton;
        [SerializeField] private Button nextHudCornerButton;
        [SerializeField] private Text hudCornerLabelText;
        [SerializeField] private Slider hudScaleSlider;
        [SerializeField] private Text hudScaleValueText;
        [SerializeField] private Slider hudOpacitySlider;
        [SerializeField] private Text hudOpacityValueText;

        [Header("开关状态按钮配色")]
        [SerializeField] private Color toggleOnColor = new Color(0.24f, 0.78f, 0.36f, 1f);
        [SerializeField] private Color toggleOffColor = new Color(0.68f, 0.64f, 0.56f, 1f);

        [Header("预览模式悬浮条（支持直接切换 HUD 角落位置）")]
        [SerializeField] private GameObject previewOverlayRoot;
        [SerializeField] private Button exitPreviewButton;
        [SerializeField] private Button previewCycleHudCornerButton;
        [SerializeField] private Text previewHintText;

        [Header("未保存修改确认弹窗")]
        [SerializeField] private GameObject unsavedDialogRoot;
        [SerializeField] private Button unsavedSaveAndReturnButton;
        [SerializeField] private Button unsavedDiscardButton;
        [SerializeField] private Button unsavedCancelButton;

        [Header("重置确认弹窗")]
        [SerializeField] private GameObject resetDialogRoot;
        [SerializeField] private Button resetConfirmButton;
        [SerializeField] private Button resetCancelButton;

        private PauseMenuController ownerPauseMenu;
        private SettingsPageType currentPage = SettingsPageType.Perspective;
        private bool isOpen;
        private bool isPreviewing;
        private bool suppressSliderEvents;
        private Coroutine panelAnimCoroutine;
        private Coroutine statusHintCoroutine;

        public bool IsOpen => isOpen;
        public bool IsPreviewing => isPreviewing;

        private void Awake()
        {
            if (settingsManager == null)
            {
                settingsManager = FindAnyObjectByType<GameSettingsManager>();
            }

            BindUIEvents();
            HideAllImmediate();
        }

        private void OnDestroy()
        {
            UnbindUIEvents();
        }

        /// <summary>
        /// 打开全屏设置面板（从上往下掉落覆盖整个游戏画面）。
        /// </summary>
        public void OpenPanel(PauseMenuController pauseMenu)
        {
            ownerPauseMenu = pauseMenu;
            if (settingsManager == null)
            {
                settingsManager = FindAnyObjectByType<GameSettingsManager>();
            }

            settingsManager?.BeginEditSession();
            currentPage = SettingsPageType.Perspective;
            isOpen = true;
            isPreviewing = false;

            if (previewOverlayRoot != null) previewOverlayRoot.SetActive(false);
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
            if (resetDialogRoot != null) resetDialogRoot.SetActive(false);
            if (panelRoot != null) panelRoot.SetActive(true);

            RefreshUIFromDraft();
            SetStatusHint(string.Empty);
            StartPanelAnimation(opening: true, onCompleted: null);
        }

        /// <summary>
        /// 以向上滑出画面的动画关闭设置面板。
        /// </summary>
        public void ClosePanelWithAnimation()
        {
            if (!isOpen)
            {
                return;
            }

            isOpen = false;
            isPreviewing = false;

            if (previewOverlayRoot != null) previewOverlayRoot.SetActive(false);
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
            if (resetDialogRoot != null) resetDialogRoot.SetActive(false);

            StartPanelAnimation(opening: false, onCompleted: () =>
            {
                if (panelRoot != null)
                {
                    panelRoot.SetActive(false);
                }

                ownerPauseMenu?.OnSettingsPanelClosed();
            });
        }

        private void BindUIEvents()
        {
            if (backButton != null) backButton.onClick.AddListener(OnBackClicked);
            if (resetButton != null) resetButton.onClick.AddListener(OnResetClicked);
            if (previewButton != null) previewButton.onClick.AddListener(OnPreviewClicked);
            if (saveAndApplyButton != null) saveAndApplyButton.onClick.AddListener(OnSaveAndApplyClicked);

            if (prevPageButton != null) prevPageButton.onClick.AddListener(OnSwitchPageClicked);
            if (nextPageButton != null) nextPageButton.onClick.AddListener(OnSwitchPageClicked);

            if (fovSlider != null) fovSlider.onValueChanged.AddListener(OnFovSliderChanged);
            if (heightSlider != null) heightSlider.onValueChanged.AddListener(OnHeightSliderChanged);
            if (pitchXSlider != null) pitchXSlider.onValueChanged.AddListener(OnPitchXSliderChanged);

            if (toggleFpsButton != null) toggleFpsButton.onClick.AddListener(() => ToggleHudOption(0));
            if (togglePingButton != null) togglePingButton.onClick.AddListener(() => ToggleHudOption(1));
            if (toggleTotalPlayersButton != null) toggleTotalPlayersButton.onClick.AddListener(() => ToggleHudOption(2));
            if (toggleAlivePlayersButton != null) toggleAlivePlayersButton.onClick.AddListener(() => ToggleHudOption(3));
            if (toggleSpectatorsButton != null) toggleSpectatorsButton.onClick.AddListener(() => ToggleHudOption(4));

            if (prevHudCornerButton != null) prevHudCornerButton.onClick.AddListener(() => StepHudCorner(-1));
            if (nextHudCornerButton != null) nextHudCornerButton.onClick.AddListener(() => StepHudCorner(1));
            if (hudScaleSlider != null) hudScaleSlider.onValueChanged.AddListener(OnHudScaleChanged);
            if (hudOpacitySlider != null) hudOpacitySlider.onValueChanged.AddListener(OnHudOpacityChanged);

            if (exitPreviewButton != null) exitPreviewButton.onClick.AddListener(OnExitPreviewClicked);
            if (previewCycleHudCornerButton != null) previewCycleHudCornerButton.onClick.AddListener(OnPreviewCycleHudCornerClicked);

            if (unsavedSaveAndReturnButton != null) unsavedSaveAndReturnButton.onClick.AddListener(OnUnsavedSaveAndReturn);
            if (unsavedDiscardButton != null) unsavedDiscardButton.onClick.AddListener(OnUnsavedDiscardAndReturn);
            if (unsavedCancelButton != null) unsavedCancelButton.onClick.AddListener(OnUnsavedCancel);

            if (resetConfirmButton != null) resetConfirmButton.onClick.AddListener(OnResetConfirmed);
            if (resetCancelButton != null) resetCancelButton.onClick.AddListener(OnResetCancelled);
        }

        private void UnbindUIEvents()
        {
            if (backButton != null) backButton.onClick.RemoveAllListeners();
            if (resetButton != null) resetButton.onClick.RemoveAllListeners();
            if (previewButton != null) previewButton.onClick.RemoveAllListeners();
            if (saveAndApplyButton != null) saveAndApplyButton.onClick.RemoveAllListeners();
            if (prevPageButton != null) prevPageButton.onClick.RemoveAllListeners();
            if (nextPageButton != null) nextPageButton.onClick.RemoveAllListeners();
            if (fovSlider != null) fovSlider.onValueChanged.RemoveAllListeners();
            if (heightSlider != null) heightSlider.onValueChanged.RemoveAllListeners();
            if (pitchXSlider != null) pitchXSlider.onValueChanged.RemoveAllListeners();
            if (toggleFpsButton != null) toggleFpsButton.onClick.RemoveAllListeners();
            if (togglePingButton != null) togglePingButton.onClick.RemoveAllListeners();
            if (toggleTotalPlayersButton != null) toggleTotalPlayersButton.onClick.RemoveAllListeners();
            if (toggleAlivePlayersButton != null) toggleAlivePlayersButton.onClick.RemoveAllListeners();
            if (toggleSpectatorsButton != null) toggleSpectatorsButton.onClick.RemoveAllListeners();
            if (prevHudCornerButton != null) prevHudCornerButton.onClick.RemoveAllListeners();
            if (nextHudCornerButton != null) nextHudCornerButton.onClick.RemoveAllListeners();
            if (hudScaleSlider != null) hudScaleSlider.onValueChanged.RemoveAllListeners();
            if (hudOpacitySlider != null) hudOpacitySlider.onValueChanged.RemoveAllListeners();
            if (exitPreviewButton != null) exitPreviewButton.onClick.RemoveAllListeners();
            if (previewCycleHudCornerButton != null) previewCycleHudCornerButton.onClick.RemoveAllListeners();
            if (unsavedSaveAndReturnButton != null) unsavedSaveAndReturnButton.onClick.RemoveAllListeners();
            if (unsavedDiscardButton != null) unsavedDiscardButton.onClick.RemoveAllListeners();
            if (unsavedCancelButton != null) unsavedCancelButton.onClick.RemoveAllListeners();
            if (resetConfirmButton != null) resetConfirmButton.onClick.RemoveAllListeners();
            if (resetCancelButton != null) resetCancelButton.onClick.RemoveAllListeners();
        }

        private void OnSwitchPageClicked()
        {
            currentPage = currentPage == SettingsPageType.Perspective
                ? SettingsPageType.UiDisplay
                : SettingsPageType.Perspective;

            RefreshUIFromDraft();
        }

        private void OnFovSliderChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings?.firstPerson == null) return;
            settingsManager.DraftSettings.firstPerson.fov = value;
            UpdatePerspectiveValueLabels();
            UpdateDirtyHint();
        }

        private void OnHeightSliderChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings?.firstPerson == null) return;
            settingsManager.DraftSettings.firstPerson.cameraHeight = value;
            UpdatePerspectiveValueLabels();
            UpdateDirtyHint();
        }

        private void OnPitchXSliderChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings?.firstPerson == null) return;
            settingsManager.DraftSettings.firstPerson.cameraPitchX = value;
            UpdatePerspectiveValueLabels();
            UpdateDirtyHint();
        }

        private void ToggleHudOption(int index)
        {
            HudDisplaySettings hud = settingsManager?.DraftSettings?.hud;
            if (hud == null) return;

            switch (index)
            {
                case 0: hud.showFps = !hud.showFps; break;
                case 1: hud.showPing = !hud.showPing; break;
                case 2: hud.showTotalPlayers = !hud.showTotalPlayers; break;
                case 3: hud.showAlivePlayers = !hud.showAlivePlayers; break;
                case 4: hud.showSpectators = !hud.showSpectators; break;
            }

            RefreshHudControls();
            UpdateDirtyHint();
        }

        private void StepHudCorner(int delta)
        {
            HudDisplaySettings hud = settingsManager?.DraftSettings?.hud;
            if (hud == null) return;

            int count = 4;
            int next = ((int)hud.cornerAnchor + delta + count) % count;
            hud.cornerAnchor = (HudCornerAnchor)next;
            RefreshHudControls();
            UpdateDirtyHint();

            if (isPreviewing)
            {
                settingsManager.ApplyDraftPreview();
            }
        }

        private void OnHudScaleChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings?.hud == null) return;
            settingsManager.DraftSettings.hud.hudScale = value;
            UpdateHudSliderLabels();
            UpdateDirtyHint();
        }

        private void OnHudOpacityChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings?.hud == null) return;
            settingsManager.DraftSettings.hud.hudOpacity = value;
            UpdateHudSliderLabels();
            UpdateDirtyHint();
        }

        private void OnPreviewClicked()
        {
            if (!isOpen || isPreviewing) return;

            isPreviewing = true;
            settingsManager?.ApplyDraftPreview();

            if (panelRoot != null) panelRoot.SetActive(false);
            if (previewOverlayRoot != null) previewOverlayRoot.SetActive(true);

            bool isUiPage = currentPage == SettingsPageType.UiDisplay;
            if (previewCycleHudCornerButton != null)
            {
                previewCycleHudCornerButton.gameObject.SetActive(isUiPage);
            }

            if (previewHintText != null)
            {
                previewHintText.text = isUiPage
                    ? "UI 预览模式（可点右侧按钮切换 HUD 角落）"
                    : "视角预览模式（点击返回继续微调）";
            }
        }

        private void OnPreviewCycleHudCornerClicked()
        {
            StepHudCorner(1);
            settingsManager?.ApplyDraftPreview();
        }

        private void OnExitPreviewClicked()
        {
            if (!isPreviewing) return;

            isPreviewing = false;
            if (previewOverlayRoot != null) previewOverlayRoot.SetActive(false);
            if (panelRoot != null) panelRoot.SetActive(true);

            RefreshUIFromDraft();
            if (panelRect != null)
            {
                panelRect.anchoredPosition = Vector2.zero;
            }
        }

        private void OnSaveAndApplyClicked()
        {
            if (settingsManager == null) return;
            settingsManager.SaveAndApplyDraft();
            ShowTransientHint("已保存并应用到本地配置文件");
        }

        private void OnResetClicked()
        {
            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(true);
            }
            else
            {
                OnResetConfirmed();
            }
        }

        private void OnResetConfirmed()
        {
            if (resetDialogRoot != null) resetDialogRoot.SetActive(false);
            if (settingsManager == null) return;

            settingsManager.ResetDraftToDefaults();
            RefreshUIFromDraft();
            ShowTransientHint("已恢复默认草稿，点击「保存和应用」后写入配置");
        }

        private void OnResetCancelled()
        {
            if (resetDialogRoot != null) resetDialogRoot.SetActive(false);
        }

        private void OnBackClicked()
        {
            if (settingsManager != null && settingsManager.HasUnsavedChanges)
            {
                if (unsavedDialogRoot != null)
                {
                    unsavedDialogRoot.SetActive(true);
                    return;
                }
            }

            settingsManager?.DiscardDraftAndRestore();
            ClosePanelWithAnimation();
        }

        private void OnUnsavedSaveAndReturn()
        {
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
            settingsManager?.SaveAndApplyDraft();
            ClosePanelWithAnimation();
        }

        private void OnUnsavedDiscardAndReturn()
        {
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
            settingsManager?.DiscardDraftAndRestore();
            ClosePanelWithAnimation();
        }

        private void OnUnsavedCancel()
        {
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
        }

        private void RefreshUIFromDraft()
        {
            GameSettingsData draft = settingsManager?.DraftSettings;
            if (draft == null) return;

            bool isPerspective = currentPage == SettingsPageType.Perspective;
            if (pageLabelText != null)
            {
                pageLabelText.text = isPerspective ? "视角设置" : "UI设置";
            }

            if (perspectivePageRoot != null) perspectivePageRoot.SetActive(isPerspective);
            if (uiSettingsPageRoot != null) uiSettingsPageRoot.SetActive(!isPerspective);

            suppressSliderEvents = true;

            CameraModeSettings fp = draft.firstPerson ?? new CameraModeSettings(42f, 5.15f, 29f);
            if (fovSlider != null)
            {
                fovSlider.minValue = firstPersonFovRange.x;
                fovSlider.maxValue = firstPersonFovRange.y;
                fovSlider.value = Mathf.Clamp(fp.fov, fovSlider.minValue, fovSlider.maxValue);
            }

            if (heightSlider != null)
            {
                heightSlider.minValue = firstPersonHeightRange.x;
                heightSlider.maxValue = firstPersonHeightRange.y;
                heightSlider.value = Mathf.Clamp(fp.cameraHeight, heightSlider.minValue, heightSlider.maxValue);
            }

            if (pitchXSlider != null)
            {
                pitchXSlider.minValue = firstPersonPitchRange.x;
                pitchXSlider.maxValue = firstPersonPitchRange.y;
                pitchXSlider.value = Mathf.Clamp(fp.cameraPitchX, pitchXSlider.minValue, pitchXSlider.maxValue);
            }

            HudDisplaySettings hud = draft.hud ?? HudDisplaySettings.CreateDefault();
            if (hudScaleSlider != null)
            {
                hudScaleSlider.minValue = 0.7f;
                hudScaleSlider.maxValue = 1.45f;
                hudScaleSlider.value = Mathf.Clamp(hud.hudScale, 0.7f, 1.45f);
            }

            if (hudOpacitySlider != null)
            {
                hudOpacitySlider.minValue = 0.35f;
                hudOpacitySlider.maxValue = 1.0f;
                hudOpacitySlider.value = Mathf.Clamp(hud.hudOpacity, 0.35f, 1.0f);
            }

            suppressSliderEvents = false;

            UpdatePerspectiveValueLabels();
            RefreshHudControls();
            UpdateDirtyHint();
        }

        private void UpdatePerspectiveValueLabels()
        {
            CameraModeSettings fp = settingsManager?.DraftSettings?.firstPerson;
            if (fp == null) return;

            if (fovValueText != null) fovValueText.text = $"{fp.fov:F1}°";
            if (heightValueText != null) heightValueText.text = $"{fp.cameraHeight:F2}";
            if (pitchXValueText != null) pitchXValueText.text = $"{fp.cameraPitchX:F1}°";
        }

        private void RefreshHudControls()
        {
            HudDisplaySettings hud = settingsManager?.DraftSettings?.hud;
            if (hud == null) return;

            ApplyToggleVisual(toggleFpsButton, toggleFpsStateText, hud.showFps);
            ApplyToggleVisual(togglePingButton, togglePingStateText, hud.showPing);
            ApplyToggleVisual(toggleTotalPlayersButton, toggleTotalPlayersStateText, hud.showTotalPlayers);
            ApplyToggleVisual(toggleAlivePlayersButton, toggleAlivePlayersStateText, hud.showAlivePlayers);
            ApplyToggleVisual(toggleSpectatorsButton, toggleSpectatorsStateText, hud.showSpectators);

            if (hudCornerLabelText != null)
            {
                hudCornerLabelText.text = GetCornerDisplayName(hud.cornerAnchor);
            }

            UpdateHudSliderLabels();
        }

        private void UpdateHudSliderLabels()
        {
            HudDisplaySettings hud = settingsManager?.DraftSettings?.hud;
            if (hud == null) return;

            if (hudScaleValueText != null) hudScaleValueText.text = $"{Mathf.RoundToInt(hud.hudScale * 100f)}%";
            if (hudOpacityValueText != null) hudOpacityValueText.text = $"{Mathf.RoundToInt(hud.hudOpacity * 100f)}%";
        }

        private void ApplyToggleVisual(Button btn, Text label, bool isOn)
        {
            if (label != null)
            {
                label.text = isOn ? "开启" : "关闭";
            }

            if (btn != null)
            {
                Image img = btn.GetComponent<Image>();
                if (img != null)
                {
                    img.color = isOn ? toggleOnColor : toggleOffColor;
                }
            }
        }

        private static string GetCornerDisplayName(HudCornerAnchor anchor) => anchor switch
        {
            HudCornerAnchor.TopRight => "右上角",
            HudCornerAnchor.TopLeft => "左上角",
            HudCornerAnchor.BottomLeft => "左下角",
            HudCornerAnchor.BottomRight => "右下角",
            _ => "右上角"
        };

        private void UpdateDirtyHint()
        {
            if (settingsManager != null && settingsManager.HasUnsavedChanges)
            {
                SetStatusHint("有未保存的改动（点击右下角「保存和应用」生效）");
            }
            else
            {
                SetStatusHint(string.Empty);
            }
        }

        private void ShowTransientHint(string message)
        {
            SetStatusHint(message);
            if (statusHintCoroutine != null)
            {
                StopCoroutine(statusHintCoroutine);
            }

            statusHintCoroutine = StartCoroutine(ClearHintAfterDelayRoutine(2.2f));
        }

        private IEnumerator ClearHintAfterDelayRoutine(float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            UpdateDirtyHint();
            statusHintCoroutine = null;
        }

        private void SetStatusHint(string text)
        {
            if (statusHintText != null)
            {
                statusHintText.text = text;
            }
        }

        private void HideAllImmediate()
        {
            isOpen = false;
            isPreviewing = false;

            if (panelRoot != null) panelRoot.SetActive(false);
            if (previewOverlayRoot != null) previewOverlayRoot.SetActive(false);
            if (unsavedDialogRoot != null) unsavedDialogRoot.SetActive(false);
            if (resetDialogRoot != null) resetDialogRoot.SetActive(false);
        }

        private void StartPanelAnimation(bool opening, System.Action onCompleted)
        {
            if (panelAnimCoroutine != null)
            {
                StopCoroutine(panelAnimCoroutine);
            }

            panelAnimCoroutine = StartCoroutine(PanelDropAnimationRoutine(opening, onCompleted));
        }

        private IEnumerator PanelDropAnimationRoutine(bool opening, System.Action onCompleted)
        {
            if (panelRect == null)
            {
                onCompleted?.Invoke();
                panelAnimCoroutine = null;
                yield break;
            }

            float panelHeight = panelRect.rect.height;
            if (panelHeight <= 10f)
            {
                Canvas parentCanvas = panelRect.GetComponentInParent<Canvas>();
                if (parentCanvas != null)
                {
                    RectTransform canvasRect = parentCanvas.GetComponent<RectTransform>();
                    if (canvasRect != null && canvasRect.rect.height > 10f)
                    {
                        panelHeight = canvasRect.rect.height;
                    }
                }
            }

            if (panelHeight <= 10f)
            {
                panelHeight = 1080f;
            }

            float topHiddenY = panelHeight + 80f;
            Vector2 startPos = opening ? new Vector2(0f, topHiddenY) : panelRect.anchoredPosition;
            Vector2 endPos = opening ? Vector2.zero : new Vector2(0f, topHiddenY);

            panelRect.anchoredPosition = startPos;
            float duration = opening ? dropInDuration : slideOutDuration;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = opening ? EaseOutBackSoft(t) : EaseInCubic(t);
                panelRect.anchoredPosition = Vector2.LerpUnclamped(startPos, endPos, eased);
                yield return null;
            }

            panelRect.anchoredPosition = endPos;
            panelAnimCoroutine = null;
            onCompleted?.Invoke();
        }

        private static float EaseOutBackSoft(float t)
        {
            const float c1 = 1.05f;
            const float c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }

        private static float EaseInCubic(float t)
        {
            return t * t * t;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameSettingsManager manager,
            GameObject root,
            RectTransform rect,
            Button backBtn,
            Button resetBtn,
            Button previewBtn,
            Button saveBtn,
            Text hintText,
            Button prevPageBtn,
            Button nextPageBtn,
            Text pageLabel,
            GameObject perspectiveRoot,
            GameObject uiRoot,
            Slider fov,
            Text fovVal,
            Slider height,
            Text heightVal,
            Slider pitch,
            Text pitchVal,
            Button fpsBtn,
            Text fpsText,
            Button pingBtn,
            Text pingText,
            Button totalBtn,
            Text totalText,
            Button aliveBtn,
            Text aliveText,
            Button specBtn,
            Text specText,
            Button prevCornerBtn,
            Button nextCornerBtn,
            Text cornerLabel,
            Slider scaleSlider,
            Text scaleVal,
            Slider opacitySlider,
            Text opacityVal,
            GameObject previewRoot,
            Button exitPreviewBtn,
            Button previewCycleCornerBtn,
            Text previewHint,
            GameObject unsavedRoot,
            Button unsavedSaveBtn,
            Button unsavedDiscardBtn,
            Button unsavedCancelBtn,
            GameObject resetRoot,
            Button resetConfirmBtn,
            Button resetCancelBtn)
        {
            settingsManager = manager;
            panelRoot = root;
            panelRect = rect;
            backButton = backBtn;
            resetButton = resetBtn;
            previewButton = previewBtn;
            saveAndApplyButton = saveBtn;
            statusHintText = hintText;
            prevPageButton = prevPageBtn;
            nextPageButton = nextPageBtn;
            pageLabelText = pageLabel;
            perspectivePageRoot = perspectiveRoot;
            uiSettingsPageRoot = uiRoot;
            fovSlider = fov;
            fovValueText = fovVal;
            heightSlider = height;
            heightValueText = heightVal;
            pitchXSlider = pitch;
            pitchXValueText = pitchVal;
            toggleFpsButton = fpsBtn;
            toggleFpsStateText = fpsText;
            togglePingButton = pingBtn;
            togglePingStateText = pingText;
            toggleTotalPlayersButton = totalBtn;
            toggleTotalPlayersStateText = totalText;
            toggleAlivePlayersButton = aliveBtn;
            toggleAlivePlayersStateText = aliveText;
            toggleSpectatorsButton = specBtn;
            toggleSpectatorsStateText = specText;
            prevHudCornerButton = prevCornerBtn;
            nextHudCornerButton = nextCornerBtn;
            hudCornerLabelText = cornerLabel;
            hudScaleSlider = scaleSlider;
            hudScaleValueText = scaleVal;
            hudOpacitySlider = opacitySlider;
            hudOpacityValueText = opacityVal;
            previewOverlayRoot = previewRoot;
            exitPreviewButton = exitPreviewBtn;
            previewCycleHudCornerButton = previewCycleCornerBtn;
            previewHintText = previewHint;
            unsavedDialogRoot = unsavedRoot;
            unsavedSaveAndReturnButton = unsavedSaveBtn;
            unsavedDiscardButton = unsavedDiscardBtn;
            unsavedCancelButton = unsavedCancelBtn;
            resetDialogRoot = resetRoot;
            resetConfirmButton = resetConfirmBtn;
            resetCancelButton = resetCancelBtn;
        }
#endif
    }
}
