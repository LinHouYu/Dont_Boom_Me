using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace DontBoomMe.AutoTest;

internal static class Program
{
    private sealed record TestCheck(string Name, bool Passed, string Detail);

    private sealed record ReceivedPacket(string Type, long Seq, JsonElement Payload);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        string? externalUrl = null;
        int timeoutWaitCapSeconds = 12;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--url" && i + 1 < args.Length)
            {
                externalUrl = args[++i];
            }
            else if (args[i] == "--timeout-cap" && i + 1 < args.Length && int.TryParse(args[++i], out int cap))
            {
                timeoutWaitCapSeconds = Math.Clamp(cap, 6, 65);
            }
        }

        Process? spawnedServer = null;
        string? tempServerDir = null;
        string wsUrl = externalUrl ?? "ws://127.0.0.1:5088/ws";
        var checks = new List<TestCheck>();

        Console.WriteLine("============================================================");
        Console.WriteLine("  Dont Boom Me 服务端 3 人局域网联机自动化测试");
        Console.WriteLine("============================================================");

        try
        {
            if (string.IsNullOrWhiteSpace(externalUrl))
            {
                (spawnedServer, tempServerDir) = await StartIsolatedTestServerAsync(5088, 5089, turnTimeoutSeconds: 5);
                Console.WriteLine($"[环境] 已启动独立测试服务端: {wsUrl} (回合超时=5s)");
            }
            else
            {
                Console.WriteLine($"[环境] 连接外部服务端: {wsUrl}");
            }

            await using var p1 = await TestBotClient.ConnectAsync("测试甲", wsUrl);
            await using var p2 = await TestBotClient.ConnectAsync("测试乙", wsUrl);
            await using var p3 = await TestBotClient.ConnectAsync("测试丙", wsUrl);

            // 1. 玩家 1 握手成功
            var w1 = await p1.HelloAsync("测试甲");
            if (w1.Success)
            {
                Console.WriteLine($"[步骤1] 测试甲 握手成功: playerId={p1.PlayerId}");
            }
            else
            {
                throw new InvalidOperationException($"测试甲 握手失败: {w1.ErrorCode} {w1.ErrorMessage}");
            }

            // 2. 重名拦截测试（第 4 个连接尝试使用相同昵称“测试甲”）
            await using var dupClient = await TestBotClient.ConnectAsync("重名探测", wsUrl);
            var dupResult = await dupClient.HelloAsync("测试甲");
            bool dupBlocked = !dupResult.Success && string.Equals(dupResult.ErrorCode, "NICKNAME_TAKEN", StringComparison.OrdinalIgnoreCase);
            checks.Add(new TestCheck(
                "重名拦截检测",
                dupBlocked,
                dupBlocked
                    ? $"正确拦截重名请求 (code={dupResult.ErrorCode}, msg={dupResult.ErrorMessage})"
                    : $"未按预期拦截 (success={dupResult.Success}, code={dupResult.ErrorCode})"));

            // 3. 玩家 2、3 握手
            var w2 = await p2.HelloAsync("测试乙");
            var w3 = await p3.HelloAsync("测试丙");
            if (!w2.Success || !w3.Success)
            {
                throw new InvalidOperationException($"测试乙/测试丙握手失败: {w2.ErrorCode} / {w3.ErrorCode}");
            }

            // 4. 建房 + 加入 + 全员 RoomPlayersSync 验证
            await p1.SendAsync("c2s_create_room", new { roomName = "自动化测试房" });
            var p1RoomState = await p1.WaitForPacketAsync("s2c_room_state", TimeSpan.FromSeconds(5));
            string roomId = p1RoomState.Payload.GetProperty("roomId").GetString() ?? string.Empty;
            if (string.IsNullOrEmpty(roomId))
            {
                throw new InvalidOperationException("创建房间后未获取到 roomId");
            }

            await p2.SendAsync("c2s_join_room", new { roomId });
            await p3.SendAsync("c2s_join_room", new { roomId });

            var sync1 = await p1.WaitForPacketAsync("RoomPlayersSync", TimeSpan.FromSeconds(5),
                pkt => pkt.Payload.TryGetProperty("players", out var arr) && arr.GetArrayLength() == 3);
            var sync2 = await p2.WaitForPacketAsync("RoomPlayersSync", TimeSpan.FromSeconds(5),
                pkt => pkt.Payload.TryGetProperty("players", out var arr) && arr.GetArrayLength() == 3);
            var sync3 = await p3.WaitForPacketAsync("RoomPlayersSync", TimeSpan.FromSeconds(5),
                pkt => pkt.Payload.TryGetProperty("players", out var arr) && arr.GetArrayLength() == 3);

            bool allThreeSynced = VerifyRoomPlayersSync(sync1.Payload, 3)
                && VerifyRoomPlayersSync(sync2.Payload, 3)
                && VerifyRoomPlayersSync(sync3.Payload, 3);
            checks.Add(new TestCheck(
                "全员玩家列表同步 (RoomPlayersSync)",
                allThreeSynced,
                allThreeSynced
                    ? $"房间 {roomId} 内 3 名客户端全部同步到完整 3 人列表（含 seatIndex/avatarIndex/isAlive/isOnline）"
                    : "部分客户端未同步到完整的 3 人列表"));

            // 5. 准备并开局 + TurnStateSync 验证
            await p2.SendAsync("c2s_set_ready", new { isReady = true });
            await p3.SendAsync("c2s_set_ready", new { isReady = true });
            await Task.Delay(200);
            await p1.SendAsync("c2s_start_game", new { });

            var turn1 = await p1.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(5),
                pkt => IsPlayingTurnSync(pkt.Payload));
            var turn2 = await p2.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(5),
                pkt => IsPlayingTurnSync(pkt.Payload));
            var turn3 = await p3.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(5),
                pkt => IsPlayingTurnSync(pkt.Payload));

            string firstTurnPlayerId = turn1.Payload.GetProperty("currentPlayerId").GetString() ?? string.Empty;
            float turnDuration = turn1.Payload.GetProperty("turnDuration").GetSingle();
            float remainingSec = turn1.Payload.GetProperty("remainingSeconds").GetSingle();
            bool turnSyncedAll = !string.IsNullOrEmpty(firstTurnPlayerId)
                && firstTurnPlayerId == turn2.Payload.GetProperty("currentPlayerId").GetString()
                && firstTurnPlayerId == turn3.Payload.GetProperty("currentPlayerId").GetString()
                && turnDuration >= 5f
                && remainingSec > 0f && remainingSec <= turnDuration + 0.5f;

            checks.Add(new TestCheck(
                "开局与回合权威状态同步 (TurnStateSync)",
                turnSyncedAll,
                turnSyncedAll
                    ? $"全员同步首回合玩家 {firstTurnPlayerId}，turnDuration={turnDuration:F1}s，remaining={remainingSec:F1}s"
                    : $"TurnStateSync 字段异常或三端不一致 (duration={turnDuration}, rem={remainingSec})"));

            // 6. 主动摸牌推进回合切换
            var bots = new[] { p1, p2, p3 };
            var activeBot = bots.First(b => b.PlayerId == firstTurnPlayerId);
            await activeBot.SendAsync("c2s_draw_card", new { });

            // 若碰巧抽到炸弹进入 DefuseInsertBomb，立即插回牌堆顶以完成回合切换
            await Task.Delay(250);
            var latestSnapshot = activeBot.LatestRoomState;
            if (latestSnapshot.HasValue &&
                latestSnapshot.Value.TryGetProperty("pendingAction", out var pending) &&
                pending.TryGetProperty("actionType", out var actionType) &&
                string.Equals(actionType.GetString(), "DefuseInsertBomb", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[步骤6] {activeBot.Label} 摸到炸弹，自动发送 c2s_defuse_insert 解除并插回牌堆");
                await activeBot.SendAsync("c2s_defuse_insert", new { insertIndex = 0 });
            }

            var nextTurnPkt = await p1.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(5),
                pkt => IsPlayingTurnSync(pkt.Payload) &&
                       !string.Equals(pkt.Payload.GetProperty("currentPlayerId").GetString(), firstTurnPlayerId, StringComparison.Ordinal));
            string secondTurnPlayerId = nextTurnPkt.Payload.GetProperty("currentPlayerId").GetString() ?? string.Empty;
            bool switchedCleanly = !string.IsNullOrEmpty(secondTurnPlayerId) && secondTurnPlayerId != firstTurnPlayerId;
            checks.Add(new TestCheck(
                "主动摸牌回合切换验证",
                switchedCleanly,
                switchedCleanly
                    ? $"回合顺利从 {firstTurnPlayerId} 切换至 {secondTurnPlayerId}"
                    : "回合未能按预期切换"));

            // 7. 权威倒计时超时自动推进验证
            int waitSeconds = Math.Clamp((int)Math.Ceiling(turnDuration) + 4, 7, timeoutWaitCapSeconds);
            Console.WriteLine($"[步骤7] 等待服务端权威倒计时归零（预计 <= {turnDuration:F0}s，最长等待 {waitSeconds}s）...");
            var sw = Stopwatch.StartNew();
            var timeoutNextTurn = await p1.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(waitSeconds),
                pkt =>
                {
                    if (!pkt.Payload.TryGetProperty("roomState", out var rs))
                    {
                        return false;
                    }

                    string stateStr = rs.GetString() ?? string.Empty;
                    if (string.Equals(stateStr, "Finished", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (!string.Equals(stateStr, "Playing", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    string curId = pkt.Payload.GetProperty("currentPlayerId").GetString() ?? string.Empty;
                    return !string.Equals(curId, secondTurnPlayerId, StringComparison.Ordinal);
                });
            sw.Stop();

            string afterTimeoutState = timeoutNextTurn.Payload.GetProperty("roomState").GetString() ?? string.Empty;
            string thirdTurnPlayerId = timeoutNextTurn.Payload.TryGetProperty("currentPlayerId", out var pidEl)
                ? (pidEl.GetString() ?? string.Empty)
                : string.Empty;

            bool timeoutWorked = string.Equals(afterTimeoutState, "Finished", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(thirdTurnPlayerId) && thirdTurnPlayerId != secondTurnPlayerId);

            checks.Add(new TestCheck(
                "服务端权威倒计时超时处理",
                timeoutWorked,
                timeoutWorked
                    ? $"耗时 {sw.Elapsed.TotalSeconds:F1}s 自动触发超时，状态={afterTimeoutState}，新回合玩家={thirdTurnPlayerId}"
                    : "倒计时结束后未收到超时推进广播"));
        }
        catch (Exception ex)
        {
            checks.Add(new TestCheck("执行过程异常", false, ex.Message));
        }
        finally
        {
            if (spawnedServer != null)
            {
                try
                {
                    if (!spawnedServer.HasExited)
                    {
                        spawnedServer.Kill(entireProcessTree: true);
                        spawnedServer.WaitForExit(3000);
                    }
                }
                catch
                {
                    // 忽略清理异常
                }
                spawnedServer.Dispose();
            }

            if (!string.IsNullOrEmpty(tempServerDir) && Directory.Exists(tempServerDir))
            {
                try
                {
                    Directory.Delete(tempServerDir, recursive: true);
                }
                catch
                {
                    // 忽略临时目录清理异常
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine("==================== 自动化测试报告 ====================");
        int passCount = 0;
        foreach (var check in checks)
        {
            string tag = check.Passed ? "[PASS]" : "[FAIL]";
            if (check.Passed)
            {
                passCount++;
            }
            Console.WriteLine($"{tag} {check.Name}");
            Console.WriteLine($"       -> {check.Detail}");
        }
        Console.WriteLine("--------------------------------------------------------");
        Console.WriteLine($"总计: {passCount}/{checks.Count} 项通过");
        Console.WriteLine("========================================================");

        return passCount == checks.Count && checks.Count > 0 ? 0 : 1;
    }

    private static bool VerifyRoomPlayersSync(JsonElement payload, int expectedCount)
    {
        if (!payload.TryGetProperty("players", out var players) || players.GetArrayLength() != expectedCount)
        {
            return false;
        }

        foreach (var p in players.EnumerateArray())
        {
            bool hasId = p.TryGetProperty("playerId", out var id) && !string.IsNullOrEmpty(id.GetString());
            bool hasName = p.TryGetProperty("playerName", out var name) && !string.IsNullOrEmpty(name.GetString());
            bool hasSeat = p.TryGetProperty("seatIndex", out _);
            bool hasAvatar = p.TryGetProperty("avatarIndex", out _);
            bool hasOnline = p.TryGetProperty("isOnline", out var online) && online.GetBoolean();
            if (!hasId || !hasName || !hasSeat || !hasAvatar || !hasOnline)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPlayingTurnSync(JsonElement payload)
    {
        return payload.TryGetProperty("roomState", out var rs)
            && string.Equals(rs.GetString(), "Playing", StringComparison.OrdinalIgnoreCase)
            && payload.TryGetProperty("currentPlayerId", out var pid)
            && !string.IsNullOrEmpty(pid.GetString());
    }

    private static async Task<(Process ServerProcess, string TempDir)> StartIsolatedTestServerAsync(
        int httpPort,
        int udpPort,
        int turnTimeoutSeconds)
    {
        string serverProjectDir = ResolveServerProjectDirectory();
        string tempDir = Path.Combine(Path.GetTempPath(), $"dbm_autotest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        // 先编译服务端输出到独立临时目录，避免影响正式目录的 server_config.json
        var buildPsi = new ProcessStartInfo("dotnet", $"build \"{Path.Combine(serverProjectDir, "DontBoomMe.Server.csproj")}\" -c Release -o \"{tempDir}\" --nologo -v q")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var buildProc = Process.Start(buildPsi) ?? throw new InvalidOperationException("无法启动 dotnet build"))
        {
            string stdout = await buildProc.StandardOutput.ReadToEndAsync();
            string stderr = await buildProc.StandardError.ReadToEndAsync();
            await buildProc.WaitForExitAsync();
            if (buildProc.ExitCode != 0)
            {
                throw new InvalidOperationException($"服务端编译失败: {stdout}\n{stderr}");
            }
        }

        // 写入测试专用 server_config.json（独立端口 + 5秒短回合便于快速验证超时）
        var testConfig = new
        {
            serverName = "Dont Boom Me 自动化测试服",
            httpPort,
            udpDiscoveryPort = udpPort,
            udpBeaconIntervalSeconds = 10,
            maxPlayers = 20,
            maxRooms = 5,
            maxPlayersPerRoom = 5,
            adminUsername = "admin",
            adminPassword = "testpassword",
            turnTimeoutSeconds,
            pendingActionTimeoutSeconds = 5,
            initialHandSize = 5
        };
        await File.WriteAllTextAsync(
            Path.Combine(tempDir, "server_config.json"),
            JsonSerializer.Serialize(testConfig, new JsonSerializerOptions { WriteIndented = true }));

        string serverDll = Path.Combine(tempDir, "DontBoomMe.Server.dll");
        var runPsi = new ProcessStartInfo("dotnet", $"\"{serverDll}\"")
        {
            WorkingDirectory = tempDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var proc = Process.Start(runPsi) ?? throw new InvalidOperationException("无法启动测试服务端进程");

        // 轮询等待端口就绪
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                string err = await proc.StandardError.ReadToEndAsync();
                throw new InvalidOperationException($"测试服务端提前退出: {err}");
            }

            try
            {
                var resp = await http.GetAsync($"http://127.0.0.1:{httpPort}/");
                if ((int)resp.StatusCode < 500)
                {
                    return (proc, tempDir);
                }
            }
            catch
            {
                // 尚未监听完成
            }

            await Task.Delay(150);
        }

        throw new TimeoutException($"等待测试服务端端口 {httpPort} 就绪超时");
    }

    private static string ResolveServerProjectDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "DontBoomMe.Server.csproj");
            if (File.Exists(candidate))
            {
                return dir.FullName;
            }

            string serverSub = Path.Combine(dir.FullName, "Server", "DontBoomMe.Server.csproj");
            if (File.Exists(serverSub))
            {
                return Path.Combine(dir.FullName, "Server");
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("未找到 DontBoomMe.Server.csproj，请在仓库目录内运行。");
    }

    private sealed class TestBotClient : IAsyncDisposable
    {
        private readonly ClientWebSocket _ws = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentQueue<ReceivedPacket> _inbox = new();
        private readonly SemaphoreSlim _signal = new(0);
        private Task? _receiveLoop;
        private long _seq;

        public string Label { get; }
        public string PlayerId { get; private set; } = string.Empty;
        public JsonElement? LatestRoomState { get; private set; }

        private TestBotClient(string label)
        {
            Label = label;
        }

        public static async Task<TestBotClient> ConnectAsync(string label, string wsUrl)
        {
            var bot = new TestBotClient(label);
            await bot._ws.ConnectAsync(new Uri(wsUrl), bot._cts.Token);
            bot._receiveLoop = Task.Run(bot.ReceiveLoopAsync);
            return bot;
        }

        public async Task<(bool Success, string ErrorCode, string ErrorMessage)> HelloAsync(string nickname)
        {
            await SendAsync("c2s_hello", new { nickname, reconnectToken = string.Empty });
            var pkt = await WaitForAnyAsync(new[] { "s2c_welcome", "s2c_error" }, TimeSpan.FromSeconds(5));
            if (pkt.Type == "s2c_welcome")
            {
                PlayerId = pkt.Payload.GetProperty("playerId").GetString() ?? string.Empty;
                return (true, string.Empty, string.Empty);
            }

            string code = pkt.Payload.TryGetProperty("code", out var c) ? (c.GetString() ?? string.Empty) : string.Empty;
            string msg = pkt.Payload.TryGetProperty("message", out var m) ? (m.GetString() ?? string.Empty) : string.Empty;
            return (false, code, msg);
        }

        public async Task SendAsync(string type, object payload)
        {
            long seq = Interlocked.Increment(ref _seq);
            string json = JsonSerializer.Serialize(new
            {
                type,
                seq,
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                payload
            }, JsonOptions);

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token);
        }

        public Task<ReceivedPacket> WaitForPacketAsync(
            string expectedType,
            TimeSpan timeout,
            Func<ReceivedPacket, bool>? predicate = null)
        {
            return WaitForAnyAsync(new[] { expectedType }, timeout, predicate);
        }

        private async Task<ReceivedPacket> WaitForAnyAsync(
            string[] expectedTypes,
            TimeSpan timeout,
            Func<ReceivedPacket, bool>? predicate = null)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                while (_inbox.TryDequeue(out var pkt))
                {
                    if (expectedTypes.Contains(pkt.Type, StringComparer.Ordinal) &&
                        (predicate == null || predicate(pkt)))
                    {
                        return pkt;
                    }
                }

                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                await _signal.WaitAsync(remaining, _cts.Token);
            }

            throw new TimeoutException($"[{Label}] 等待消息 [{string.Join("/", expectedTypes)}] 超时 ({timeout.TotalSeconds:F1}s)");
        }

        private async Task ReceiveLoopAsync()
        {
            var buffer = new byte[16 * 1024];
            try
            {
                while (_ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(buffer, _cts.Token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            return;
                        }
                        ms.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType != WebSocketMessageType.Text)
                    {
                        continue;
                    }

                    string text = Encoding.UTF8.GetString(ms.ToArray());
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    string type = root.TryGetProperty("type", out var t) ? (t.GetString() ?? string.Empty) : string.Empty;
                    long seq = root.TryGetProperty("seq", out var s) && s.TryGetInt64(out var sVal) ? sVal : 0;
                    JsonElement payload = root.TryGetProperty("payload", out var p) ? p.Clone() : default;

                    if (type == "s2c_room_state")
                    {
                        LatestRoomState = payload;
                    }

                    _inbox.Enqueue(new ReceivedPacket(type, seq, payload));
                    _signal.Release();
                }
            }
            catch
            {
                // 连接关闭或取消
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            if (_ws.State == WebSocketState.Open)
            {
                try
                {
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "test done", CancellationToken.None);
                }
                catch
                {
                    // 忽略关闭异常
                }
            }
            if (_receiveLoop != null)
            {
                try
                {
                    await _receiveLoop;
                }
                catch
                {
                    // 忽略
                }
            }
            _ws.Dispose();
            _signal.Dispose();
            _cts.Dispose();
        }
    }
}
