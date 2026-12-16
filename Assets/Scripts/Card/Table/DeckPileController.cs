using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Card.Data;

namespace DontBoomMe.Card.Table
{
    /// <summary>
    /// 桌面中央背面牌堆（DrawPile）控制器：
    /// 负责叠放 10~15 张带 3D 厚度的背面朝上卡牌，并响应点击摸牌与提供发牌起点位姿。
    /// </summary>
    public sealed class DeckPileController : MonoBehaviour
    {
        [Header("基础引用")]
        [Tooltip("用于生成牌堆视觉叠放层的通用 3D 卡牌预制体")]
        [SerializeField] private CardView cardPrefab;
        [Tooltip("牌堆视觉叠放容器，为空时默认使用自身")]
        [SerializeField] private Transform visualStackContainer;
        [Tooltip("用于接收点击摸牌射线的碰撞体")]
        [SerializeField] private BoxCollider clickCollider;

        [Header("牌堆叠放视觉参数")]
        [Tooltip("牌堆初始叠放张数（建议 10~15 张形成 3D 厚度）")]
        [SerializeField, Range(1, 30)] private int initialVisualCardCount = 12;
        [Tooltip("每叠一张卡牌在 Y 轴上的递增高度")]
        [SerializeField, Min(0.005f)] private float stackThicknessStep = 0.06f;
        [Tooltip("牌堆每张牌的微小平面错位范围")]
        [SerializeField, Range(0f, 0.08f)] private float maxJitterPosition = 0.012f;
        [Tooltip("牌堆每张牌的微小偏转角（度）")]
        [SerializeField, Range(0f, 10f)] private float maxJitterYaw = 1.6f;
        [Tooltip("摸牌抽空时是否自动补满牌堆视觉厚度（方便无限测试）")]
        [SerializeField] private bool autoRefillVisualStack = true;

        [Header("点击反馈")]
        [Tooltip("点击摸牌时牌堆轻微下压幅度")]
        [SerializeField, Range(0f, 0.15f)] private float clickPressDipDistance = 0.035f;
        [Tooltip("点击下压回弹速度")]
        [SerializeField, Min(1f)] private float clickDipRecoverySpeed = 18f;

        private readonly List<Transform> visualLayers = new();
        private int activeVisualCount;
        private float currentDipOffset;

        public int ActiveVisualCount => activeVisualCount;

        private void Awake()
        {
            EnsureSetup();
            CollectOrBuildVisualStack();
        }

        private void Update()
        {
            if (currentDipOffset > 0.0001f)
            {
                currentDipOffset = Mathf.Lerp(currentDipOffset, 0f, 1f - Mathf.Exp(-clickDipRecoverySpeed * Time.deltaTime));
                if (visualStackContainer != null && visualStackContainer != transform)
                {
                    visualStackContainer.localPosition = new Vector3(0f, -currentDipOffset, 0f);
                }
            }
        }

        /// <summary>
        /// 获取当前牌堆最顶部卡牌的世界坐标与背面朝上旋转，用作发牌抛物线起点。
        /// </summary>
        public void GetTopCardWorldPose(out Vector3 worldPos, out Quaternion worldRot)
        {
            int topIndex = Mathf.Max(0, activeVisualCount - 1);
            if (topIndex < visualLayers.Count && visualLayers[topIndex] != null)
            {
                worldPos = visualLayers[topIndex].position + Vector3.up * (stackThicknessStep * 0.6f);
                worldRot = visualLayers[topIndex].rotation;
                return;
            }

            float y = topIndex * stackThicknessStep;
            worldPos = transform.TransformPoint(new Vector3(0f, y, 0f));
            worldRot = transform.rotation * GetFaceDownLocalRotation(0f);
        }

        /// <summary>
        /// 摸牌时更新牌堆视觉厚度并触发轻微按压反馈。
        /// </summary>
        public void NotifyCardDrawn()
        {
            currentDipOffset = clickPressDipDistance;

            if (visualLayers.Count == 0)
            {
                return;
            }

            if (activeVisualCount > 1)
            {
                activeVisualCount--;
                visualLayers[activeVisualCount].gameObject.SetActive(false);
            }
            else if (autoRefillVisualStack)
            {
                RefillVisualStack();
            }

            UpdateClickCollider();
        }

        /// <summary>
        /// 补满牌堆全部视觉叠放层。
        /// </summary>
        public void RefillVisualStack()
        {
            activeVisualCount = visualLayers.Count;
            for (int i = 0; i < visualLayers.Count; i++)
            {
                if (visualLayers[i] != null)
                {
                    visualLayers[i].gameObject.SetActive(true);
                }
            }

            UpdateClickCollider();
        }

        /// <summary>
        /// 重建 3D 背面牌堆叠放模型（编辑器与运行时均可调用）。
        /// </summary>
        public void RebuildVisualStack()
        {
            EnsureSetup();
            ClearVisualStack();

            if (cardPrefab == null)
            {
                Debug.LogWarning("[DeckPileController] 未配置 cardPrefab，无法生成牌堆视觉。", this);
                return;
            }

            // 使用固定种子生成稳定的手工叠放微错位
            System.Random rng = new System.Random(202607);

            for (int i = 0; i < initialVisualCardCount; i++)
            {
                CardView layerCard = Instantiate(cardPrefab, visualStackContainer);
                layerCard.name = $"DeckCard_{i:00}";
                layerCard.SetInteractable(false);

                if (layerCard.Animator != null)
                {
                    layerCard.Animator.enabled = false;
                }

                float jx = (float)(rng.NextDouble() * 2.0 - 1.0) * maxJitterPosition;
                float jz = (float)(rng.NextDouble() * 2.0 - 1.0) * maxJitterPosition;
                float jYaw = (float)(rng.NextDouble() * 2.0 - 1.0) * maxJitterYaw;

                Transform t = layerCard.transform;
                t.localPosition = new Vector3(jx, i * stackThicknessStep, jz);
                t.localRotation = GetFaceDownLocalRotation(jYaw);
                t.localScale = Vector3.one;

                visualLayers.Add(t);
            }

            activeVisualCount = visualLayers.Count;
            UpdateClickCollider();
        }

        private void EnsureSetup()
        {
            if (visualStackContainer == null)
            {
                Transform existing = transform.Find("VisualStack");
                if (existing != null)
                {
                    visualStackContainer = existing;
                }
                else
                {
                    GameObject stackObj = new GameObject("VisualStack");
                    stackObj.transform.SetParent(transform, false);
                    visualStackContainer = stackObj.transform;
                }
            }

            if (clickCollider == null)
            {
                clickCollider = GetComponent<BoxCollider>();
                if (clickCollider == null)
                {
                    clickCollider = gameObject.AddComponent<BoxCollider>();
                }
            }
        }

        private void CollectOrBuildVisualStack()
        {
            visualLayers.Clear();
            if (visualStackContainer != null && visualStackContainer.childCount > 0)
            {
                for (int i = 0; i < visualStackContainer.childCount; i++)
                {
                    Transform child = visualStackContainer.GetChild(i);
                    child.gameObject.SetActive(true);
                    CardView view = child.GetComponent<CardView>();
                    if (view != null)
                    {
                        view.SetInteractable(false);
                        if (view.Animator != null)
                        {
                            view.Animator.enabled = false;
                        }
                    }

                    visualLayers.Add(child);
                }

                activeVisualCount = visualLayers.Count;
                UpdateClickCollider();
            }
            else
            {
                RebuildVisualStack();
            }
        }

        private void ClearVisualStack()
        {
            visualLayers.Clear();
            if (visualStackContainer == null)
            {
                return;
            }

            for (int i = visualStackContainer.childCount - 1; i >= 0; i--)
            {
                GameObject child = visualStackContainer.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }
        }

        private void UpdateClickCollider()
        {
            if (clickCollider == null)
            {
                return;
            }

            float totalHeight = Mathf.Max(0.25f, activeVisualCount * stackThicknessStep + 0.12f);
            clickCollider.size = new Vector3(1.35f, totalHeight, 1.72f);
            clickCollider.center = new Vector3(0f, totalHeight * 0.5f - 0.04f, 0f);
        }

        /// <summary>
        /// 卡牌平放桌面且背面（DBM）朝上、牌背文字正对玩家的局部旋转。
        /// </summary>
        public static Quaternion GetFaceDownLocalRotation(float yawDegrees)
        {
            return Quaternion.Euler(0f, yawDegrees + 180f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        }

#if UNITY_EDITOR
        public void EditorConfigure(CardView prefab, int stackCount, float thicknessStep)
        {
            cardPrefab = prefab;
            initialVisualCardCount = Mathf.Clamp(stackCount, 1, 30);
            stackThicknessStep = Mathf.Max(0.005f, thicknessStep);
            RebuildVisualStack();
        }
#endif
    }
}
