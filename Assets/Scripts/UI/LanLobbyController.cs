using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;

namespace DontBoomMe.UI
{
    /// <summary>
    /// 卡通风格局域网联机大厅控制器：
    /// 1) 打开即后台启动 UDP 局域网扫描，将发现的服务器以大按钮列表展示（房间名 / 当前人数 / IP）
    /// 2) 角落保留极小的「手动输入 IP」按钮作为路由器拦截广播时的兜底入口
    /// 3) 点选服务器后弹出昵称输入框（PlayerPrefs 自动记忆上次昵称），点击「加入」发起 WebSocket 握手
    /// 4) 服务端重名检测：返回 NICKNAME_TAKEN 时在输入框下方红字提示“名字已被占用，请换一个”且不关闭界面
    /// 5) 昵称通过后自动快速加入默认房间，切入房间大厅（玩家列表 + 准备/开始按钮）
    /// </summary>
    public sealed class LanLobbyController : MonoBehaviour
    {
        private const string PrefKeyNickname = "DBM_LastNickname";
        private const string PrefKeyManualIp = "DBM_LastManualIp";
        private const string PrefKeyManualPort = "DBM_LastManualPort";

        [Header("网络引用")]
        [SerializeField] private LanServerScanner serverScanner;
        [SerializeField] private LanNetworkClient networkClient;

        [Header("联机大厅根面板与顶部")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private Button closeLobbyButton;
        [SerializeField] private Text headerTitleText;

        [Header("视图 1：局域网服务器列表")]
        [SerializeField] private GameObject serverListViewRoot;
        [SerializeField] private Text scanStatusText;
        [SerializeField] private Transform serverListContainer;
        [SerializeField] private Button refreshScanButton;
        [SerializeField] private Button manualIpCornerButton;

        [Header("弹窗：手动输入 IP")]
        [SerializeField] private GameObject manualIpDialogRoot;
        [SerializeField] private InputField manualIpInput;
        [SerializeField] private InputField manualPortInput;
        [SerializeField] private Text manualIpErrorText;
        [SerializeField] private Button manualIpConfirmButton;
        [SerializeField] private Button manualIpCancelButton;

        [Header("弹窗：输入昵称加入")]
        [SerializeField] private GameObject nicknameDialogRoot;
        [SerializeField] private Text nicknameTargetServerText;
        [SerializeField] private InputField nicknameInput;
        [SerializeField] private Text nicknameErrorText;
        [SerializeField] private Button nicknameJoinButton;
        [SerializeField] private Button nicknameCancelButton;

        [Header("视图 2：房间大厅（玩家列表 + 准备/开始）")]
        [SerializeField] private GameObject roomLobbyViewRoot;
        [SerializeField] private Text roomTitleText;
        [SerializeField] private Text roomStatusText;
        [SerializeField] private Transform playerListContainer;
        [SerializeField] private Button readyToggleButton;
        [SerializeField] private Text readyToggleButtonText;
        [SerializeField] private Button startGameButton;
        [SerializeField] private Button leaveRoomButton;

        [Header("动态条目视觉资源（可在 Inspector 替换）")]
        [SerializeField] private Sprite itemFrameSprite;
        [SerializeField] private Font itemFont;
        [SerializeField] private Color serverCardColor = new Color(0.99f, 0.96f, 0.88f, 1f);
        [SerializeField] private Color playerCardColor = new Color(0.99f, 0.97f, 0.90f, 1f);
        [SerializeField] private Color readyOnColor = new Color(0.24f, 0.78f, 0.36f, 1f);
        [SerializeField] private Color readyOffColor = new Color(0.98f, 0.76f, 0.18f, 1f);
        [SerializeField] private Color darkInkColor = new Color(0.20f, 0.14f, 0.10f, 1f);

        private PauseMenuController _ownerPauseMenu;
        private bool _isOpen;
        private string _selectedServerName = string.Empty;
        private string _selectedIp = string.Empty;
        private int _selectedPort = 5000;
        private bool _isWaitingAuth;

        public bool IsOpen => _isOpen;

        private void Awake()
        {
            if (serverScanner == null)
            {
                serverScanner = FindAnyObjectByType<LanServerScanner>();
            }

            if (networkClient == null)
            {
                networkClient = FindAnyObjectByType<LanNetworkClient>();
            }

            BindButtons();
            HideAllImmediate();
        }

        private void OnEnable()
        {
            BindNetworkEvents();
        }

        private void OnDisable()
        {
            UnbindNetworkEvents();
        }

        private void OnDestroy()
        {
            UnbindButtons();
            UnbindNetworkEvents();
        }

        /// <summary>
        /// 从暂停菜单打开联机大厅，并立刻开始 UDP 局域网扫描。
        /// </summary>
        public void OpenLobby(PauseMenuController pauseMenu)
        {
            _ownerPauseMenu = pauseMenu;
            _isOpen = true;
            _isWaitingAuth = false;

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }

            if (networkClient != null && networkClient.IsConnected && networkClient.LatestRoomState != null)
            {
                ShowRoomLobbyView(networkClient.LatestRoomState);
                return;
            }

            ShowServerListView();
            StartBackgroundScan();
        }

        public void CloseLobby()
        {
            if (!_isOpen)
            {
                return;
            }

            _isOpen = false;
            _isWaitingAuth = false;
            serverScanner?.StopScanning();
            HideAllImmediate();
            _ownerPauseMenu?.OnOnlineLobbyClosed();
        }

        private void BindButtons()
        {
            if (closeLobbyButton != null) closeLobbyButton.onClick.AddListener(CloseLobby);
            if (refreshScanButton != null) refreshScanButton.onClick.AddListener(OnRefreshScanClicked);
            if (manualIpCornerButton != null) manualIpCornerButton.onClick.AddListener(OnOpenManualIpDialog);

            if (manualIpConfirmButton != null) manualIpConfirmButton.onClick.AddListener(OnManualIpConfirmed);
            if (manualIpCancelButton != null) manualIpCancelButton.onClick.AddListener(OnManualIpCancelled);

            if (nicknameJoinButton != null) nicknameJoinButton.onClick.AddListener(OnNicknameJoinClicked);
            if (nicknameCancelButton != null) nicknameCancelButton.onClick.AddListener(OnNicknameCancelled);

            if (readyToggleButton != null) readyToggleButton.onClick.AddListener(OnReadyToggleClicked);
            if (startGameButton != null) startGameButton.onClick.AddListener(OnStartGameClicked);
            if (leaveRoomButton != null) leaveRoomButton.onClick.AddListener(OnLeaveRoomClicked);
        }

        private void UnbindButtons()
        {
            if (closeLobbyButton != null) closeLobbyButton.onClick.RemoveAllListeners();
            if (refreshScanButton != null) refreshScanButton.onClick.RemoveAllListeners();
            if (manualIpCornerButton != null) manualIpCornerButton.onClick.RemoveAllListeners();
            if (manualIpConfirmButton != null) manualIpConfirmButton.onClick.RemoveAllListeners();
            if (manualIpCancelButton != null) manualIpCancelButton.onClick.RemoveAllListeners();
            if (nicknameJoinButton != null) nicknameJoinButton.onClick.RemoveAllListeners();
            if (nicknameCancelButton != null) nicknameCancelButton.onClick.RemoveAllListeners();
            if (readyToggleButton != null) readyToggleButton.onClick.RemoveAllListeners();
            if (startGameButton != null) startGameButton.onClick.RemoveAllListeners();
            if (leaveRoomButton != null) leaveRoomButton.onClick.RemoveAllListeners();
        }

        private void BindNetworkEvents()
        {
            if (serverScanner != null)
            {
                serverScanner.OnServerListUpdated -= HandleServerListChanged;
                serverScanner.OnServerListUpdated += HandleServerListChanged;
            }

            if (networkClient != null)
            {
                networkClient.OnWelcome -= HandleWelcome;
                networkClient.OnWelcome += HandleWelcome;
                networkClient.OnRoomStateUpdated -= HandleRoomStateUpdated;
                networkClient.OnRoomStateUpdated += HandleRoomStateUpdated;
                networkClient.OnServerError -= HandleServerError;
                networkClient.OnServerError += HandleServerError;
                networkClient.OnDisconnected -= HandleDisconnected;
                networkClient.OnDisconnected += HandleDisconnected;
                networkClient.OnKicked -= HandleKicked;
                networkClient.OnKicked += HandleKicked;
            }
        }

        private void UnbindNetworkEvents()
        {
            if (serverScanner != null)
            {
                serverScanner.OnServerListUpdated -= HandleServerListChanged;
            }

            if (networkClient != null)
            {
                networkClient.OnWelcome -= HandleWelcome;
                networkClient.OnRoomStateUpdated -= HandleRoomStateUpdated;
                networkClient.OnServerError -= HandleServerError;
                networkClient.OnDisconnected -= HandleDisconnected;
                networkClient.OnKicked -= HandleKicked;
            }
        }

        private void StartBackgroundScan()
        {
            if (serverScanner == null)
            {
                if (scanStatusText != null)
                {
                    scanStatusText.text = "未找到局域网扫描器，请点击左下角手动输入 IP";
                }
                return;
            }

            serverScanner.StartScanning();
            serverScanner.SendDiscoveryBroadcastNow();
            RefreshServerListUI(serverScanner.DiscoveredServers);
        }

        private void OnRefreshScanClicked()
        {
            if (serverScanner == null) return;
            serverScanner.SendDiscoveryBroadcastNow();
            if (scanStatusText != null)
            {
                scanStatusText.text = "正在重新扫描局域网服务器...";
            }
        }

        private void HandleServerListChanged(IReadOnlyList<DiscoveredLanServer> servers)
        {
            if (!_isOpen) return;
            RefreshServerListUI(servers);
        }

        private void RefreshServerListUI(IReadOnlyList<DiscoveredLanServer> servers)
        {
            if (serverListContainer == null) return;

            for (int i = serverListContainer.childCount - 1; i >= 0; i--)
            {
                Destroy(serverListContainer.GetChild(i).gameObject);
            }

            if (servers == null || servers.Count == 0)
            {
                if (scanStatusText != null)
                {
                    scanStatusText.text = "正在自动扫描局域网服务器...（确保手机与主机在同一 Wi-Fi）";
                }
                return;
            }

            if (scanStatusText != null)
            {
                scanStatusText.text = $"已发现 {servers.Count} 个局域网服务器，点击直接加入";
            }

            for (int i = 0; i < servers.Count; i++)
            {
                DiscoveredLanServer srv = servers[i];
                CreateServerListButton(srv);
            }
        }

        private void CreateServerListButton(DiscoveredLanServer server)
        {
            GameObject itemObj = new GameObject($"Server_{server.ipAddress}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            itemObj.transform.SetParent(serverListContainer, false);

            LayoutElement le = itemObj.GetComponent<LayoutElement>();
            le.preferredHeight = 96f;
            le.minHeight = 96f;

            Image bg = itemObj.GetComponent<Image>();
            bg.sprite = itemFrameSprite;
            bg.type = itemFrameSprite != null ? Image.Type.Sliced : Image.Type.Simple;
            bg.color = serverCardColor;

            Button btn = itemObj.GetComponent<Button>();
            btn.targetGraphic = bg;

            string displayRoomName = string.IsNullOrWhiteSpace(server.primaryRoomName)
                ? (string.IsNullOrWhiteSpace(server.serverName) ? "局域网房间" : server.serverName)
                : server.primaryRoomName;
            int currentCount = server.primaryRoomPlayers;
            int maxCount = Mathf.Max(2, server.primaryRoomMaxPlayers);

            // 主标题：房间名 + 人数 + IP
            GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(Text));
            titleObj.transform.SetParent(itemObj.transform, false);
            RectTransform titleRt = titleObj.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 0f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.offsetMin = new Vector2(32f, 10f);
            titleRt.offsetMax = new Vector2(-32f, -10f);

            Text txt = titleObj.GetComponent<Text>();
            txt.font = itemFont;
            txt.fontSize = 32;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = darkInkColor;
            txt.text = $"{displayRoomName}   |   人数 {currentCount}/{maxCount}   |   {server.ipAddress}:{server.wsPort}";

            string capturedName = displayRoomName;
            string capturedIp = server.ipAddress;
            int capturedPort = server.wsPort;
            btn.onClick.AddListener(() => OpenNicknameDialog(capturedName, capturedIp, capturedPort));
        }

        private void OnOpenManualIpDialog()
        {
            if (manualIpDialogRoot == null) return;

            if (manualIpInput != null)
            {
                manualIpInput.text = PlayerPrefs.GetString(PrefKeyManualIp, "192.168.1.100");
            }

            if (manualPortInput != null)
            {
                manualPortInput.text = PlayerPrefs.GetInt(PrefKeyManualPort, 5000).ToString();
            }

            SetErrorText(manualIpErrorText, string.Empty);
            manualIpDialogRoot.SetActive(true);
        }

        private void OnManualIpConfirmed()
        {
            string ip = manualIpInput != null ? manualIpInput.text.Trim() : string.Empty;
            string portStr = manualPortInput != null ? manualPortInput.text.Trim() : "5000";

            if (string.IsNullOrWhiteSpace(ip))
            {
                SetErrorText(manualIpErrorText, "请输入有效的局域网 IP 地址");
                return;
            }

            if (!int.TryParse(portStr, out int port) || port <= 0 || port > 65535)
            {
                SetErrorText(manualIpErrorText, "端口号无效（默认 5000）");
                return;
            }

            PlayerPrefs.SetString(PrefKeyManualIp, ip);
            PlayerPrefs.SetInt(PrefKeyManualPort, port);
            PlayerPrefs.Save();

            if (manualIpDialogRoot != null)
            {
                manualIpDialogRoot.SetActive(false);
            }

            OpenNicknameDialog($"手动服务器", ip, port);
        }

        private void OnManualIpCancelled()
        {
            if (manualIpDialogRoot != null)
            {
                manualIpDialogRoot.SetActive(false);
            }
        }

        private void OpenNicknameDialog(string serverName, string ip, int port)
        {
            _selectedServerName = serverName;
            _selectedIp = ip;
            _selectedPort = port;
            _isWaitingAuth = false;

            if (nicknameTargetServerText != null)
            {
                nicknameTargetServerText.text = $"目标房间：{serverName} ({ip}:{port})";
            }

            if (nicknameInput != null)
            {
                nicknameInput.text = PlayerPrefs.GetString(PrefKeyNickname, "玩家");
            }

            SetErrorText(nicknameErrorText, string.Empty);
            if (nicknameJoinButton != null)
            {
                nicknameJoinButton.interactable = true;
            }

            if (nicknameDialogRoot != null)
            {
                nicknameDialogRoot.SetActive(true);
            }
        }

        private void OnNicknameJoinClicked()
        {
            if (_isWaitingAuth) return;

            string nickname = nicknameInput != null ? nicknameInput.text.Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(nickname))
            {
                SetErrorText(nicknameErrorText, "请输入昵称后再加入");
                return;
            }

            if (nickname.Length > 14)
            {
                SetErrorText(nicknameErrorText, "昵称最多 14 个字符");
                return;
            }

            if (networkClient == null)
            {
                SetErrorText(nicknameErrorText, "未找到网络管理器组件");
                return;
            }

            PlayerPrefs.SetString(PrefKeyNickname, nickname);
            PlayerPrefs.Save();

            _isWaitingAuth = true;
            SetErrorText(nicknameErrorText, string.Empty);
            if (nicknameJoinButton != null)
            {
                nicknameJoinButton.interactable = false;
            }

            bool sameServerAlreadyConnected = networkClient.IsConnected
                && string.Equals(networkClient.ConnectedIp, _selectedIp, System.StringComparison.OrdinalIgnoreCase)
                && networkClient.ConnectedPort == _selectedPort
                && string.IsNullOrEmpty(networkClient.PlayerId);

            if (sameServerAlreadyConnected)
            {
                networkClient.SendHello(nickname);
            }
            else
            {
                networkClient.ClearReconnectToken();
                networkClient.Connect(_selectedIp, _selectedPort, nickname);
            }
        }

        private void OnNicknameCancelled()
        {
            _isWaitingAuth = false;
            if (nicknameDialogRoot != null)
            {
                nicknameDialogRoot.SetActive(false);
            }

            if (networkClient != null && string.IsNullOrEmpty(networkClient.PlayerId) && networkClient.IsConnected)
            {
                networkClient.Disconnect();
            }
        }

        private void HandleWelcome(WelcomePayloadDto welcome)
        {
            if (!_isOpen) return;

            _isWaitingAuth = false;
            serverScanner?.StopScanning();
            if (nicknameDialogRoot != null)
            {
                nicknameDialogRoot.SetActive(false);
            }

            // 昵称校验通过，一步直达默认房间大厅
            networkClient?.QuickJoinRoom();
        }

        private void HandleRoomStateUpdated(RoomStatePayloadDto room)
        {
            if (!_isOpen || room == null) return;

            if (string.Equals(room.state, "Playing", System.StringComparison.OrdinalIgnoreCase))
            {
                // 对局已正式开始，自动收起联机大厅回到牌桌画面
                CloseLobby();
                return;
            }

            ShowRoomLobbyView(room);
        }

        private void HandleServerError(ErrorPayloadDto err)
        {
            if (!_isOpen || err == null) return;

            _isWaitingAuth = false;
            if (nicknameJoinButton != null)
            {
                nicknameJoinButton.interactable = true;
            }

            if (string.Equals(err.code, "NICKNAME_TAKEN", System.StringComparison.OrdinalIgnoreCase))
            {
                // 重名：停留在原昵称输入界面不关闭，红字提示修改
                if (nicknameDialogRoot != null && !nicknameDialogRoot.activeSelf)
                {
                    nicknameDialogRoot.SetActive(true);
                }

                SetErrorText(nicknameErrorText, "名字已被占用，请换一个");
                return;
            }

            if (nicknameDialogRoot != null && nicknameDialogRoot.activeSelf)
            {
                SetErrorText(nicknameErrorText, string.IsNullOrWhiteSpace(err.message) ? $"加入失败：{err.code}" : err.message);
            }
            else if (roomStatusText != null && roomLobbyViewRoot != null && roomLobbyViewRoot.activeSelf)
            {
                roomStatusText.text = string.IsNullOrWhiteSpace(err.message) ? err.code : err.message;
            }
        }

        private void HandleDisconnected(string reason)
        {
            if (!_isOpen) return;

            _isWaitingAuth = false;
            if (nicknameJoinButton != null)
            {
                nicknameJoinButton.interactable = true;
            }

            if (nicknameDialogRoot != null && nicknameDialogRoot.activeSelf)
            {
                SetErrorText(nicknameErrorText, $"连接失败：{reason}");
            }
            else if (roomLobbyViewRoot != null && roomLobbyViewRoot.activeSelf)
            {
                ShowServerListView();
                StartBackgroundScan();
                if (scanStatusText != null)
                {
                    scanStatusText.text = $"与服务器断开连接：{reason}";
                }
            }
        }

        private void HandleKicked(string reason)
        {
            if (!_isOpen) return;
            ShowServerListView();
            StartBackgroundScan();
            if (scanStatusText != null)
            {
                scanStatusText.text = $"已返回大厅：{reason}";
            }
        }

        private void ShowServerListView()
        {
            if (headerTitleText != null) headerTitleText.text = "联机大厅";
            if (serverListViewRoot != null) serverListViewRoot.SetActive(true);
            if (roomLobbyViewRoot != null) roomLobbyViewRoot.SetActive(false);
            if (manualIpDialogRoot != null) manualIpDialogRoot.SetActive(false);
            if (nicknameDialogRoot != null) nicknameDialogRoot.SetActive(false);
        }

        private void ShowRoomLobbyView(RoomStatePayloadDto room)
        {
            if (headerTitleText != null) headerTitleText.text = "房间大厅";
            if (serverListViewRoot != null) serverListViewRoot.SetActive(false);
            if (manualIpDialogRoot != null) manualIpDialogRoot.SetActive(false);
            if (nicknameDialogRoot != null) nicknameDialogRoot.SetActive(false);
            if (roomLobbyViewRoot != null) roomLobbyViewRoot.SetActive(true);

            int playerCount = room.players != null ? room.players.Count : 0;
            if (roomTitleText != null)
            {
                roomTitleText.text = $"{room.roomName}  ({room.roomId})   人数：{playerCount}";
            }

            string myId = networkClient != null ? networkClient.PlayerId : string.Empty;
            bool isHost = !string.IsNullOrEmpty(myId) && myId == room.hostPlayerId;
            bool myReady = false;
            bool mySpectator = false;
            bool allNonHostReady = true;

            if (playerListContainer != null)
            {
                for (int i = playerListContainer.childCount - 1; i >= 0; i--)
                {
                    Destroy(playerListContainer.GetChild(i).gameObject);
                }

                if (room.players != null)
                {
                    for (int i = 0; i < room.players.Count; i++)
                    {
                        PlayerPublicNetDto p = room.players[i];
                        bool isMe = p.playerId == myId;
                        bool pIsHost = p.playerId == room.hostPlayerId;
                        if (isMe)
                        {
                            myReady = p.isReady;
                            mySpectator = p.isSpectator;
                        }

                        if (!pIsHost && !p.isSpectator && !p.isReady)
                        {
                            allNonHostReady = false;
                        }

                        CreatePlayerRow(p, pIsHost, isMe);
                    }
                }
            }

            if (readyToggleButton != null)
            {
                readyToggleButton.gameObject.SetActive(!isHost && !mySpectator);
                Image btnImg = readyToggleButton.GetComponent<Image>();
                if (btnImg != null)
                {
                    btnImg.color = myReady ? readyOffColor : readyOnColor;
                }
            }

            if (readyToggleButtonText != null)
            {
                readyToggleButtonText.text = myReady ? "取消准备" : "准备";
            }

            if (startGameButton != null)
            {
                startGameButton.gameObject.SetActive(isHost);
                startGameButton.interactable = playerCount >= 1 && allNonHostReady;
            }

            if (roomStatusText != null)
            {
                if (!allNonHostReady)
                {
                    roomStatusText.text = "等待房间内所有玩家点击准备...";
                }
                else if (playerCount < 2)
                {
                    roomStatusText.text = isHost
                        ? "点击「开始游戏」可自动补齐 (bot) 机器人开打，或等待好友加入"
                        : "等待房主开始游戏...";
                }
                else
                {
                    roomStatusText.text = isHost ? "全员已就绪，点击「开始游戏」发牌开打（空位自动补机器人）！" : "全员已就绪，等待房主开始游戏...";
                }
            }
        }

        private void CreatePlayerRow(PlayerPublicNetDto player, bool isHost, bool isMe)
        {
            GameObject row = new GameObject($"Player_{player.playerId}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.transform.SetParent(playerListContainer, false);

            LayoutElement le = row.GetComponent<LayoutElement>();
            le.preferredHeight = 76f;
            le.minHeight = 76f;

            Image bg = row.GetComponent<Image>();
            bg.sprite = itemFrameSprite;
            bg.type = itemFrameSprite != null ? Image.Type.Sliced : Image.Type.Simple;
            bg.color = playerCardColor;

            GameObject labelObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelObj.transform.SetParent(row.transform, false);
            RectTransform rt = labelObj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(28f, 6f);
            rt.offsetMax = new Vector2(-28f, -6f);

            string roleTag = isHost ? "[房主]" : (player.isSpectator ? "[观战]" : "[玩家]");
            string meTag = isMe ? " (你)" : string.Empty;
            string readyTag = isHost
                ? "房主就绪"
                : (player.isSpectator ? "观战中" : (player.isReady ? "已准备" : "未准备"));

            Text txt = labelObj.GetComponent<Text>();
            txt.font = itemFont;
            txt.fontSize = 30;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = darkInkColor;
            txt.text = $"{roleTag}  {player.nickname}{meTag}      ——  {readyTag}";
        }

        private void OnReadyToggleClicked()
        {
            if (networkClient == null || networkClient.LatestRoomState == null) return;
            string myId = networkClient.PlayerId;
            bool currentReady = false;
            var players = networkClient.LatestRoomState.players;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i].playerId == myId)
                    {
                        currentReady = players[i].isReady;
                        break;
                    }
                }
            }

            networkClient.SetReady(!currentReady);
        }

        private void OnStartGameClicked()
        {
            networkClient?.StartGame();
        }

        private void OnLeaveRoomClicked()
        {
            if (networkClient != null)
            {
                if (networkClient.IsConnected)
                {
                    networkClient.LeaveRoom();
                    networkClient.Disconnect();
                }
                networkClient.ClearReconnectToken();
            }

            ShowServerListView();
            StartBackgroundScan();
        }

        private void HideAllImmediate()
        {
            if (panelRoot != null) panelRoot.SetActive(false);
            if (manualIpDialogRoot != null) manualIpDialogRoot.SetActive(false);
            if (nicknameDialogRoot != null) nicknameDialogRoot.SetActive(false);
        }

        private static void SetErrorText(Text target, string msg)
        {
            if (target != null)
            {
                target.text = msg ?? string.Empty;
                target.gameObject.SetActive(!string.IsNullOrEmpty(msg));
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            LanServerScanner scanner,
            LanNetworkClient client,
            GameObject root,
            Button closeBtn,
            Text headerTitle,
            GameObject srvListView,
            Text scanStatus,
            Transform srvContainer,
            Button refreshBtn,
            Button manualCornerBtn,
            GameObject manualDialog,
            InputField ipInput,
            InputField portInput,
            Text manualErr,
            Button manualConfirmBtn,
            Button manualCancelBtn,
            GameObject nickDialog,
            Text nickTargetSrv,
            InputField nickInput,
            Text nickErr,
            Button nickJoinBtn,
            Button nickCancelBtn,
            GameObject roomView,
            Text roomTitle,
            Text roomStatus,
            Transform playerContainer,
            Button readyBtn,
            Text readyBtnText,
            Button startBtn,
            Button leaveBtn,
            Sprite frameSprite,
            Font font)
        {
            serverScanner = scanner;
            networkClient = client;
            panelRoot = root;
            closeLobbyButton = closeBtn;
            headerTitleText = headerTitle;
            serverListViewRoot = srvListView;
            scanStatusText = scanStatus;
            serverListContainer = srvContainer;
            refreshScanButton = refreshBtn;
            manualIpCornerButton = manualCornerBtn;
            manualIpDialogRoot = manualDialog;
            manualIpInput = ipInput;
            manualPortInput = portInput;
            manualIpErrorText = manualErr;
            manualIpConfirmButton = manualConfirmBtn;
            manualIpCancelButton = manualCancelBtn;
            nicknameDialogRoot = nickDialog;
            nicknameTargetServerText = nickTargetSrv;
            nicknameInput = nickInput;
            nicknameErrorText = nickErr;
            nicknameJoinButton = nickJoinBtn;
            nicknameCancelButton = nickCancelBtn;
            roomLobbyViewRoot = roomView;
            roomTitleText = roomTitle;
            roomStatusText = roomStatus;
            playerListContainer = playerContainer;
            readyToggleButton = readyBtn;
            readyToggleButtonText = readyBtnText;
            startGameButton = startBtn;
            leaveRoomButton = leaveBtn;
            itemFrameSprite = frameSprite;
            itemFont = font;
        }
#endif
    }
}
