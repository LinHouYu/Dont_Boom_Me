using UnityEngine;
using DontBoomMe.Card.Animation;

namespace DontBoomMe.Card.Data
{
    /// <summary>
    /// 3D 卡牌运行时视图。根节点负责槽位位置，VisualRoot 负责拿起、上滑预览与飞行表现。
    /// </summary>
    public sealed class CardView : MonoBehaviour
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("基础引用")]
        [SerializeField] private CardDataSO cardData;
        [SerializeField] private CardAnimator cardAnimator;
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Collider slotCollider;
        [SerializeField] private Collider visualCollider;

        [Header("渲染器绑定")]
        [SerializeField] private Renderer frontRenderer;
        [SerializeField] private int frontMaterialIndex;
        [SerializeField] private Renderer backRenderer;
        [SerializeField] private int backMaterialIndex = 1;

        private MaterialPropertyBlock frontBlock;
        private MaterialPropertyBlock backBlock;

        public CardDataSO Data => cardData;
        public CardAnimator Animator => cardAnimator;
        public Transform VisualRoot => visualRoot;
        public Collider SlotCollider => slotCollider;
        public Collider VisualCollider => visualCollider;
        public int HandIndex { get; set; } = -1;
        public string NetworkInstanceId { get; set; } = string.Empty;
        public string NetworkCardType { get; set; } = string.Empty;

        private void Awake()
        {
            if (cardAnimator == null)
            {
                cardAnimator = GetComponent<CardAnimator>();
            }

            ApplyDataVisuals();
        }

        public void Initialize(CardDataSO data, int handIndex)
        {
            cardData = data;
            HandIndex = handIndex;
            name = data != null && !string.IsNullOrWhiteSpace(data.CardName)
                ? $"Card_{handIndex:00}_{data.CardName}"
                : $"Card_{handIndex:00}";

            ApplyDataVisuals();
        }

        public void ApplyDataVisuals()
        {
            if (cardData == null)
            {
                return;
            }

            if (frontRenderer != null && cardData.FrontTexture != null)
            {
                frontBlock ??= new MaterialPropertyBlock();
                frontRenderer.GetPropertyBlock(frontBlock, frontMaterialIndex);
                frontBlock.SetTexture(BaseMapId, cardData.FrontTexture);
                frontBlock.SetColor(BaseColorId, cardData.TintColor);
                frontRenderer.SetPropertyBlock(frontBlock, frontMaterialIndex);
            }

            if (backRenderer != null && cardData.BackTextureOverride != null)
            {
                backBlock ??= new MaterialPropertyBlock();
                backRenderer.GetPropertyBlock(backBlock, backMaterialIndex);
                backBlock.SetTexture(BaseMapId, cardData.BackTextureOverride);
                backRenderer.SetPropertyBlock(backBlock, backMaterialIndex);
            }
        }

        /// <summary>
        /// 启用或禁用卡牌交互碰撞体（例如打出后禁用，避免在出牌区被误当作手牌选中）。
        /// </summary>
        public void SetInteractable(bool interactable)
        {
            if (slotCollider != null)
            {
                slotCollider.enabled = interactable;
            }

            if (visualCollider != null)
            {
                visualCollider.enabled = interactable;
            }
        }

        public bool IsSlotCollider(Collider col) => col != null && col == slotCollider;
        public bool IsVisualCollider(Collider col) => col != null && col == visualCollider;

#if UNITY_EDITOR
        public void EditorBindReferences(
            CardAnimator animator,
            Transform visual,
            Collider slotCol,
            Collider visualCol,
            Renderer frontRend,
            int frontMatIdx,
            Renderer backRend,
            int backMatIdx)
        {
            cardAnimator = animator;
            visualRoot = visual;
            slotCollider = slotCol;
            visualCollider = visualCol;
            frontRenderer = frontRend;
            frontMaterialIndex = frontMatIdx;
            backRenderer = backRend;
            backMaterialIndex = backMatIdx;
        }
#endif
    }
}
