using System;
using System.Collections.Generic;
using DontBoomMe.Card.Data;
using UnityEngine;

namespace DontBoomMe.Network
{
    /// <summary>
    /// 服务端协议 CardType 与本地 CardDataSO 的映射项（在 Inspector 中可自由调整）。
    /// </summary>
    [Serializable]
    public sealed class CardTypeAssetMapping
    {
        [Tooltip("与 Docs/Protocol.md 一致的卡牌枚举名称，如 Bomb、Defuse、Skip")]
        public string cardType;
        public CardDataSO cardData;
    }

    /// <summary>
    /// 局域网联机客户端配置资产（所有网络参数与卡牌映射均暴露在 Inspector，严禁写死）。
    /// </summary>
    [CreateAssetMenu(fileName = "NetworkConfig", menuName = "DontBoomMe/Network Config", order = 2)]
    public sealed class NetworkConfigSO : ScriptableObject
    {
        [Header("手动连接默认参数")]
        [SerializeField] private string defaultServerIp = "127.0.0.1";
        [SerializeField] private int defaultWsPort = 5000;
        [SerializeField] private string wsPath = "/ws";

        [Header("UDP 局域网自动发现")]
        [SerializeField] private int udpDiscoveryPort = 5001;
        [SerializeField] private float scanBroadcastInterval = 2.0f;
        [SerializeField] private float serverExpireSeconds = 8.0f;

        [Header("心跳与断线重连")]
        [SerializeField] private float heartbeatInterval = 5.0f;
        [SerializeField] private float connectTimeoutSeconds = 8.0f;
        [SerializeField] private bool autoReconnect = true;
        [SerializeField] private float reconnectDelaySeconds = 3.0f;

        [Header("协议卡牌类型映射表")]
        [SerializeField] private List<CardTypeAssetMapping> cardMappings = new();

        public string DefaultServerIp => defaultServerIp;
        public int DefaultWsPort => defaultWsPort;
        public string WsPath => wsPath;
        public int UdpDiscoveryPort => udpDiscoveryPort;
        public float ScanBroadcastInterval => scanBroadcastInterval;
        public float ServerExpireSeconds => serverExpireSeconds;
        public float HeartbeatInterval => heartbeatInterval;
        public float ConnectTimeoutSeconds => connectTimeoutSeconds;
        public bool AutoReconnect => autoReconnect;
        public float ReconnectDelaySeconds => reconnectDelaySeconds;
        public IReadOnlyList<CardTypeAssetMapping> CardMappings => cardMappings;

        public CardDataSO ResolveCardData(string protocolCardType)
        {
            if (string.IsNullOrWhiteSpace(protocolCardType))
            {
                return null;
            }

            for (var i = 0; i < cardMappings.Count; i++)
            {
                var item = cardMappings[i];
                if (item != null && string.Equals(item.cardType, protocolCardType, StringComparison.OrdinalIgnoreCase))
                {
                    return item.cardData;
                }
            }

            return null;
        }
    }
}
