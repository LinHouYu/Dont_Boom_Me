using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 顶部玩家栏中的单个玩家头像项（参考 UNO 风格）：
    /// 包含方形圆角头像框、当前回合发光边框与呼吸放大动效、圆角名字条、手牌数角标、
    /// 「我」标识以及淘汰置灰/断线状态展示。
    /// </summary>
    public sealed class PlayerAvatarItemView : MonoBehaviour
    {
        [Header("核心节点引用")]
        [SerializeField] private RectTransform rootRect;
        [SerializeField] private Image turnGlowImage;
        [SerializeField] private Image avatarFrameImage;
        [SerializeField] private Image avatarBackgroundImage;
        [SerializeField] private Image avatarPortraitImage;
        [SerializeField] private Text avatarInitialText;
        [SerializeField] private Image namePillImage;
        [SerializeField] private Text playerNameText;
        [SerializeField] private GameObject selfTagObject;
        [SerializeField] private Image handCountBadgeImage;
        [SerializeField] private Text handCountText;
        [SerializeField] private GameObject statusOverlayObject;
        [SerializeField] private Text statusOverlayText;
        [SerializeField] private CanvasGroup itemCanvasGroup;

        [Header("自定义头像资源（可选，留空则自动使用主题色 + 昵称首字）")]
        [SerializeField] private Sprite[] avatarSprites;
        [SerializeField] private Color[] avatarPaletteColors =
        {
            new Color(0.95f, 0.36f, 0.32f, 1f),
            new Color(0.24f, 0.64f, 0.96f, 1f),
            new Color(0.24f, 0.78f, 0.42f, 1f),
            new Color(0.98f, 0.74f, 0.18f, 1f),
            new Color(0.66f, 0.40f, 0.94f, 1f),
            new Color(0.98f, 0.52f, 0.22f, 1f),
            new Color(0.18f, 0.78f, 0.76f, 1f),
            new Color(0.92f, 0.38f, 0.68f, 1f)
        };

        [Header("回合高亮与状态配色（可在 Inspector 微调）")]
        [SerializeField] private Color turnHighlightColor = new Color(1.00f, 0.86f, 0.22f, 1f);
        [SerializeField] private Color targetSelectColor = new Color(0.22f, 0.96f, 0.48f, 1f);
        [SerializeField] private Color normalFrameColor = new Color(0.24f, 0.16f, 0.10f, 1f);
        [SerializeField] private Color selfNamePillColor = new Color(0.22f, 0.66f, 0.96f, 1f);
        [SerializeField] private Color normalNamePillColor = new Color(0.99f, 0.96f, 0.88f, 1f);
        [SerializeField] private Color eliminatedTintColor = new Color(0.55f, 0.55f, 0.58f, 1f);
        [SerializeField] private Color selfNameTextColor = Color.white;
        [SerializeField] private Color normalNameTextColor = new Color(0.20f, 0.14f, 0.10f, 1f);

        [Header("动效参数（可在 Inspector 微调）")]
        [SerializeField, Range(1.0f, 1.35f)] private float activeTurnScale = 1.12f;
        [SerializeField, Range(0f, 0.10f)] private float breathingAmplitude = 0.035f;
        [SerializeField, Range(0.5f, 10f)] private float breathingSpeed = 3.6f;
        [SerializeField, Range(1f, 25f)] private float animationSmoothSpeed = 10f;
        [SerializeField, Range(0.2f, 1.0f)] private float eliminatedAlpha = 0.58f;
        [SerializeField, Range(0.3f, 1.0f)] private float offlineAlpha = 0.72f;

        private bool _isActiveTurn;
        private bool _isAlive = true;
        private bool _isOnline = true;
        private bool _isTargetSelecting;
        private bool _isValidTarget;
        private System.Action<string> _onTargetClicked;
        private Button _clickButton;
        private float _currentScale = 1f;
        private float _glowAlpha;

        public string PlayerId { get; private set; } = string.Empty;

        private void Awake()
        {
            if (rootRect == null)
            {
                rootRect = transform as RectTransform;
            }

            EnsureClickButton();
        }

        private void EnsureClickButton()
        {
            if (_clickButton != null)
            {
                return;
            }

            _clickButton = GetComponent<Button>();
            if (_clickButton == null)
            {
                _clickButton = gameObject.AddComponent<Button>();
                _clickButton.transition = Selectable.Transition.None;
            }

            if (_clickButton.targetGraphic == null && avatarFrameImage != null)
            {
                _clickButton.targetGraphic = avatarFrameImage;
            }

            _clickButton.onClick.RemoveListener(HandleAvatarClicked);
            _clickButton.onClick.AddListener(HandleAvatarClicked);
            _clickButton.interactable = false;
        }

        private void HandleAvatarClicked()
        {
            if (_isTargetSelecting && _isValidTarget && !string.IsNullOrEmpty(PlayerId))
            {
                _onTargetClicked?.Invoke(PlayerId);
            }
        }

        /// <summary>
        /// 进入/退出顶部头像选目标模式（供甩锅 / 甩锅×2 / 索要 / 交换复用）。
        /// </summary>
        public void SetTargetSelectionState(bool isSelecting, bool isValidTarget, System.Action<string> onClicked)
        {
            EnsureClickButton();
            _isTargetSelecting = isSelecting;
            _isValidTarget = isSelecting && isValidTarget;
            _onTargetClicked = _isValidTarget ? onClicked : null;

            if (_clickButton != null)
            {
                _clickButton.interactable = _isValidTarget;
            }

            if (avatarFrameImage != null)
            {
                if (_isValidTarget)
                {
                    avatarFrameImage.color = targetSelectColor;
                }
                else
                {
                    avatarFrameImage.color = _isActiveTurn ? turnHighlightColor : (_isAlive ? normalFrameColor : eliminatedTintColor);
                }
            }

            if (itemCanvasGroup != null)
            {
                if (_isTargetSelecting)
                {
                    itemCanvasGroup.alpha = _isValidTarget ? 1f : 0.42f;
                }
                else
                {
                    itemCanvasGroup.alpha = !_isAlive ? eliminatedAlpha : (!_isOnline ? offlineAlpha : 1f);
                }
            }

            if (statusOverlayObject != null && statusOverlayText != null)
            {
                if (_isValidTarget)
                {
                    statusOverlayObject.SetActive(true);
                    statusOverlayText.text = "点选目标";
                }
                else if (!_isTargetSelecting)
                {
                    // 退出选目标态时恢复原有状态角标
                    if (!_isAlive)
                    {
                        statusOverlayObject.SetActive(true);
                        statusOverlayText.text = "已淘汰";
                    }
                    else if (!_isOnline)
                    {
                        statusOverlayObject.SetActive(true);
                        statusOverlayText.text = "断线";
                    }
                    else
                    {
                        statusOverlayObject.SetActive(false);
                    }
                }
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float targetScale = 1f;
            float targetGlowAlpha = 0f;

            if (_isValidTarget)
            {
                float pulse = Mathf.Sin(Time.unscaledTime * breathingSpeed * 1.9f) * (breathingAmplitude * 1.35f);
                targetScale = activeTurnScale + 0.04f + pulse;
                targetGlowAlpha = 0.80f + 0.20f * Mathf.Sin(Time.unscaledTime * breathingSpeed * 2.2f);
            }
            else if (_isActiveTurn && _isAlive)
            {
                float breath = Mathf.Sin(Time.unscaledTime * breathingSpeed) * breathingAmplitude;
                targetScale = activeTurnScale + breath;
                targetGlowAlpha = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * breathingSpeed * 1.4f);
            }

            float lerpT = 1f - Mathf.Exp(-Mathf.Max(1f, animationSmoothSpeed) * dt);
            _currentScale = Mathf.Lerp(_currentScale, targetScale, lerpT);
            _glowAlpha = Mathf.Lerp(_glowAlpha, targetGlowAlpha, lerpT);

            if (rootRect != null)
            {
                rootRect.localScale = new Vector3(_currentScale, _currentScale, 1f);
            }

            if (turnGlowImage != null)
            {
                bool shouldShow = _glowAlpha > 0.02f;
                if (turnGlowImage.gameObject.activeSelf != shouldShow)
                {
                    turnGlowImage.gameObject.SetActive(shouldShow);
                }

                if (shouldShow)
                {
                    Color glowColor = _isValidTarget ? targetSelectColor : turnHighlightColor;
                    glowColor.a = Mathf.Clamp01(_glowAlpha);
                    turnGlowImage.color = glowColor;
                }
            }
        }

        /// <summary>
        /// 使用服务端同步的玩家数据刷新头像项显示。
        /// </summary>
        public void BindPlayerData(
            RoomPlayerSyncItemDto data,
            bool isLocalPlayer,
            bool isCurrentTurn,
            bool isGamePlaying)
        {
            if (data == null)
            {
                return;
            }

            PlayerId = data.playerId ?? string.Empty;
            _isAlive = !isGamePlaying || (!data.isSpectator && data.isAlive);
            _isOnline = data.isOnline;
            _isActiveTurn = isGamePlaying && isCurrentTurn && _isAlive;

            string safeName = string.IsNullOrWhiteSpace(data.playerName) ? "玩家" : data.playerName.Trim();

            if (playerNameText != null)
            {
                string displayLabel = isLocalPlayer ? $"{safeName}(我)" : safeName;
                playerNameText.resizeTextForBestFit = true;
                playerNameText.resizeTextMinSize = 10;
                playerNameText.resizeTextMaxSize = 19;
                playerNameText.horizontalOverflow = HorizontalWrapMode.Wrap;
                playerNameText.verticalOverflow = VerticalWrapMode.Truncate;
                playerNameText.text = displayLabel;
                playerNameText.color = isLocalPlayer ? selfNameTextColor : normalNameTextColor;
            }

            if (namePillImage != null)
            {
                Color pillColor = isLocalPlayer ? selfNamePillColor : normalNamePillColor;
                namePillImage.color = _isAlive ? pillColor : Color.Lerp(pillColor, eliminatedTintColor, 0.65f);
            }

            if (selfTagObject != null)
            {
                selfTagObject.SetActive(isLocalPlayer);
            }

            if (handCountText != null)
            {
                handCountText.text = Mathf.Max(0, data.handCount).ToString();
            }

            if (handCountBadgeImage != null)
            {
                handCountBadgeImage.gameObject.SetActive(isGamePlaying && !data.isSpectator);
            }

            ApplyAvatarVisual(data.avatarIndex, safeName);
            ApplyAliveAndOnlineVisual(data.isSpectator, isGamePlaying);
        }

        /// <summary>
        /// 仅更新当前回合高亮状态，无需重建整个头像数据。
        /// </summary>
        public void SetActiveTurn(bool isCurrentTurn, bool isGamePlaying)
        {
            _isActiveTurn = isGamePlaying && isCurrentTurn && _isAlive;
            if (avatarFrameImage != null)
            {
                avatarFrameImage.color = _isActiveTurn ? turnHighlightColor : (_isAlive ? normalFrameColor : eliminatedTintColor);
            }
        }

        /// <summary>
        /// 应用父级控制器传入的统一调参，方便在顶部玩家栏统一微调手感。
        /// </summary>
        public void ApplyVisualTuning(
            float scaleMultiplier,
            Color highlightColor,
            float smoothSpeed,
            Sprite[] overrideAvatars)
        {
            activeTurnScale = Mathf.Clamp(scaleMultiplier, 1.0f, 1.35f);
            turnHighlightColor = highlightColor;
            animationSmoothSpeed = Mathf.Clamp(smoothSpeed, 1f, 25f);
            if (overrideAvatars != null && overrideAvatars.Length > 0)
            {
                avatarSprites = overrideAvatars;
            }
        }

        private void ApplyAvatarVisual(int avatarIndex, string displayName)
        {
            Color themeColor = GetPaletteColor(avatarIndex);
            Sprite customSprite = GetAvatarSprite(avatarIndex);

            if (avatarBackgroundImage != null)
            {
                avatarBackgroundImage.color = _isAlive ? themeColor : Color.Lerp(themeColor, eliminatedTintColor, 0.78f);
            }

            if (avatarPortraitImage != null)
            {
                bool hasCustom = customSprite != null;
                avatarPortraitImage.gameObject.SetActive(hasCustom);
                if (hasCustom)
                {
                    avatarPortraitImage.sprite = customSprite;
                    avatarPortraitImage.color = _isAlive ? Color.white : eliminatedTintColor;
                }
            }

            if (avatarInitialText != null)
            {
                bool showInitial = customSprite == null;
                avatarInitialText.gameObject.SetActive(showInitial);
                if (showInitial)
                {
                    avatarInitialText.text = displayName.Length > 0 ? displayName.Substring(0, 1).ToUpperInvariant() : "?";
                    avatarInitialText.color = _isAlive ? Color.white : new Color(0.85f, 0.85f, 0.85f, 0.9f);
                }
            }
        }

        private void ApplyAliveAndOnlineVisual(bool isSpectator, bool isGamePlaying)
        {
            if (avatarFrameImage != null)
            {
                avatarFrameImage.color = _isActiveTurn ? turnHighlightColor : (_isAlive ? normalFrameColor : eliminatedTintColor);
            }

            bool showStatus = false;
            string statusLabel = string.Empty;

            if (isGamePlaying && isSpectator)
            {
                showStatus = true;
                statusLabel = "观战";
            }
            else if (isGamePlaying && !_isAlive)
            {
                showStatus = true;
                statusLabel = "已淘汰";
            }
            else if (!_isOnline)
            {
                showStatus = true;
                statusLabel = "断线";
            }

            if (statusOverlayObject != null)
            {
                statusOverlayObject.SetActive(showStatus);
            }

            if (statusOverlayText != null && showStatus)
            {
                statusOverlayText.text = statusLabel;
            }

            if (itemCanvasGroup != null)
            {
                if (!_isAlive && isGamePlaying)
                {
                    itemCanvasGroup.alpha = eliminatedAlpha;
                }
                else if (!_isOnline)
                {
                    itemCanvasGroup.alpha = offlineAlpha;
                }
                else
                {
                    itemCanvasGroup.alpha = 1f;
                }
            }
        }

        private Color GetPaletteColor(int avatarIndex)
        {
            if (avatarPaletteColors == null || avatarPaletteColors.Length == 0)
            {
                return new Color(0.24f, 0.64f, 0.96f, 1f);
            }

            int idx = Mathf.Abs(avatarIndex) % avatarPaletteColors.Length;
            return avatarPaletteColors[idx];
        }

        private Sprite GetAvatarSprite(int avatarIndex)
        {
            if (avatarSprites == null || avatarSprites.Length == 0)
            {
                return null;
            }

            int idx = Mathf.Abs(avatarIndex) % avatarSprites.Length;
            return avatarSprites[idx];
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            RectTransform root,
            Image turnGlow,
            Image frameImg,
            Image bgImg,
            Image portraitImg,
            Text initialText,
            Image pillImg,
            Text nameText,
            GameObject selfTag,
            Image badgeImg,
            Text countText,
            GameObject overlayObj,
            Text overlayText,
            CanvasGroup canvasGroup)
        {
            rootRect = root;
            turnGlowImage = turnGlow;
            avatarFrameImage = frameImg;
            avatarBackgroundImage = bgImg;
            avatarPortraitImage = portraitImg;
            avatarInitialText = initialText;
            namePillImage = pillImg;
            playerNameText = nameText;
            selfTagObject = selfTag;
            handCountBadgeImage = badgeImg;
            handCountText = countText;
            statusOverlayObject = overlayObj;
            statusOverlayText = overlayText;
            itemCanvasGroup = canvasGroup;
        }
#endif
    }
}
