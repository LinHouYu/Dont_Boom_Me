using UnityEngine;

namespace DontBoomMe.Card.Data
{
    /// <summary>
    /// ScriptableObject defining a single card's metadata and textures.
    /// </summary>
    [CreateAssetMenu(fileName = "CardData", menuName = "DontBoomMe/Card Data", order = 1)]
    public sealed class CardDataSO : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string cardId;
        [SerializeField] private string cardName;
        [TextArea(2, 4)]
        [SerializeField] private string description;

        [Header("Visuals")]
        [SerializeField] private Texture2D frontTexture;
        [SerializeField] private Texture2D backTextureOverride;
        [SerializeField] private Color tintColor = Color.white;

        public string CardId => cardId;
        public string CardName => cardName;
        public string Description => description;
        public Texture2D FrontTexture => frontTexture;
        public Texture2D BackTextureOverride => backTextureOverride;
        public Color TintColor => tintColor;

#if UNITY_EDITOR
        public void EditorConfigure(string id, string displayName, Texture2D front, Texture2D backOverride = null)
        {
            cardId = id;
            cardName = displayName;
            frontTexture = front;
            backTextureOverride = backOverride;
        }
#endif
    }
}
