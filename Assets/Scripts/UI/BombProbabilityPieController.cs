using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Card.Table;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 左下角卡通像素炸弹概率饼状图控制器：
    /// 联机时实时同步服务端下发的 remainingBombs / deckCount / isDeathmatch；
    /// 单机离线时自动同步本地 CardDealFlow 的剩余牌堆计数，让玩家随时直观掌握摸到炸弹的风险。
    /// </summary>
    public sealed class BombProbabilityPieController : MonoBehaviour
    {
        [Header("数据源引用")]
        [SerializeField] private LanNetworkClient networkClient;
        [SerializeField] private CardDealFlow cardDealFlow;

        [Header("UI 组件引用")]
        [SerializeField] private RectTransform pieVisualRoot;
        [SerializeField] private Image safeBaseImage;
        [SerializeField] private Image dangerSliceImage;
        [SerializeField] private Image outlineRingImage;
        [SerializeField] private Text percentText;
        [SerializeField] private Text ratioBadgeText;
        [SerializeField] private Text titleLabelText;

        [Header("风险配色与动效（可在 Inspector 微调）")]
        [Tooltip("低风险时的饼图危险扇区颜色")]
        [SerializeField] private Color lowRiskSliceColor = new Color(0.96f, 0.44f, 0.22f, 1f);
        [Tooltip("中风险时的饼图危险扇区颜色")]
        [SerializeField] private Color midRiskSliceColor = new Color(0.95f, 0.20f, 0.18f, 1f);
        [Tooltip("高危时的饼图危险扇区颜色")]
        [SerializeField] private Color highRiskSliceColor = new Color(0.86f, 0.06f, 0.14f, 1f);
        [Tooltip("残局死斗（无炸弹）时的安全扇区提示色")]
        [SerializeField] private Color deathmatchTextColor = new Color(0.32f, 0.88f, 1f, 1f);
        [Tooltip("常规百分比文字颜色")]
        [SerializeField] private Color normalPercentColor = new Color(1f, 0.98f, 0.90f, 1f);
        [Tooltip("进入高危心跳缩放的概率阈值（0~1）")]
        [SerializeField, Range(0.05f, 0.9f)] private float highRiskThreshold = 0.25f;
        [Tooltip("饼图填充进度平滑插值速度")]
        [SerializeField, Range(1f, 20f)] private float fillSmoothSpeed = 9f;
        [Tooltip("高危时的心跳缩放幅度")]
        [SerializeField, Range(0f, 0.15f)] private float highRiskPulseScale = 0.055f;
        [Tooltip("高危时的心跳频率")]
        [SerializeField, Range(1f, 15f)] private float highRiskPulseSpeed = 6.5f;

        private float _targetProbability;
        private float _displayedProbability;
        private int _currentBombs;
        private int _currentDeckCount;
        private bool _isDeathmatch;
        private bool _isManualInspectionOverride;

        public float TargetProbability => _targetProbability;

        private void Awake()
        {
            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            if (cardDealFlow == null)
            {
                cardDealFlow = FindAnyObjectByType<CardDealFlow>();
            }
        }

        private void OnEnable()
        {
            if (networkClient != null)
            {
                networkClient.OnRoomStateUpdated += HandleRoomStateUpdated;
                networkClient.OnDisconnected += HandleDisconnected;
            }

            if (cardDealFlow != null)
            {
                cardDealFlow.OnOfflineDeckStateChanged += HandleOfflineDeckStateChanged;
            }

            RefreshFromBestSource(instant: true);
        }

        private void OnDisable()
        {
            if (networkClient != null)
            {
                networkClient.OnRoomStateUpdated -= HandleRoomStateUpdated;
                networkClient.OnDisconnected -= HandleDisconnected;
            }

            if (cardDealFlow != null)
            {
                cardDealFlow.OnOfflineDeckStateChanged -= HandleOfflineDeckStateChanged;
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _displayedProbability = Mathf.Lerp(_displayedProbability, _targetProbability, 1f - Mathf.Exp(-fillSmoothSpeed * dt));
            ApplyVisuals(_displayedProbability);
        }

        /// <summary>
        /// 供编辑器自检截图直接设置展示概率与计数。
        /// </summary>
        public void SetInspectionState(int bombs, int deckCount, bool isDeathmatch = false)
        {
            _isManualInspectionOverride = true;
            ApplyStateData(bombs, deckCount, isDeathmatch, instant: true);
        }

        public void ClearInspectionState()
        {
            _isManualInspectionOverride = false;
            RefreshFromBestSource(instant: true);
        }

        private void HandleRoomStateUpdated(RoomStatePayloadDto state)
        {
            if (_isManualInspectionOverride || state == null)
            {
                return;
            }

            ApplyStateData(state.remainingBombs, state.deckCount, state.isDeathmatch, instant: false);
        }

        private void HandleDisconnected(string _)
        {
            if (_isManualInspectionOverride)
            {
                return;
            }

            RefreshFromBestSource(instant: false);
        }

        private void HandleOfflineDeckStateChanged(int bombs, int deckCount)
        {
            if (_isManualInspectionOverride)
            {
                return;
            }

            bool hasOnlineState = networkClient != null && networkClient.IsConnected && networkClient.LatestRoomState != null;
            if (hasOnlineState)
            {
                return;
            }

            ApplyStateData(bombs, deckCount, false, instant: false);
        }

        private void RefreshFromBestSource(bool instant)
        {
            if (_isManualInspectionOverride)
            {
                return;
            }

            if (networkClient != null && networkClient.IsConnected && networkClient.LatestRoomState != null)
            {
                RoomStatePayloadDto state = networkClient.LatestRoomState;
                ApplyStateData(state.remainingBombs, state.deckCount, state.isDeathmatch, instant);
                return;
            }

            if (cardDealFlow != null && cardDealFlow.OfflineRemainingDeckCount > 0)
            {
                ApplyStateData(cardDealFlow.OfflineRemainingBombCount, cardDealFlow.OfflineRemainingDeckCount, false, instant);
                return;
            }

            // 兜底默认 56 张牌 / 4 炸弹
            ApplyStateData(4, 51, false, instant);
        }

        private void ApplyStateData(int bombs, int deckCount, bool isDeathmatch, bool instant)
        {
            _currentBombs = Mathf.Max(0, bombs);
            _currentDeckCount = Mathf.Max(0, deckCount);
            _isDeathmatch = isDeathmatch;

            if (_isDeathmatch || _currentDeckCount <= 0)
            {
                _targetProbability = 0f;
            }
            else
            {
                _targetProbability = Mathf.Clamp01((float)_currentBombs / _currentDeckCount);
            }

            if (instant)
            {
                _displayedProbability = _targetProbability;
            }

            UpdateTexts();
            ApplyVisuals(_displayedProbability);
        }

        private void UpdateTexts()
        {
            if (titleLabelText != null)
            {
                titleLabelText.text = _isDeathmatch ? "残局死斗" : "炸弹概率";
            }

            if (percentText != null)
            {
                if (_isDeathmatch)
                {
                    percentText.text = "死斗";
                    percentText.color = deathmatchTextColor;
                }
                else
                {
                    int pct = Mathf.RoundToInt(_targetProbability * 100f);
                    percentText.text = $"{pct}%";
                    percentText.color = _targetProbability >= highRiskThreshold
                        ? new Color(1f, 0.86f, 0.34f, 1f)
                        : normalPercentColor;
                }
            }

            if (ratioBadgeText != null)
            {
                ratioBadgeText.text = _isDeathmatch
                    ? "仅拼过回合牌"
                    : $"剩{_currentBombs}雷/{_currentDeckCount}张";
            }
        }

        private void ApplyVisuals(float prob)
        {
            if (dangerSliceImage != null)
            {
                if (_isDeathmatch)
                {
                    dangerSliceImage.fillAmount = 1f;
                    float flash = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * highRiskPulseSpeed * 1.3f);
                    dangerSliceImage.color = Color.Lerp(new Color(0.10f, 0.52f, 0.92f, 1f), new Color(0.86f, 0.14f, 0.24f, 1f), flash);
                }
                else
                {
                    dangerSliceImage.fillAmount = Mathf.Clamp01(prob);

                    Color sliceColor;
                    if (prob < 0.12f)
                    {
                        sliceColor = lowRiskSliceColor;
                    }
                    else if (prob < highRiskThreshold)
                    {
                        float t = Mathf.InverseLerp(0.12f, highRiskThreshold, prob);
                        sliceColor = Color.Lerp(lowRiskSliceColor, midRiskSliceColor, t);
                    }
                    else
                    {
                        float t = Mathf.InverseLerp(highRiskThreshold, 0.65f, prob);
                        sliceColor = Color.Lerp(midRiskSliceColor, highRiskSliceColor, t);
                    }

                    dangerSliceImage.color = sliceColor;
                }
            }

            if (pieVisualRoot != null)
            {
                if (_isDeathmatch || prob >= highRiskThreshold)
                {
                    float speedMul = _isDeathmatch ? 1.35f : 1f;
                    float pulse = 1f + Mathf.Sin(Time.unscaledTime * highRiskPulseSpeed * speedMul) * highRiskPulseScale;
                    pieVisualRoot.localScale = new Vector3(pulse, pulse, 1f);
                }
                else
                {
                    pieVisualRoot.localScale = Vector3.one;
                }
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            LanNetworkClient client,
            CardDealFlow dealFlow,
            RectTransform visualRoot,
            Image baseImg,
            Image sliceImg,
            Image ringImg,
            Text pctText,
            Text badgeText,
            Text titleText)
        {
            networkClient = client;
            cardDealFlow = dealFlow;
            pieVisualRoot = visualRoot;
            safeBaseImage = baseImg;
            dangerSliceImage = sliceImg;
            outlineRingImage = ringImg;
            percentText = pctText;
            ratioBadgeText = badgeText;
            titleLabelText = titleText;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
