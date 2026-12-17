using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DontBoomMe.Network
{
    /// <summary>
    /// 局域网扫描器：通过 UDP 广播探测与信标监听，自动发现局域网内运行的 Dont Boom Me 服务端。
    /// 建议挂载在 Hierarchy 名为「局域网扫描器」的物体上。
    /// </summary>
    public sealed class LanServerScanner : MonoBehaviour
    {
        [Header("配置引用")]
        [SerializeField] private NetworkConfigSO networkConfig;

        [Header("运行时参数（未绑定 Config 时生效）")]
        [SerializeField] private int fallbackUdpPort = 5001;
        [SerializeField] private float fallbackBroadcastInterval = 2.0f;
        [SerializeField] private float fallbackExpireSeconds = 8.0f;
        [SerializeField] private bool autoStartOnEnable = true;

        private readonly Dictionary<string, DiscoveredLanServer> _servers = new();
        private readonly ConcurrentQueue<(LanDiscoveryResponseDto Response, string SenderIp)> _incoming = new();

        private UdpClient _udpClient;
        private CancellationTokenSource _cts;
        private float _nextBroadcastTime;

        public event Action<IReadOnlyList<DiscoveredLanServer>> OnServerListUpdated;

        public IReadOnlyList<DiscoveredLanServer> DiscoveredServers => new List<DiscoveredLanServer>(_servers.Values);

        private int UdpPort => networkConfig != null ? networkConfig.UdpDiscoveryPort : fallbackUdpPort;
        private float BroadcastInterval => networkConfig != null ? networkConfig.ScanBroadcastInterval : fallbackBroadcastInterval;
        private float ExpireSeconds => networkConfig != null ? networkConfig.ServerExpireSeconds : fallbackExpireSeconds;

        private void OnEnable()
        {
            if (autoStartOnEnable)
            {
                StartScanning();
            }
        }

        private void OnDisable()
        {
            StopScanning();
        }

        public void StartScanning()
        {
            if (_cts != null)
            {
                return;
            }

            try
            {
                _cts = new CancellationTokenSource();
                _udpClient = new UdpClient(AddressFamily.InterNetwork);
                _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udpClient.EnableBroadcast = true;
                _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, UdpPort));

                _ = ReceiveLoopAsync(_cts.Token);
                _nextBroadcastTime = 0f;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[局域网扫描器] 启动 UDP 发现失败：{ex.Message}");
                StopScanning();
            }
        }

        public void StopScanning()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            if (_udpClient != null)
            {
                _udpClient.Close();
                _udpClient.Dispose();
                _udpClient = null;
            }
        }

        public void SendDiscoveryBroadcastNow()
        {
            if (_udpClient == null)
            {
                return;
            }

            try
            {
                var json = JsonUtility.ToJson(new LanDiscoveryRequestDto());
                var bytes = Encoding.UTF8.GetBytes(json);
                var endpoint = new IPEndPoint(IPAddress.Broadcast, UdpPort);
                _udpClient.SendAsync(bytes, bytes.Length, endpoint);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[局域网扫描器] 发送探测广播失败：{ex.Message}");
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _udpClient != null)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync();
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    var json = Encoding.UTF8.GetString(result.Buffer);
                    var dto = JsonUtility.FromJson<LanDiscoveryResponseDto>(json);
                    if (dto != null && string.Equals(dto.magic, "DBM_DISCOVER_RES", StringComparison.Ordinal))
                    {
                        _incoming.Enqueue((dto, result.RemoteEndPoint.Address.ToString()));
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception)
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }

        private void Update()
        {
            var changed = false;
            var now = Time.realtimeSinceStartup;

            while (_incoming.TryDequeue(out var item))
            {
                var ip = !string.IsNullOrWhiteSpace(item.SenderIp)
                    ? item.SenderIp
                    : (item.Response.lanIps != null && item.Response.lanIps.Count > 0 ? item.Response.lanIps[0] : "127.0.0.1");

                var key = $"{ip}:{item.Response.wsPort}";
                _servers[key] = new DiscoveredLanServer
                {
                    serverName = item.Response.serverName,
                    ipAddress = ip,
                    wsPort = item.Response.wsPort,
                    onlinePlayers = item.Response.onlinePlayers,
                    maxPlayers = item.Response.maxPlayers,
                    activeRooms = item.Response.activeRooms,
                    maxRooms = item.Response.maxRooms,
                    primaryRoomName = string.IsNullOrWhiteSpace(item.Response.primaryRoomName)
                        ? item.Response.serverName
                        : item.Response.primaryRoomName,
                    primaryRoomPlayers = item.Response.primaryRoomMaxPlayers > 0
                        ? item.Response.primaryRoomPlayers
                        : item.Response.onlinePlayers,
                    primaryRoomMaxPlayers = item.Response.primaryRoomMaxPlayers > 0
                        ? item.Response.primaryRoomMaxPlayers
                        : Mathf.Max(5, item.Response.maxPlayers),
                    lastSeenRealtime = now
                };
                changed = true;
            }

            if (_servers.Count > 0)
            {
                var expiredKeys = new List<string>();
                foreach (var kvp in _servers)
                {
                    if (now - kvp.Value.lastSeenRealtime > ExpireSeconds)
                    {
                        expiredKeys.Add(kvp.Key);
                    }
                }

                for (var i = 0; i < expiredKeys.Count; i++)
                {
                    _servers.Remove(expiredKeys[i]);
                    changed = true;
                }
            }

            if (changed)
            {
                OnServerListUpdated?.Invoke(DiscoveredServers);
            }

            if (_udpClient != null && now >= _nextBroadcastTime)
            {
                _nextBroadcastTime = now + Mathf.Max(0.5f, BroadcastInterval);
                SendDiscoveryBroadcastNow();
            }
        }
    }
}
