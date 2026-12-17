using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Card.Data;
using DontBoomMe.Card.Layout;

namespace DontBoomMe.Card.Table
{
    /// <summary>
    /// 牌桌发牌与出牌流程协调器：
    /// 1) 开局 0 手牌延迟发 5 张（优先 1 拆除 + 1 跳过 + 3 随机，排除爆炸）
    /// 2) 点击中央牌堆顺滑摸 1 张进入手牌
    /// 3) 接收上滑出牌指令，驱动卡牌飞向左侧出牌区并实时重排剩余手牌
    /// </summary>
    public sealed class CardDealFlow : MonoBehaviour
    {
        [Header("场景引用")]
        [SerializeField] private HandLayoutController handLayout;
        [SerializeField] private DeckPileController deckPile;
        [SerializeField] private PlayPileController playPile;

        [Header("牌池与起手发牌规则")]
        [Tooltip("完整卡牌池（用于摸牌与随机发牌）")]
        [SerializeField] private List<CardDataSO> cardPool = new();
        [Tooltip("开局必发的「拆除」卡牌数据")]
        [SerializeField] private CardDataSO defuseCardData;
        [Tooltip("开局必发的「跳过」卡牌数据")]
        [SerializeField] private CardDataSO skipCardData;
        [Tooltip("开局随机发牌时自动排除的「爆炸」卡牌数据")]
        [SerializeField] private CardDataSO explodeCardData;
        [Tooltip("进入 Play 模式时是否自动执行开局发牌")]
        [SerializeField] private bool autoDealOnStart = true;
        [Tooltip("开局除「拆除」和「跳过」外额外随机发的张数")]
        [SerializeField, Range(0, 8)] private int openingRandomCardCount = 3;
        [Tooltip("玩家手牌上限（设为 0 表示不限制）")]
        [SerializeField, Range(0, 20)] private int maxHandSize = 10;

        [Header("发牌动画参数")]
        [Tooltip("开局后延迟多久开始发第一张牌（秒）")]
        [SerializeField, Min(0f)] private float openingDealDelay = 0.3f;
        [Tooltip("每张牌发出之间的时间间隔（秒）")]
        [SerializeField, Min(0.02f)] private float dealInterval = 0.14f;
        [Tooltip("单张牌从牌堆飞入手牌的动画时长（秒）")]
        [SerializeField, Min(0.08f)] private float dealFlightDuration = 0.42f;
        [Tooltip("发牌 3D 抛物线的最高拱起高度")]
        [SerializeField, Range(0f, 4f)] private float dealArcHeight = 1.4f;

        [Header("出牌动画参数")]
        [Tooltip("打出卡牌飞向左侧出牌区的动画时长（秒）")]
        [SerializeField, Min(0.08f)] private float playFlightDuration = 0.36f;
        [Tooltip("出牌 3D 抛物线的最高拱起高度")]
        [SerializeField, Range(0f, 4f)] private float playArcHeight = 1.1f;

        [Header("单机测试牌库计数（用于离线炸弹概率饼状图）")]
        [Tooltip("单机模式下默认总牌库张数")]
        [SerializeField, Min(1)] private int offlineInitialDeckCount = 56;
        [Tooltip("单机模式下默认牌库内炸弹张数")]
        [SerializeField, Min(0)] private int offlineInitialBombCount = 4;

        private Coroutine openingDealRoutine;
        private readonly List<CardDataSO> reusableRandomCandidates = new();
        private int offlineRemainingDeckCount;
        private int offlineRemainingBombCount;

        public bool IsDealingOpeningHand => openingDealRoutine != null;
        public int OfflineRemainingDeckCount => offlineRemainingDeckCount;
        public int OfflineRemainingBombCount => offlineRemainingBombCount;
        public IReadOnlyList<CardDataSO> CardPool => cardPool;
        public DeckPileController DeckPile => deckPile;
        public PlayPileController PlayPile => playPile;
        public event System.Action<int, int> OnOfflineDeckStateChanged;

        private void Awake()
        {
            ResetOfflineDeckCounts();

            if (handLayout == null)
            {
                handLayout = FindAnyObjectByType<HandLayoutController>();
            }

            if (deckPile == null)
            {
                deckPile = FindAnyObjectByType<DeckPileController>();
            }

            if (playPile == null)
            {
                playPile = FindAnyObjectByType<PlayPileController>();
            }
        }

        private void Start()
        {
            if (autoDealOnStart)
            {
                StartOpeningDeal();
            }
        }

        /// <summary>
        /// 重新执行开局发牌流程（初始手牌清零，延迟后依次发 5 张起手牌）。
        /// </summary>
        public void StartOpeningDeal()
        {
            if (openingDealRoutine != null)
            {
                StopCoroutine(openingDealRoutine);
            }

            if (handLayout != null)
            {
                handLayout.ClearHand();
            }

            ResetOfflineDeckCounts();
            openingDealRoutine = StartCoroutine(OpeningDealCoroutine());
        }

        /// <summary>
        /// 取消当前单机开局发牌协程（进入联机对局时调用，避免与服务端手牌同步冲突）。
        /// </summary>
        public void CancelOpeningDeal()
        {
            if (openingDealRoutine != null)
            {
                StopCoroutine(openingDealRoutine);
                openingDealRoutine = null;
            }
        }

        /// <summary>
        /// 平滑重开一局游戏：清空手牌与出牌区并重新发出起手牌（无需黑屏重载场景）。
        /// </summary>
        public void RestartGameFlow()
        {
            if (openingDealRoutine != null)
            {
                StopCoroutine(openingDealRoutine);
                openingDealRoutine = null;
            }

            if (playPile != null)
            {
                playPile.ClearPile();
            }

            StartOpeningDeal();
        }

        /// <summary>
        /// 从中央牌堆顶摸 1 张随机牌进入手牌（点击牌堆触发）。
        /// </summary>
        public CardView TryDrawOneCard()
        {
            if (handLayout == null || cardPool.Count == 0)
            {
                return null;
            }

            if (maxHandSize > 0 && handLayout.HandCount >= maxHandSize)
            {
                return null;
            }

            CardDataSO drawnData = PickRandomFromPool(excludeExplode: false);
            return DealSpecificCardFromDeck(drawnData);
        }

        /// <summary>
        /// 将指定手牌打出至左侧出牌区（PlayPile），其余手牌立即平滑居中重排。
        /// </summary>
        public bool PlayCardToTable(CardView card)
        {
            if (card == null || handLayout == null || playPile == null)
            {
                return false;
            }

            if (!handLayout.RemoveCard(card))
            {
                return false;
            }

            card.SetInteractable(false);
            playPile.ReserveNextLandingPose(out Vector3 targetPos, out Quaternion targetRot);

            if (card.Animator != null)
            {
                card.Animator.PlayToWorldArc(
                    targetPos,
                    targetRot,
                    playFlightDuration,
                    playArcHeight,
                    () => playPile.RegisterPlayedCard(card),
                    playPile.transform.lossyScale);
            }
            else
            {
                card.transform.SetPositionAndRotation(targetPos, targetRot);
                playPile.RegisterPlayedCard(card);
            }

            return true;
        }

        private IEnumerator OpeningDealCoroutine()
        {
            if (openingDealDelay > 0f)
            {
                yield return new WaitForSeconds(openingDealDelay);
            }

            List<CardDataSO> openingQueue = BuildOpeningDealQueue();
            for (int i = 0; i < openingQueue.Count; i++)
            {
                DealSpecificCardFromDeck(openingQueue[i]);

                if (i < openingQueue.Count - 1 && dealInterval > 0f)
                {
                    yield return new WaitForSeconds(dealInterval);
                }
            }

            openingDealRoutine = null;
        }

        private List<CardDataSO> BuildOpeningDealQueue()
        {
            List<CardDataSO> queue = new List<CardDataSO>(2 + openingRandomCardCount);

            if (defuseCardData != null)
            {
                queue.Add(defuseCardData);
            }

            if (skipCardData != null)
            {
                queue.Add(skipCardData);
            }

            for (int i = 0; i < openingRandomCardCount; i++)
            {
                CardDataSO randomCard = PickRandomFromPool(excludeExplode: true);
                if (randomCard != null)
                {
                    queue.Add(randomCard);
                }
            }

            return queue;
        }

        private CardView DealSpecificCardFromDeck(CardDataSO data)
        {
            if (data == null || handLayout == null)
            {
                return null;
            }

            Vector3 startPos;
            Quaternion startRot;
            if (deckPile != null)
            {
                deckPile.GetTopCardWorldPose(out startPos, out startRot);
                deckPile.NotifyCardDrawn();
            }
            else
            {
                startPos = transform.position + Vector3.up * 0.5f;
                startRot = DeckPileController.GetFaceDownLocalRotation(0f);
            }

            ConsumeOfflineDeckCard(data);

            return handLayout.AddCardFromWorldPose(
                data,
                startPos,
                startRot,
                dealFlightDuration,
                dealArcHeight);
        }

        private CardDataSO PickRandomFromPool(bool excludeExplode)
        {
            if (cardPool == null || cardPool.Count == 0)
            {
                return null;
            }

            reusableRandomCandidates.Clear();
            for (int i = 0; i < cardPool.Count; i++)
            {
                CardDataSO candidate = cardPool[i];
                if (candidate == null)
                {
                    continue;
                }

                if (excludeExplode && candidate == explodeCardData)
                {
                    continue;
                }

                reusableRandomCandidates.Add(candidate);
            }

            if (reusableRandomCandidates.Count == 0)
            {
                return cardPool[Random.Range(0, cardPool.Count)];
            }

            return reusableRandomCandidates[Random.Range(0, reusableRandomCandidates.Count)];
        }

        private void ResetOfflineDeckCounts()
        {
            offlineRemainingDeckCount = Mathf.Max(1, offlineInitialDeckCount);
            offlineRemainingBombCount = Mathf.Clamp(offlineInitialBombCount, 0, offlineRemainingDeckCount);
            OnOfflineDeckStateChanged?.Invoke(offlineRemainingBombCount, offlineRemainingDeckCount);
        }

        private void ConsumeOfflineDeckCard(CardDataSO drawnCard)
        {
            if (offlineRemainingDeckCount <= 1)
            {
                ResetOfflineDeckCounts();
                return;
            }

            offlineRemainingDeckCount = Mathf.Max(0, offlineRemainingDeckCount - 1);
            if (drawnCard != null && drawnCard == explodeCardData && offlineRemainingBombCount > 0)
            {
                offlineRemainingBombCount--;
            }

            offlineRemainingBombCount = Mathf.Min(offlineRemainingBombCount, offlineRemainingDeckCount);
            OnOfflineDeckStateChanged?.Invoke(offlineRemainingBombCount, offlineRemainingDeckCount);
        }

#if UNITY_EDITOR
        public void EditorConfigure(
            HandLayoutController hand,
            DeckPileController deck,
            PlayPileController play,
            List<CardDataSO> allCards,
            CardDataSO defuse,
            CardDataSO skip,
            CardDataSO explode)
        {
            handLayout = hand;
            deckPile = deck;
            playPile = play;
            cardPool = allCards ?? new List<CardDataSO>();
            defuseCardData = defuse;
            skipCardData = skip;
            explodeCardData = explode;
        }
#endif
    }
}
