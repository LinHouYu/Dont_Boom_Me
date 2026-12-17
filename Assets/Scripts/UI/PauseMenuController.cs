using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Card.Input;
using DontBoomMe.Card.Table;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 牌桌左上角设置入口与左侧滑出暂停菜单控制器：
    /// 负责左上角圆角正方形齿轮按钮、左侧面板从左到右滑入/从右到左滑出动画，以及
    /// 「继续游戏」「重开游戏」「设置」「退出游戏」四个按钮的交互响应。
    /// </summary>
    public sealed class PauseMenuController : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private CardInputHandler cardInputHandler;
        [SerializeField] private CardDealFlow cardDealFlow;
        [SerializeField] private SettingsPanelController settingsPanel;
        [SerializeField] private LanLobbyController onlineLobby;

        [Header("UI 控件引用")]
        [UnityEngine.Serialization.FormerlySerializedAs("topRightSettingsButton")]
        [SerializeField] private Button topLeftSettingsButton;
        [SerializeField] private GameObject menuOverlayRoot;
        [SerializeField] private CanvasGroup backdropCanvasGroup;
        [SerializeField] private Button backdropDismissButton;
        [SerializeField] private RectTransform menuPanelRect;

        [Header("左侧主菜单按钮")]
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button onlineLobbyButton;
        [SerializeField] private Button openSettingsButton;
        [SerializeField] private Button quitButton;

        [Header("滑入/滑出动画参数（可在 Inspector 微调）")]
        [Tooltip("菜单面板从左侧滑入画面的动画时长（秒）")]
        [SerializeField, Min(0.05f)] private float slideInDuration = 0.34f;
        [Tooltip("菜单面板向左移出画面的动画时长（秒）")]
        [SerializeField, Min(0.05f)] private float slideOutDuration = 0.26f;
        [Tooltip("面板展开时的目标 X 偏移（相对左边缘）")]
        [SerializeField] private float shownAnchoredX = 28f;
        [Tooltip("面板隐藏时额外移出屏幕左侧的边距")]
        [SerializeField, Min(0f)] private float hiddenExtraPadding = 60f;

        private bool isMenuOpen;
        private bool isAnimating;
        private Coroutine slideCoroutine;

        public bool IsMenuOpen => isMenuOpen;

        private void Awake()
        {
            if (cardInputHandler == null)
            {
                cardInputHandler = FindAnyObjectByType<CardInputHandler>();
            }

            if (cardDealFlow == null)
            {
                cardDealFlow = FindAnyObjectByType<CardDealFlow>();
            }

            if (settingsPanel == null)
            {
                settingsPanel = FindAnyObjectByType<SettingsPanelController>(FindObjectsInactive.Include);
            }

            if (onlineLobby == null)
            {
                onlineLobby = FindAnyObjectByType<LanLobbyController>(FindObjectsInactive.Include);
            }

            BindButtons();
            InitializeClosedState();
        }

        private void OnDestroy()
        {
            UnbindButtons();
        }

        /// <summary>
        /// 打开左侧暂停菜单（从左向右滑入）。
        /// </summary>
        public void OpenMenu()
        {
            if (isMenuOpen && !isAnimating)
            {
                return;
            }

            if (settingsPanel != null && (settingsPanel.IsOpen || settingsPanel.IsPreviewing))
            {
                return;
            }

            if (onlineLobby != null && onlineLobby.IsOpen)
            {
                return;
            }

            isMenuOpen = true;
            cardInputHandler?.SetInputBlocked(true);

            if (menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(true);
            }

            if (topLeftSettingsButton != null)
            {
                topLeftSettingsButton.gameObject.SetActive(false);
            }

            StartSlideAnimation(opening: true, onCompleted: null);
        }

        /// <summary>
        /// 关闭左侧暂停菜单（向左平滑移出画面）。
        /// </summary>
        public void CloseMenu(System.Action onClosed = null)
        {
            if (!isMenuOpen && (menuOverlayRoot == null || !menuOverlayRoot.activeSelf))
            {
                onClosed?.Invoke();
                return;
            }

            isMenuOpen = false;
            StartSlideAnimation(opening: false, onCompleted: () =>
            {
                if (menuOverlayRoot != null)
                {
                    menuOverlayRoot.SetActive(false);
                }

                if (topLeftSettingsButton != null)
                {
                    topLeftSettingsButton.gameObject.SetActive(true);
                }

                cardInputHandler?.SetInputBlocked(false);
                onClosed?.Invoke();
            });
        }

        /// <summary>
        /// 供设置面板进入/退出预览模式时临时隐藏或恢复暂停菜单与右上角按钮。
        /// </summary>
        public void SetMenuVisibleForSettingsPreview(bool visible)
        {
            if (menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(visible && isMenuOpen);
            }
        }

        private void HandleResumeClicked()
        {
            CloseMenu();
        }

        private void HandleRestartClicked()
        {
            CloseMenu(() =>
            {
                if (cardDealFlow != null)
                {
                    cardDealFlow.RestartGameFlow();
                }
            });
        }

        private void HandleOpenOnlineLobbyClicked()
        {
            if (onlineLobby == null)
            {
                return;
            }

            if (menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(false);
            }

            onlineLobby.OpenLobby(this);
        }

        private void HandleOpenSettingsClicked()
        {
            if (settingsPanel == null)
            {
                return;
            }

            if (menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(false);
            }

            settingsPanel.OpenPanel(this);
        }

        /// <summary>
        /// 设置面板关闭后恢复暂停菜单显示。
        /// </summary>
        public void OnSettingsPanelClosed()
        {
            if (isMenuOpen && menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 联机大厅关闭后返回暂停菜单或牌桌。
        /// </summary>
        public void OnOnlineLobbyClosed()
        {
            if (isMenuOpen && menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(true);
            }
            else
            {
                if (topLeftSettingsButton != null)
                {
                    topLeftSettingsButton.gameObject.SetActive(true);
                }

                cardInputHandler?.SetInputBlocked(false);
            }
        }

        private void HandleQuitClicked()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void StartSlideAnimation(bool opening, System.Action onCompleted)
        {
            if (slideCoroutine != null)
            {
                StopCoroutine(slideCoroutine);
            }

            slideCoroutine = StartCoroutine(SlideMenuCoroutine(opening, onCompleted));
        }

        private IEnumerator SlideMenuCoroutine(bool opening, System.Action onCompleted)
        {
            isAnimating = true;
            Canvas.ForceUpdateCanvases();

            float panelWidth = menuPanelRect != null ? menuPanelRect.rect.width : 460f;
            if (panelWidth <= 1f)
            {
                panelWidth = 460f;
            }

            float hiddenX = -(panelWidth + hiddenExtraPadding);
            float startX = opening ? hiddenX : (menuPanelRect != null ? menuPanelRect.anchoredPosition.x : shownAnchoredX);
            float targetX = opening ? shownAnchoredX : hiddenX;

            if (opening && menuPanelRect != null)
            {
                Vector2 pos = menuPanelRect.anchoredPosition;
                pos.x = hiddenX;
                menuPanelRect.anchoredPosition = pos;
                startX = hiddenX;
            }

            float startAlpha = opening ? 0f : (backdropCanvasGroup != null ? backdropCanvasGroup.alpha : 1f);
            float targetAlpha = opening ? 1f : 0f;
            if (opening && backdropCanvasGroup != null)
            {
                backdropCanvasGroup.alpha = 0f;
            }

            // 先渲染 1 帧起始位置，避免激活首帧的大 deltaTime 直接跳过滑入动画
            yield return null;

            float duration = opening ? slideInDuration : slideOutDuration;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float rawT = Mathf.Clamp01(elapsed / duration);
                float easedT = opening ? EaseOutCubic(rawT) : EaseInCubic(rawT);

                if (menuPanelRect != null)
                {
                    Vector2 pos = menuPanelRect.anchoredPosition;
                    pos.x = Mathf.LerpUnclamped(startX, targetX, easedT);
                    menuPanelRect.anchoredPosition = pos;
                }

                if (backdropCanvasGroup != null)
                {
                    backdropCanvasGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, rawT);
                }

                yield return null;
            }

            if (menuPanelRect != null)
            {
                Vector2 finalPos = menuPanelRect.anchoredPosition;
                finalPos.x = targetX;
                menuPanelRect.anchoredPosition = finalPos;
            }

            if (backdropCanvasGroup != null)
            {
                backdropCanvasGroup.alpha = targetAlpha;
            }

            isAnimating = false;
            slideCoroutine = null;
            onCompleted?.Invoke();
        }

        private void InitializeClosedState()
        {
            isMenuOpen = false;
            if (menuOverlayRoot != null)
            {
                menuOverlayRoot.SetActive(false);
            }

            if (backdropCanvasGroup != null)
            {
                backdropCanvasGroup.alpha = 0f;
            }

            if (topLeftSettingsButton != null)
            {
                topLeftSettingsButton.gameObject.SetActive(true);
            }
        }

        private void BindButtons()
        {
            if (topLeftSettingsButton != null)
            {
                topLeftSettingsButton.onClick.AddListener(OpenMenu);
            }

            if (backdropDismissButton != null)
            {
                backdropDismissButton.onClick.AddListener(HandleResumeClicked);
            }

            if (resumeButton != null)
            {
                resumeButton.onClick.AddListener(HandleResumeClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(HandleRestartClicked);
            }

            if (onlineLobbyButton != null)
            {
                onlineLobbyButton.onClick.AddListener(HandleOpenOnlineLobbyClicked);
            }

            if (openSettingsButton != null)
            {
                openSettingsButton.onClick.AddListener(HandleOpenSettingsClicked);
            }

            if (quitButton != null)
            {
                quitButton.onClick.AddListener(HandleQuitClicked);
            }
        }

        private void UnbindButtons()
        {
            if (topLeftSettingsButton != null)
            {
                topLeftSettingsButton.onClick.RemoveListener(OpenMenu);
            }

            if (backdropDismissButton != null)
            {
                backdropDismissButton.onClick.RemoveListener(HandleResumeClicked);
            }

            if (resumeButton != null)
            {
                resumeButton.onClick.RemoveListener(HandleResumeClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveListener(HandleRestartClicked);
            }

            if (onlineLobbyButton != null)
            {
                onlineLobbyButton.onClick.RemoveListener(HandleOpenOnlineLobbyClicked);
            }

            if (openSettingsButton != null)
            {
                openSettingsButton.onClick.RemoveListener(HandleOpenSettingsClicked);
            }

            if (quitButton != null)
            {
                quitButton.onClick.RemoveListener(HandleQuitClicked);
            }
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
            CardInputHandler input,
            CardDealFlow dealFlow,
            SettingsPanelController settings,
            LanLobbyController lobby,
            Button topLeftBtn,
            GameObject overlayRoot,
            CanvasGroup backdropGroup,
            Button backdropBtn,
            RectTransform panelRect,
            Button resumeBtn,
            Button restartBtn,
            Button onlineLobbyBtn,
            Button settingsBtn,
            Button quitBtn)
        {
            cardInputHandler = input;
            cardDealFlow = dealFlow;
            settingsPanel = settings;
            onlineLobby = lobby;
            topLeftSettingsButton = topLeftBtn;
            menuOverlayRoot = overlayRoot;
            backdropCanvasGroup = backdropGroup;
            backdropDismissButton = backdropBtn;
            menuPanelRect = panelRect;
            resumeButton = resumeBtn;
            restartButton = restartBtn;
            onlineLobbyButton = onlineLobbyBtn;
            openSettingsButton = settingsBtn;
            quitButton = quitBtn;
        }
#endif
    }
}
