# Dont Boom Me 前后端通信协议文档 (Protocol.md)

> **规范要求**：本项目采用前后端同仓（Monorepo）架构。所有 JSON 消息结构、字段名、枚举值或状态机流程变更，**必须先更新本文档**，再同步修改服务端（`Server/`）与 Unity 客户端（`Assets/Scripts/Network/`）。

---

## 1. 传输层与连接端点

| 服务 | 协议 | 默认端口（可在 `server_config.json` 修改） | 路径 / 说明 |
| --- | --- | --- | --- |
| 游戏主通道 | WebSocket (`ws://`) | `5000` | `ws://<LAN_IP>:<Port>/ws` |
| Web GUI 管理面板 | HTTP (`http://`) | `5000` | `http://<LAN_IP>:<Port>/admin` |
| 管理面板 API | HTTP REST + WS | `5000` | `/api/admin/*`（需 Bearer Token） |
| 局域网自动发现 | UDP Broadcast | `5001` | 客户端广播探测，服务端单播回复 + 周期性局域网信标 |

---

## 2. UDP 局域网发现协议（LAN Discovery）

### 2.1 客户端广播探测包（Client -> `255.255.255.255:<UdpPort>`）
```json
{
  "magic": "DBM_DISCOVER_REQ",
  "protocolVersion": 1
}
```

### 2.2 服务端响应 / 周期广播信标（Server -> Client）
```json
{
  "magic": "DBM_DISCOVER_RES",
  "protocolVersion": 1,
  "serverName": "Dont Boom Me LAN Server",
  "lanIps": ["192.168.1.100"],
  "wsPort": 5000,
  "onlinePlayers": 3,
  "maxPlayers": 50,
  "activeRooms": 1,
  "maxRooms": 10,
  "primaryRoomName": "欢乐局",
  "primaryRoomPlayers": 2,
  "primaryRoomMaxPlayers": 5
}
```
- 客户端收到后可展示在局域网房间/服务器列表中（例如：`房间名 / 当前人数 2/5 / IP`），同时保留角落「手动输入 IP」入口。

---

## 3. WebSocket 通用消息封包

所有客户端与服务端之间的 WebSocket 文本帧均为 UTF-8 JSON，使用统一封包（小驼峰 `camelCase`）：

```json
{
  "type": "message_type",
  "seq": 101,
  "timestamp": 1734400000000,
  "payload": {}
}
```

- `type` (`string`)：消息类型标识（见第 5 节）。
- `seq` (`long`)：可选序列号，客户端请求时递增，服务端响应时可原样回传用于关联请求。
- `timestamp` (`long`)：UTC 毫秒时间戳。
- `payload` (`object`)：具体业务数据。

---

## 4. 卡牌类型与枚举定义（共 14 种，默认牌库 56 张）

| 枚举名 (`cardType`) | 中文名 | 对应 Unity 资产 | 默认数量 | 分类与核心效果 |
| --- | --- | --- | --- | --- |
| `Bomb` | 炸弹 | `12_爆炸` | 4 | 抽到即爆；有拆除则进入拆弹，无拆除但有复活则自动复活并移出炸弹，否则淘汰 |
| `Defuse` | 拆除 | `01_拆除` | 6 | 抽到炸弹时自动消耗，玩家自选位置（0=牌顶 ~ N=牌底）将炸弹插回牌堆 |
| `Prophecy` | 预言 | `05_预言` | 4 | 查看牌堆顶最多 3 张牌，并自由重排其顺序 |
| `SeeFuture` | 透视 | `04_透视` | 5 | 仅查看牌堆顶（或配置为牌堆底）最多 `seeFutureLookCount`（默认 3）张牌，不改变顺序 |
| `Skip` | 跳过 | `06_跳过` | 7 | **过回合类**：结束当前 1 个回合（不摸牌） |
| `Reverse` | 转向 | `07_转向` | 5 | **过回合类**：反转行动顺序并结束当前 1 个回合（2 人局等同跳过） |
| `PassTheBuck` | 甩锅 | `10_甩锅` | 5 | **过回合类**：结束己方回合，指定任意一名其他存活玩家（未传则默认下家），将己方剩余回合数 +1 转移给目标玩家 |
| `PassTheBuckX2` | 甩锅x2 | `11_甩锅x2` | 3 | **过回合类**：结束己方回合，指定任意一名其他存活玩家（未传则默认下家），将己方剩余回合数 +2 转移给目标玩家 |
| `Shuffle` | 洗牌 | `02_洗牌` | 4 | 立即随机洗混牌堆 |
| `DrawBottom` | 抽底 | `03_抽底` | 4 | 从牌堆最底部抽 1 张牌来代替正常摸牌结束回合 |
| `Demand` | 索要 | `08_索要` | 4 | 指定一名存活且有手牌的玩家，由对方自选 1 张手牌交给自己 |
| `Swap` | 交换 | `09_交换` | 3 | 指定一名存活玩家，双方交换全部手牌 |
| `Revive` | 复活 | `13_复活` | 1 | 被动保命：抽到炸弹且无拆除时自动消耗，抵消淘汰并将该张炸弹彻底移出游戏 |
| `Greed` | 强欲 | `14_强欲` | 1 | 安全从牌堆抽 2 张非炸弹牌（遇到炸弹跳过并在抽完后洗回牌堆） |

> **残局死斗模式（Deathmatch）**：当牌堆中剩余炸弹为 0 且场上无待插回炸弹（或牌堆摸空），同时存活人数 `>= 2` 时，服务端自动切入 `isDeathmatch = true`：
> - 禁止摸牌（`draw_card` 与 `DrawBottom` 不可用）。
> - 轮到自己回合时，**必须打出至少 1 张过回合类牌**（`Skip` / `Reverse` / `PassTheBuck` / `PassTheBuckX2`）；若回合超时或手牌中没有任何过回合类牌可打（或主动认输），直接判负淘汰。

---

## 5. WebSocket 消息目录

### 5.1 连接、心跳与重连

#### `c2s_hello`（客户端 -> 服务端）
首次连接或断线重连后立即发送：
```json
{
  "type": "c2s_hello",
  "payload": {
    "nickname": "玩家A",
    "reconnectToken": ""
  }
}
```
- `reconnectToken` 为空表示新玩家；非空表示尝试断线重连并恢复原 `playerId` 与所在房间状态。
- **全服在线重名检测（忽略大小写）**：若 `nickname` 与当前已在线的其他玩家重复（不含携带自身有效 `reconnectToken` 重连的情况），服务端拒绝认证并返回 `s2c_error`：`code = "NICKNAME_TAKEN"`、`message = "名字已被占用，请换一个"`。客户端收到该错误后保留连接与昵称输入界面，提示玩家修改昵称后重试。

#### `s2c_welcome`（服务端 -> 客户端）
```json
{
  "type": "s2c_welcome",
  "payload": {
    "playerId": "p_8f3a1c2d",
    "nickname": "玩家A",
    "reconnectToken": "tok_xxxx",
    "reconnected": false,
    "roomId": ""
  }
}
```

#### `c2s_ping` / `s2c_pong`
客户端每 5 秒发送一次 `c2s_ping`，服务端立即回复 `s2c_pong`。

#### `s2c_error`（服务端 -> 客户端）
```json
{
  "type": "s2c_error",
  "payload": {
    "code": "INVALID_ACTION",
    "message": "当前不是你的回合"
  }
}
```

---

### 5.2 大厅与房间管理

| 消息类型 | 方向 | Payload 说明 |
| --- | --- | --- |
| `c2s_list_rooms` | C->S | `{}` 请求房间列表 |
| `s2c_room_list` | S->C | `{ "rooms": [ { "roomId", "roomName", "playerCount", "maxPlayers", "state" } ] }` |
| `c2s_create_room` | C->S | `{ "roomName": "欢乐局" }` |
| `c2s_join_room` | C->S | `{ "roomId": "R1001" }`（若对局已开始，则自动以观战身份进入） |
| `c2s_quick_join` | C->S | `{}` 一步直达默认大厅房间：优先加入等待中且未满的房间；若无等待房间且存在进行中房间，则以观战身份加入；若无任何房间则自动创建默认房间 |
| `c2s_leave_room` | C->S | `{}` 离开当前房间 |
| `c2s_set_ready` | C->S | `{ "isReady": true }` 准备/取消准备 |
| `c2s_start_game` | C->S | `{}` 房主发起开局（开启 `autoFillBots=true` 时允许 1 名真人房主直接开局并自动补齐带 `(bot)` 后缀的机器人至 `maxPlayersPerRoom` 人；关闭时需至少 2 名真人且全员准备） |
| `s2c_room_state` | S->C | 广播房间完整快照（见 5.3） |
| `RoomPlayersSync` | S->C | 广播房间全员玩家状态列表（见 5.3.1） |
| `TurnStateSync` | S->C | 广播权威回合与倒计时状态（见 5.3.2） |
| `GameOver` | S->C | 广播对局胜负结算信息（见 5.3.3） |
| `s2c_kicked` | S->C | `{ "reason": "管理员移出房间" }` |

---

### 5.3 对局状态快照（`s2c_room_state`）

每次房间成员变化、发牌、出牌、摸牌、二次交互、回合切换、重连时，服务端向房间内每个玩家发送**个性化视图**（隐藏其他玩家的具体手牌，只发 `handCount`；自己的 `myHand` 完整下发）：

```json
{
  "type": "s2c_room_state",
  "payload": {
    "roomId": "R1001",
    "roomName": "欢乐局",
    "hostPlayerId": "p_8f3a1c2d",
    "state": "Playing",
    "direction": 1,
    "deckCount": 31,
    "remainingBombs": 4,
    "isDeathmatch": false,
    "currentTurnPlayerId": "p_8f3a1c2d",
    "turnsRemaining": 1,
    "turnDeadlineUtcMs": 1734400030000,
    "topDiscardCard": { "instanceId": "c_12", "cardType": "Skip" },
    "pendingAction": {
      "actionType": "None",
      "actorPlayerId": "",
      "sourcePlayerId": "",
      "deadlineUtcMs": 0,
      "previewCards": []
    },
    "winnerPlayerId": "",
    "totalPlayerCount": 4,
    "alivePlayerCount": 2,
    "spectatorCount": 2,
    "players": [
      {
        "playerId": "p_8f3a1c2d",
        "nickname": "玩家A",
        "seatIndex": 0,
        "avatarIndex": 0,
        "isReady": true,
        "isAlive": true,
        "isSpectator": false,
        "isConnected": true,
        "isBot": false,
        "handCount": 5
      }
    ],
    "myHand": [
      { "instanceId": "c_01", "cardType": "Defuse" },
      { "instanceId": "c_07", "cardType": "Skip" }
    ]
  }
}
```

- `state` 枚举：`Waiting`（等待中）、`Playing`（对局中）、`Finished`（已结算）。
- `pendingAction.actionType` 枚举：
  - `None`：常规出牌/摸牌阶段。
  - `DefuseInsertBomb`：等待拆弹者提交炸弹插回索引。
  - `ProphecyReorder`：等待预言打出者提交顶 3 张新顺序（`previewCards` 仅对 `actorPlayerId` 可见）。
  - `DemandGiveCard`：等待被索要方选择 1 张手牌交给发起者。

#### 5.3.1 全员玩家状态同步（`RoomPlayersSync`）

任何玩家加入、离开、断线、重连、淘汰、开局发牌或手牌数量发生变化时，服务端立即向房间内**所有在线客户端**广播完整的 `RoomPlayersSync` 消息，驱动顶部横向玩家头像栏的实时同步：

```json
{
  "type": "RoomPlayersSync",
  "payload": {
    "roomId": "R1001",
    "roomState": "Playing",
    "players": [
      {
        "playerId": "p_8f3a1c2d",
        "playerName": "玩家A",
        "seatIndex": 0,
        "avatarIndex": 0,
        "handCount": 5,
        "isAlive": true,
        "isOnline": true,
        "isSpectator": false,
        "isBot": false
      }
    ]
  }
}
```

- `playerId` (`string`)：玩家唯一 ID（机器人为 `bot_xxxx`）。
- `playerName` (`string`)：玩家昵称（机器人强制带 `(bot)` 后缀，如 `阿哲(bot)`、`团子(bot)`）。
- `seatIndex` (`int`)：座位序号（从 `0` 开始按加入/座位顺序排列）。
- `avatarIndex` (`int`)：默认头像/配色索引（服务端在玩家加入房间时分配并保持稳定，范围 `0~7` 循环）。
- `handCount` (`int`)：当前剩余手牌数量。
- `isAlive` (`bool`)：是否存活（淘汰后为 `false`，客户端头像自动置灰）。
- `isOnline` (`bool`)：当前 WebSocket 是否在线（断线保留座位期间为 `false`，机器人恒为 `true`）。
- `isSpectator` (`bool`)：是否为观战者（中途加入或非参战位）。
- `isBot` (`bool`)：是否为服务端补位机器人。

#### 5.3.2 权威回合与倒计时同步（`TurnStateSync`）

开局、回合切换、回合重置、残局死斗切换、断线重连或对局结束时，服务端根据 `server_config.json` 中的 `turnTimeoutSeconds`（二次交互期间对应 `pendingActionTimeoutSeconds`）计算权威剩余秒数，立即向房间内所有客户端广播 `TurnStateSync`：

```json
{
  "type": "TurnStateSync",
  "payload": {
    "roomId": "R1001",
    "roomState": "Playing",
    "currentPlayerId": "p_8f3a1c2d",
    "currentPlayerName": "玩家A",
    "turnDuration": 30.0,
    "remainingSeconds": 30.0,
    "isSuddenDeath": false,
    "turnsRemaining": 1
  }
}
```

- `currentPlayerId` (`string`)：当前行动玩家 ID（非对局中或已结算时为空字符串）。
- `currentPlayerName` (`string`)：当前行动玩家昵称（供客户端提示“你的回合 / XXX 思考中”）。
- `turnDuration` (`float`)：本回合总时长（秒），来源于 `server_config.json`。
- `remainingSeconds` (`float`)：服务端权威剩余倒计时（秒），客户端据此计算 `remainingSeconds / turnDuration` 并本地平滑递减。
- `isSuddenDeath` (`bool`)：是否处于残局死斗模式（对应房间 `isDeathmatch`）。
- `turnsRemaining` (`int`)：当前玩家仍需连续执行的回合次数（甩锅叠加时 `>= 2`）。
- **超时权威判定**：服务端后台定时巡检（`RoomTimeoutWorker`），当倒计时归零时自动执行超时逻辑——常规模式自动摸牌，残局死斗模式直接判负淘汰——并广播事件、`RoomPlayersSync` 与新的 `TurnStateSync`，防止客户端篡改计时。

#### 5.3.3 对局胜负结算广播（`GameOver`）

当场上仅剩 1 名存活玩家时，服务端将房间切为 `Finished` 状态，并在推送 `s2c_room_state` 的同时向房间全员广播 `GameOver`：

```json
{
  "type": "GameOver",
  "payload": {
    "roomId": "R1001",
    "winnerPlayerId": "p_8f3a1c2d",
    "winnerName": "玩家A",
    "winnerIsBot": false,
    "isDeathmatch": false,
    "summary": "对局结束！胜利者：玩家A"
  }
}
```

---

### 5.4 对局操作指令

#### `c2s_play_card`（打出卡牌）
```json
{
  "type": "c2s_play_card",
  "payload": {
    "cardInstanceId": "c_07",
    "targetPlayerId": ""
  }
}
```
- 打出 `Demand`（索要）或 `Swap`（交换）时，必须传入合法的存活 `targetPlayerId`。
- 打出 `PassTheBuck`（甩锅）或 `PassTheBuckX2`（甩锅x2）时，可传入任意一名其他存活玩家的 `targetPlayerId` 直接转移回合；若留空则默认转移给当前行动方向的下家。

#### `c2s_draw_card`（正常摸牌结束当前回合）
```json
{
  "type": "c2s_draw_card",
  "payload": {}
}
```
- 死斗模式下禁止摸牌，服务端返回 `DEATHMATCH_NO_DRAW`。

#### `c2s_defuse_insert`（拆除后选择炸弹插回位置）
```json
{
  "type": "c2s_defuse_insert",
  "payload": {
    "insertIndex": 0
  }
}
```
- `0` 表示牌堆最顶部，`deckCount` 表示最底部；超出范围由服务端钳制到 `[0, deckCount]`。

#### `c2s_prophecy_reorder`（预言重排牌堆顶最多 3 张）
```json
{
  "type": "c2s_prophecy_reorder",
  "payload": {
    "orderedCardInstanceIds": ["c_31", "c_19", "c_42"]
  }
}
```
- 数组第 0 项将成为牌堆最顶部（下一张被摸到的牌）。

#### `c2s_demand_give`（回应索要，选择 1 张手牌交出）
```json
{
  "type": "c2s_demand_give",
  "payload": {
    "cardInstanceId": "c_15"
  }
}
```

#### `s2c_see_future`（透视私有推送，仅发给打出者）
```json
{
  "type": "s2c_see_future",
  "payload": {
    "fromBottom": false,
    "cards": [
      { "instanceId": "c_31", "cardType": "Bomb" },
      { "instanceId": "c_19", "cardType": "Skip" },
      { "instanceId": "c_42", "cardType": "Shuffle" }
    ]
  }
}
```

#### `s2c_game_event`（广播局内事件，供客户端播放动画与日志提示）
```json
{
  "type": "s2c_game_event",
  "payload": {
    "eventType": "CardPlayed",
    "actorPlayerId": "p_8f3a1c2d",
    "targetPlayerId": "",
    "cardType": "Skip",
    "summary": "玩家A 打出了【跳过】"
  }
}
```
常见 `eventType`：`GameStarted`、`CardPlayed`、`CardDrawn`、`BombDefused`、`BombRevived`、`PlayerEliminated`、`DeckShuffled`、`HandsSwapped`、`CardDemanded`、`DeathmatchStarted`、`GameFinished`、`TurnTimeout`。

---

## 6. 错误码列表

| Code | 说明 |
| --- | --- |
| `INVALID_JSON` | JSON 解析失败 |
| `NOT_AUTHENTICATED` | 未先发送 `c2s_hello` |
| `SERVER_FULL` | 已达 `MaxPlayers` 上限 |
| `ROOM_LIMIT_REACHED` | 已达 `MaxRooms` 上限 |
| `ROOM_NOT_FOUND` | 房间不存在 |
| `ROOM_FULL` | 房间已满 |
| `ROOM_ALREADY_STARTED` | 对局已开始，无法加入 |
| `NOT_HOST` | 仅房主可执行该操作 |
| `NOT_ENOUGH_PLAYERS` | 至少需要 2 名玩家才能开局 |
| `PLAYERS_NOT_READY` | 仍有玩家未准备 |
| `NOT_YOUR_TURN` | 当前不是你的回合 |
| `PENDING_ACTION_REQUIRED` | 当前有待完成的二次交互（拆弹/预言/索要） |
| `INVALID_CARD` | 手牌中不存在该卡牌或该卡牌不能主动打出 |
| `INVALID_TARGET` | 目标玩家无效或无手牌 |
| `DEATHMATCH_NO_DRAW` | 残局死斗模式下禁止摸牌，必须打出过回合类牌 |
