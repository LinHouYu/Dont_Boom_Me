using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Settings;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 全屏掉落设置面板控制器：
    /// 1) 从上往下掉落覆盖整个游戏画面，关闭时向上移出画面
    /// 2) 支持「第一人称视角」与「俯视视角」左右切换
    /// 3) 两套视角各自独立调节 FOV、摄像机高度、摄像机角度（仅限 Rotation X 轴）
    /// 4) 支持「预览」按钮（隐藏面板实时查看效果）、「重置」按钮（带确认弹窗）、「保存和应用」按钮（写入本地 JSON）
    /// 5) 右上角「返回」按钮自动检测未保存修改，弹出「保存并返回 / 放弃修改 / 取消」弹窗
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

        [Header("视角模式左右切换")]
        [SerializeField] private Button prevPerspectiveButton;
        [SerializeField] private Button nextPerspectiveButton;
        [SerializeField] private Text perspectiveLabelText;
        [SerializeField] private Text perspectiveDescText;

        [Header("摄像机参数滑条与数值显示")]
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

        [Header("俯视视角滑条范围（可在 Inspector 微调）")]
        [SerializeField] private Vector2 topDownFovRange = new Vector2(30f, 80f);
        [SerializeField] private Vector2 topDownHeightRange = new Vector2(6.5f, 18.0f);
        [SerializeField] private Vector2 topDownPitchRange = new Vector2(65f, 90f);

        [Header("预览模式悬浮条")]
        [SerializeField] private GameObject previewOverlayRoot;
        [SerializeField] private Button exitPreviewButton;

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
            isOpen = true;
            isPreviewing = false;

            if (previewOverlayRoot != null)
            {
                previewOverlayRoot.SetActive(false);
            }

            if (unsavedDialogRoot != null)
            {
                unsavedDialogRoot.SetActive(false);
            }

            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(false);
            }

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }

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

            if (unsavedDialogRoot != null)
            {
                unsavedDialogRoot.SetActive(false);
            }

            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(false);
            }

            if (previewOverlayRoot != null)
            {
                previewOverlayRoot.SetActive(false);
            }

            StartPanelAnimation(opening: false, onCompleted: () =>
            {
                if (panelRoot != null)
                {
                    panelRoot.SetActive(false);
                }

                ownerPauseMenu?.SetMenuVisibleForSettingsPreview(true);
            });
        }

        private void HandleBackClicked()
        {
            if (settingsManager != null && settingsManager.HasUnsavedChanges)
            {
                if (unsavedDialogRoot != null)
                {
                    unsavedDialogRoot.SetActive(true);
                }

                return;
            }

            // 无未保存修改，确保相机处于已保存状态并播放向上移出画面动画
            settingsManager?.DiscardDraftAndRestore();
            ClosePanelWithAnimation();
        }

        private void HandleSaveAndApplyClicked()
        {
            if (settingsManager == null)
            {
                return;
            }

            settingsManager.SaveAndApplyDraft();
            RefreshDirtyIndicator();
            ShowTemporaryHint("设置已保存并应用到本地配置");
        }

        private void HandleResetClicked()
        {
            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(true);
            }
        }

        private void HandleResetConfirmed()
        {
            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(false);
            }

            if (settingsManager == null)
            {
                return;
            }

            settingsManager.ResetDraftToDefaults();
            RefreshUIFromDraft();
            ShowTemporaryHint("已重置为默认参数（请点击「保存和应用」写入配置）");
        }

        private void HandleResetCancelled()
        {
            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(false);
            }
        }

        private void HandlePreviewClicked()
        {
            if (settingsManager == null)
            {
                return;
            }

            isPreviewing = true;
            settingsManager.ApplyDraftPreview();

            if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }

            ownerPauseMenu?.SetMenuVisibleForSettingsPreview(false);

            if (previewOverlayRoot != null)
            {
                previewOverlayRoot.SetActive(true);
            }
        }

        private void HandleExitPreviewClicked()
        {
            isPreviewing = false;

            if (previewOverlayRoot != null)
            {
                previewOverlayRoot.SetActive(false);
            }

            ownerPauseMenu?.SetMenuVisibleForSettingsPreview(true);

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }
        }

        private void HandleUnsavedSaveAndReturn()
        {
            settingsManager?.SaveAndApplyDraft();
            ClosePanelWithAnimation();
        }

        private void HandleUnsavedDiscardAndReturn()
        {
            settingsManager?.DiscardDraftAndRestore();
            ClosePanelWithAnimation();
        }

        private void HandleUnsavedCancel()
        {
            if (unsavedDialogRoot != null)
            {
                unsavedDialogRoot.SetActive(false);
            }
        }

        private void HandleSwitchPerspective(int delta)
        {
            if (settingsManager == null || settingsManager.DraftSettings == null)
            {
                return;
            }

            int modeCount = 2;
            int current = (int)settingsManager.DraftSettings.perspectiveMode;
            int next = (current + delta + modeCount) % modeCount;
            settingsManager.DraftSettings.perspectiveMode = (CameraPerspectiveMode)next;

            RefreshUIFromDraft();
        }

        private void HandleFovChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings == null)
            {
                return;
            }

            CameraModeSettings mode = GetActiveDraftModeSettings();
            mode.fov = value;
            UpdateValueLabels(mode);
            RefreshDirtyIndicator();
        }

        private void HandleHeightChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings == null)
            {
                return;
            }

            CameraModeSettings mode = GetActiveDraftModeSettings();
            mode.cameraHeight = value;
            UpdateValueLabels(mode);
            RefreshDirtyIndicator();
        }

        private void HandlePitchXChanged(float value)
        {
            if (suppressSliderEvents || settingsManager?.DraftSettings == null)
            {
                return;
            }

            CameraModeSettings mode = GetActiveDraftModeSettings();
            mode.cameraPitchX = value;
            UpdateValueLabels(mode);
            RefreshDirtyIndicator();
        }

        private void RefreshUIFromDraft()
        {
            if (settingsManager == null || settingsManager.DraftSettings == null)
            {
                return;
            }

            CameraPerspectiveMode perspective = settingsManager.DraftSettings.perspectiveMode;
            bool isTopDown = perspective == CameraPerspectiveMode.TopDown;
            CameraModeSettings mode = settingsManager.DraftSettings.GetModeSettings(perspective);

            if (perspectiveLabelText != null)
            {
                perspectiveLabelText.text = isTopDown ? "俯视视角" : "第一人称视角";
            }

            if (perspectiveDescText != null)
            {
                perspectiveDescText.text = isTopDown
                    ? "纯垂直正俯视牌桌，手牌平铺面向镜头"
                    : "经典牌桌坐姿视角，立体弧形持牌体验";
            }

            Vector2 fovRange = isTopDown ? topDownFovRange : firstPersonFovRange;
            Vector2 heightRange = isTopDown ? topDownHeightRange : firstPersonHeightRange;
            Vector2 pitchRange = isTopDown ? topDownPitchRange : firstPersonPitchRange;

            suppressSliderEvents = true;

            if (fovSlider != null)
            {
                fovSlider.minValue = fovRange.x;
                fovSlider.maxValue = fovRange.y;
                mode.fov = Mathf.Clamp(mode.fov, fovRange.x, fovRange.y);
                fovSlider.SetValueWithoutNotify(mode.fov);
            }

            if (heightSlider != null)
            {
                heightSlider.minValue = heightRange.x;
                heightSlider.maxValue = heightRange.y;
                mode.cameraHeight = Mathf.Clamp(mode.cameraHeight, heightRange.x, heightRange.y);
                heightSlider.SetValueWithoutNotify(mode.cameraHeight);
            }

            if (pitchXSlider != null)
            {
                pitchXSlider.minValue = pitchRange.x;
                pitchXSlider.maxValue = pitchRange.y;
                mode.cameraPitchX = Mathf.Clamp(mode.cameraPitchX, pitchRange.x, pitchRange.y);
                pitchXSlider.SetValueWithoutNotify(mode.cameraPitchX);
            }

            suppressSliderEvents = false;

            UpdateValueLabels(mode);
            RefreshDirtyIndicator();
        }

        private void UpdateValueLabels(CameraModeSettings mode)
        {
            if (mode == null)
            {
                return;
            }

            if (fovValueText != null)
            {
                fovValueText.text = $"{mode.fov:F1}°";
            }

            if (heightValueText != null)
            {
                heightValueText.text = $"{mode.cameraHeight:F2}";
            }

            if (pitchXValueText != null)
            {
                pitchXValueText.text = $"{mode.cameraPitchX:F1}°";
            }
        }

        private void RefreshDirtyIndicator()
        {
            if (settingsManager == null || statusHintText == null)
            {
                return;
            }

            if (statusHintCoroutine != null)
            {
                return;
            }

            statusHintText.text = settingsManager.HasUnsavedChanges
                ? "有未保存的改动（点击右下角「保存和应用」生效）"
                : string.Empty;
        }

        private void ShowTemporaryHint(string message)
        {
            if (statusHintCoroutine != null)
            {
                StopCoroutine(statusHintCoroutine);
            }

            statusHintCoroutine = StartCoroutine(TemporaryHintCoroutine(message));
        }

        private IEnumerator TemporaryHintCoroutine(string message)
        {
            SetStatusHint(message);
            yield return new WaitForSecondsRealtime(2.2f);
            statusHintCoroutine = null;
            RefreshDirtyIndicator();
        }

        private void SetStatusHint(string message)
        {
            if (statusHintText != null)
            {
                statusHintText.text = message;
            }
        }

        private CameraModeSettings GetActiveDraftModeSettings()
        {
            return settingsManager.DraftSettings.GetModeSettings(settingsManager.DraftSettings.perspectiveMode);
        }

        private void StartPanelAnimation(bool opening, System.Action onCompleted)
        {
            if (panelAnimCoroutine != null)
            {
                StopCoroutine(panelAnimCoroutine);
            }

            panelAnimCoroutine = StartCoroutine(DropPanelCoroutine(opening, onCompleted));
        }

        private IEnumerator DropPanelCoroutine(bool opening, System.Action onCompleted)
        {
            Canvas.ForceUpdateCanvases();

            float panelHeight = panelRect != null ? panelRect.rect.height : 1080f;
            if (panelHeight <= 1f)
            {
                panelHeight = 1080f;
            }

            float hiddenY = panelHeight + 80f;
            float startY = opening ? hiddenY : (panelRect != null ? panelRect.anchoredPosition.y : 0f);
            float targetY = opening ? 0f : hiddenY;

            if (opening && panelRect != null)
            {
                Vector2 p = panelRect.anchoredPosition;
                p.y = hiddenY;
                panelRect.anchoredPosition = p;
            }

            // 先渲染 1 帧起始位置，防止激活首帧的高 deltaTime 直接跳过掉落动画
            yield return null;

            float duration = opening ? dropInDuration : slideOutDuration;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float rawT = Mathf.Clamp01(elapsed / duration);
                float easedT = opening ? EaseOutCubic(rawT) : EaseInCubic(rawT);

                if (panelRect != null)
                {
                    Vector2 pos = panelRect.anchoredPosition;
                    pos.y = Mathf.LerpUnclamped(startY, targetY, easedT);
                    panelRect.anchoredPosition = pos;
                }

                yield return null;
            }

            if (panelRect != null)
            {
                Vector2 finalPos = panelRect.anchoredPosition;
                finalPos.y = targetY;
                panelRect.anchoredPosition = finalPos;
            }

            panelAnimCoroutine = null;
            onCompleted?.Invoke();
        }

        private void HideAllImmediate()
        {
            isOpen = false;
            isPreviewing = false;

            if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }

            if (previewOverlayRoot != null)
            {
                previewOverlayRoot.SetActive(false);
            }

            if (unsavedDialogRoot != null)
            {
                unsavedDialogRoot.SetActive(false);
            }

            if (resetDialogRoot != null)
            {
                resetDialogRoot.SetActive(false);
            }
        }

        private void BindUIEvents()
        {
            if (backButton != null) backButton.onClick.AddListener(HandleBackClicked);
            if (resetButton != null) resetButton.onClick.AddListener(HandleResetClicked);
            if (previewButton != null) previewButton.onClick.AddListener(HandlePreviewClicked);
            if (saveAndApplyButton != null) saveAndApplyButton.onClick.AddListener(HandleSaveAndApplyClicked);
            if (exitPreviewButton != null) exitPreviewButton.onClick.AddListener(HandleExitPreviewClicked);

            if (prevPerspectiveButton != null) prevPerspectiveButton.onClick.AddListener(() => HandleSwitchPerspective(-1));
            if (nextPerspectiveButton != null) nextPerspectiveButton.onClick.AddListener(() => HandleSwitchPerspective(1));

            if (fovSlider != null) fovSlider.onValueChanged.AddListener(HandleFovChanged);
            if (heightSlider != null) heightSlider.onValueChanged.AddListener(HandleHeightChanged);
            if (pitchXSlider != null) pitchXSlider.onValueChanged.AddListener(HandlePitchXChanged);

            if (unsavedSaveAndReturnButton != null) unsavedSaveAndReturnButton.onClick.AddListener(HandleUnsavedSaveAndReturn);
            if (unsavedDiscardButton != null) unsavedDiscardButton.onClick.AddListener(HandleUnsavedDiscardAndReturn);
            if (unsavedCancelButton != null) unsavedCancelButton.onClick.AddListener(HandleUnsavedCancel);

            if (resetConfirmButton != null) resetConfirmButton.onClick.AddListener(HandleResetConfirmed);
            if (resetCancelButton != null) resetCancelButton.onClick.AddListener(HandleResetCancelled);
        }

        private void UnbindUIEvents()
        {
            if (backButton != null) backButton.onClick.RemoveListener(HandleBackClicked);
            if (resetButton != null) resetButton.onClick.RemoveListener(HandleResetClicked);
            if (previewButton != null) previewButton.onClick.RemoveListener(HandlePreviewClicked);
            if (saveAndApplyButton != null) saveAndApplyButton.onClick.RemoveListener(HandleSaveAndApplyClicked);
            if (exitPreviewButton != null) exitPreviewButton.onClick.RemoveListener(HandleExitPreviewClicked);

            if (prevPerspectiveButton != null) prevPerspectiveButton.onClick.RemoveAllListeners();
            if (nextPerspectiveButton != null) nextPerspectiveButton.onClick.RemoveAllListeners();

            if (fovSlider != null) fovSlider.onValueChanged.RemoveListener(HandleFovChanged);
            if (heightSlider != null) heightSlider.onValueChanged.RemoveListener(HandleHeightChanged);
            if (pitchXSlider != null) pitchXSlider.onValueChanged.RemoveListener(HandlePitchXChanged);

            if (unsavedSaveAndReturnButton != null) unsavedSaveAndReturnButton.onClick.RemoveListener(HandleUnsavedSaveAndReturn);
            if (unsavedDiscardButton != null) unsavedDiscardButton.onClick.RemoveListener(HandleUnsavedDiscardAndReturn);
            if (unsavedCancelButton != null) unsavedCancelButton.onClick.RemoveListener(HandleUnsavedCancel);

            if (resetConfirmButton != null) resetConfirmButton.onClick.RemoveListener(HandleResetConfirmed);
            if (resetCancelButton != null) resetCancelButton.onClick.RemoveListener(HandleResetCancelled);
        }

        private static float EaseOutCubic(float t)
        {
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private static float EaseInCubic(float t)
        {
            return t * t * t;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameSettingsManager manager,
            GameObject rootObj,
            RectTransform rect,
            Button backBtn,
            Button resetBtn,
            Button previewBtn,
            Button saveBtn,
            Text statusTxt,
            Button prevModeBtn,
            Button nextModeBtn,
            Text modeLabelTxt,
            Text modeDescTxt,
            Slider fovSld,
            Text fovTxt,
            Slider heightSld,
            Text heightTxt,
            Slider pitchSld,
            Text pitchTxt,
            GameObject previewRootObj,
            Button exitPreviewBtn,
            GameObject unsavedRootObj,
            Button unsavedSaveBtn,
            Button unsavedDiscardBtn,
            Button unsavedCancelBtn,
            GameObject resetRootObj,
            Button resetConfirmBtn,
            Button resetCancelBtn)
        {
            settingsManager = manager;
            panelRoot = rootObj;
            panelRect = rect;
            backButton = backBtn;
            resetButton = resetBtn;
            previewButton = previewBtn;
            saveAndApplyButton = saveBtn;
            statusHintText = statusTxt;
            prevPerspectiveButton = prevModeBtn;
            nextPerspectiveButton = nextModeBtn;
            perspectiveLabelText = modeLabelTxt;
            perspectiveDescText = modeDescTxt;
            fovSlider = fovSld;
            fovValueText = fovTxt;
            heightSlider = heightSld;
            heightValueText = heightTxt;
            pitchXSlider = pitchSld;
            pitchXValueText = pitchTxt;
            previewOverlayRoot = previewRootObj;
            exitPreviewButton = exitPreviewBtn;
            unsavedDialogRoot = unsavedRootObj;
            unsavedSaveAndReturnButton = unsavedSaveBtn;
            unsavedDiscardButton = unsavedDiscardBtn;
            unsavedCancelButton = unsavedCancelBtn;
            resetDialogRoot = resetRootObj;
            resetConfirmButton = resetConfirmBtn;
            resetCancelButton = resetCancelBtn;
        }
#endif
    }
}
