using System.Collections.Generic;
using UnityEngine;
using DontBoomMe.Card.Data;

namespace DontBoomMe.Card.Table
{
    /// <summary>
    /// 桌面左侧出牌/开牌区（PlayPile）控制器：
    /// 负责接收打出的卡牌并正面朝上平铺叠放，每张牌微增高度防闪烁并附带微小随机偏转角。
    /// </summary>
    public sealed class PlayPileController : MonoBehaviour
    {
        [Header("出牌区叠放参数")]
        [Tooltip("第一张牌相对出牌区节点的基础抬高偏移")]
        [SerializeField, Min(0f)] private float baseHeightOffset = 0.01f;
        [Tooltip("每多叠一张卡牌在 Y 轴上的递增高度（防重叠闪烁）")]
        [SerializeField, Min(0.002f)] private float cardHeightStep = 0.025f;
        [Tooltip("每张打出卡牌的随机水平偏转角范围（正负度数）")]
        [SerializeField, Range(0f, 25f)] private float randomYawRange = 5f;
        [Tooltip("每张打出卡牌的微小平面散落偏移")]
        [SerializeField, Range(0f, 0.15f)] private float randomPositionJitter = 0.035f;

        private readonly List<CardView> playedCards = new();
        private int reservedSlotCount;

        public IReadOnlyList<CardView> PlayedCards => playedCards;
        public int PlayedCount => playedCards.Count;

        /// <summary>
        /// 为即将飞来的出牌预留下一个顶部落点与正面朝上平铺旋转。
        /// </summary>
        public void ReserveNextLandingPose(out Vector3 worldPos, out Quaternion worldRot)
        {
            int slotIndex = reservedSlotCount++;
            float y = baseHeightOffset + slotIndex * cardHeightStep;
            float jx = Random.Range(-randomPositionJitter, randomPositionJitter);
            float jz = Random.Range(-randomPositionJitter, randomPositionJitter);
            float yaw = Random.Range(-randomYawRange, randomYawRange);

            worldPos = transform.TransformPoint(new Vector3(jx, y, jz));
            worldRot = transform.rotation * GetFaceUpLocalRotation(yaw);
        }

        /// <summary>
        /// 卡牌落定后登记到出牌区容器下并确保禁用手牌交互。
        /// </summary>
        public void RegisterPlayedCard(CardView card)
        {
            if (card == null)
            {
                return;
            }

            card.SetInteractable(false);
            card.transform.SetParent(transform, true);
            card.transform.localScale = Vector3.one;

            if (!playedCards.Contains(card))
            {
                playedCards.Add(card);
            }
        }

        /// <summary>
        /// 清空出牌区中所有已打出的卡牌。
        /// </summary>
        public void ClearPile()
        {
            for (int i = playedCards.Count - 1; i >= 0; i--)
            {
                if (playedCards[i] != null)
                {
                    Destroy(playedCards[i].gameObject);
                }
            }

            playedCards.Clear();
            reservedSlotCount = 0;
        }

        /// <summary>
        /// 卡牌平放桌面且正面朝上、正对玩家的局部旋转。
        /// </summary>
        public static Quaternion GetFaceUpLocalRotation(float yawDegrees)
        {
            return Quaternion.Euler(0f, yawDegrees, 0f) * Quaternion.Euler(90f, 0f, 0f);
        }
    }
}
