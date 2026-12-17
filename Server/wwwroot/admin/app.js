(() => {
  const CARD_LABELS = {
    Bomb: "炸弹",
    Defuse: "拆除",
    Prophecy: "预言",
    SeeFuture: "透视",
    Skip: "跳过",
    Reverse: "转向",
    PassTheBuck: "甩锅",
    PassTheBuckX2: "甩锅x2",
    Shuffle: "洗牌",
    DrawBottom: "抽底",
    Demand: "索要",
    Swap: "交换",
    Revive: "复活",
    Greed: "强欲"
  };

  let authToken = localStorage.getItem("dbm_admin_token") || "";
  let lastLogId = 0;
  let pollTimer = null;
  let loadedConfig = null;

  const $ = (id) => document.getElementById(id);

  async function apiFetch(path, options = {}) {
    const headers = Object.assign({ "Content-Type": "application/json" }, options.headers || {});
    if (authToken) {
      headers["Authorization"] = `Bearer ${authToken}`;
    }

    const res = await fetch(path, { ...options, headers });
    if (res.status === 401) {
      handleLogout();
      throw new Error("未登录或会话已过期");
    }

    if (!res.ok) {
      const text = await res.text();
      throw new Error(text || `请求失败 (${res.status})`);
    }

    return res.json();
  }

  function showApp() {
    $("login-view").classList.add("hidden");
    $("app-view").classList.remove("hidden");
    loadConfig();
    refreshAll();
    if (pollTimer) clearInterval(pollTimer);
    pollTimer = setInterval(refreshAll, 2000);
  }

  function handleLogout() {
    authToken = "";
    localStorage.removeItem("dbm_admin_token");
    if (pollTimer) clearInterval(pollTimer);
    $("app-view").classList.add("hidden");
    $("login-view").classList.remove("hidden");
  }

  async function login() {
    $("login-error").textContent = "";
    try {
      const data = await apiFetch("/api/admin/login", {
        method: "POST",
        body: JSON.stringify({
          username: $("login-user").value.trim(),
          password: $("login-pass").value
        })
      });
      authToken = data.token;
      localStorage.setItem("dbm_admin_token", authToken);
      showApp();
    } catch (err) {
      $("login-error").textContent = "账号或密码错误，请检查 server_config.json";
    }
  }

  async function refreshAll() {
    if (!authToken) return;
    try {
      const [overview, logsData] = await Promise.all([
        apiFetch("/api/admin/overview"),
        apiFetch(`/api/admin/logs?afterId=${lastLogId}`)
      ]);
      renderOverview(overview);
      appendLogs(logsData.entries || []);
    } catch (err) {
      console.error(err);
    }
  }

  function renderOverview(data) {
    $("server-title").textContent = data.serverName || "Dont Boom Me 局域网服务端";
    $("stat-players").textContent = `${data.onlinePlayers} / ${data.maxPlayers}`;
    $("stat-rooms").textContent = `${data.activeRooms} / ${data.maxRooms}`;
    $("stat-http-port").textContent = data.httpPort;
    $("stat-udp-port").textContent = data.udpDiscoveryPort;

    const ipBox = $("lan-ip-list");
    ipBox.innerHTML = "";
    (data.lanIps || []).forEach((ip) => {
      const span = document.createElement("span");
      span.className = "ip-badge";
      span.textContent = `ws://${ip}:${data.httpPort}/ws`;
      ipBox.appendChild(span);
    });

    const roomsBox = $("rooms-container");
    roomsBox.innerHTML = "";
    if (!data.rooms || data.rooms.length === 0) {
      roomsBox.innerHTML = '<div class="empty-hint">暂无活跃房间</div>';
    } else {
      data.rooms.forEach((item) => {
        const s = item.summary;
        const row = document.createElement("div");
        row.className = "item-row";
        row.innerHTML = `
          <div>
            <div class="item-title">[${s.roomId}] ${escapeHtml(s.roomName)} ${s.isDeathmatch ? '<span class="pill pill-warn">死斗模式</span>' : ""}</div>
            <div class="item-meta">状态: ${s.state} | 人数: ${s.playerCount}/${s.maxPlayers} | 剩余牌堆: ${s.deckCount} 张 | 剩余炸弹: ${s.remainingBombs} 张</div>
          </div>
          <button class="btn btn-danger btn-sm" data-disband="${s.roomId}">解散房间</button>
        `;
        row.querySelector("button").addEventListener("click", () => disbandRoom(s.roomId));
        roomsBox.appendChild(row);
      });
    }

    const playersBox = $("players-container");
    playersBox.innerHTML = "";
    if (!data.players || data.players.length === 0) {
      playersBox.innerHTML = '<div class="empty-hint">暂无在线玩家</div>';
    } else {
      data.players.forEach((p) => {
        const row = document.createElement("div");
        row.className = "item-row";
        row.innerHTML = `
          <div>
            <div class="item-title">${escapeHtml(p.nickname)} <span class="item-meta">(${p.playerId})</span></div>
            <div class="item-meta">状态: ${p.isConnected ? "在线" : "断线重连等待"} | 房间: ${p.roomId || "大厅"} | IP: ${p.remoteIp || "-"}</div>
          </div>
          <button class="btn btn-danger btn-sm">强制踢出</button>
        `;
        row.querySelector("button").addEventListener("click", () => kickPlayer(p.playerId, p.nickname));
        playersBox.appendChild(row);
      });
    }
  }

  function appendLogs(entries) {
    if (!entries.length) return;
    const box = $("log-console");
    const nearBottom = box.scrollHeight - box.scrollTop - box.clientHeight < 40;
    entries.forEach((e) => {
      lastLogId = Math.max(lastLogId, e.id);
      const div = document.createElement("div");
      div.className = `log-line log-${e.level}`;
      div.textContent = `[${e.time}] [${e.level}] [${e.category}] ${e.message}`;
      box.appendChild(div);
    });
    if (nearBottom) {
      box.scrollTop = box.scrollHeight;
    }
  }

  async function kickPlayer(playerId, nickname) {
    if (!confirm(`确定强制踢出玩家「${nickname}」吗？`)) return;
    await apiFetch(`/api/admin/kick/${encodeURIComponent(playerId)}`, { method: "POST" });
    refreshAll();
  }

  async function disbandRoom(roomId) {
    if (!confirm(`确定强制解散房间「${roomId}」吗？`)) return;
    await apiFetch(`/api/admin/rooms/${encodeURIComponent(roomId)}/disband`, { method: "POST" });
    refreshAll();
  }

  async function loadConfig() {
    const data = await apiFetch("/api/admin/config");
    loadedConfig = data.config;
    $("config-path").textContent = `配置文件路径：${data.configPath}`;
    fillConfigForm(loadedConfig);
  }

  function fillConfigForm(cfg) {
    $("cfg-serverName").value = cfg.serverName;
    $("cfg-httpPort").value = cfg.httpPort;
    $("cfg-udpDiscoveryPort").value = cfg.udpDiscoveryPort;
    $("cfg-maxPlayers").value = cfg.maxPlayers;
    $("cfg-maxRooms").value = cfg.maxRooms;
    $("cfg-maxPlayersPerRoom").value = cfg.maxPlayersPerRoom;
    $("cfg-turnTimeoutSeconds").value = cfg.turnTimeoutSeconds;
    $("cfg-initialHandSize").value = cfg.initialHandSize;

    const deckGrid = $("deck-config-grid");
    deckGrid.innerHTML = "";
    Object.keys(CARD_LABELS).forEach((key) => {
      const val = (cfg.deckCounts && cfg.deckCounts[key] !== undefined) ? cfg.deckCounts[key] : 0;
      const div = document.createElement("div");
      div.className = "form-group";
      div.innerHTML = `
        <label>${CARD_LABELS[key]} (${key})</label>
        <input type="number" min="0" max="50" data-card-key="${key}" value="${val}" />
      `;
      div.querySelector("input").addEventListener("input", updateDeckTotal);
      deckGrid.appendChild(div);
    });
    updateDeckTotal();
  }

  function updateDeckTotal() {
    let total = 0;
    document.querySelectorAll("[data-card-key]").forEach((input) => {
      total += Math.max(0, parseInt(input.value, 10) || 0);
    });
    $("deck-total").textContent = total;
  }

  async function saveConfig() {
    if (!loadedConfig) return;
    const deckCounts = {};
    document.querySelectorAll("[data-card-key]").forEach((input) => {
      deckCounts[input.dataset.cardKey] = Math.max(0, parseInt(input.value, 10) || 0);
    });

    const updated = {
      ...loadedConfig,
      serverName: $("cfg-serverName").value.trim(),
      httpPort: parseInt($("cfg-httpPort").value, 10) || 5000,
      udpDiscoveryPort: parseInt($("cfg-udpDiscoveryPort").value, 10) || 5001,
      maxPlayers: parseInt($("cfg-maxPlayers").value, 10) || 50,
      maxRooms: parseInt($("cfg-maxRooms").value, 10) || 10,
      maxPlayersPerRoom: parseInt($("cfg-maxPlayersPerRoom").value, 10) || 5,
      turnTimeoutSeconds: parseInt($("cfg-turnTimeoutSeconds").value, 10) || 30,
      initialHandSize: parseInt($("cfg-initialHandSize").value, 10) || 5,
      deckCounts
    };

    try {
      const res = await apiFetch("/api/admin/config", {
        method: "PUT",
        body: JSON.stringify(updated)
      });
      loadedConfig = res.config;
      $("config-feedback").textContent = `${res.message}（当前牌库 ${res.totalCards} 张）`;
      refreshAll();
    } catch (err) {
      $("config-feedback").textContent = `保存失败：${err.message}`;
    }
  }

  async function reloadConfigFromDisk() {
    const res = await apiFetch("/api/admin/config/reload", { method: "POST" });
    loadedConfig = res.config;
    fillConfigForm(loadedConfig);
    $("config-feedback").textContent = "已从磁盘重新加载 server_config.json";
  }

  function escapeHtml(str) {
    return String(str)
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;")
      .replaceAll('"', "&quot;");
  }

  $("login-btn").addEventListener("click", login);
  $("login-pass").addEventListener("keydown", (e) => { if (e.key === "Enter") login(); });
  $("logout-btn").addEventListener("click", handleLogout);
  $("refresh-btn").addEventListener("click", refreshAll);
  $("clear-log-btn").addEventListener("click", () => { $("log-console").innerHTML = ""; });
  $("save-config-btn").addEventListener("click", saveConfig);
  $("reload-config-btn").addEventListener("click", reloadConfigFromDisk);

  if (authToken) {
    showApp();
  }
})();
