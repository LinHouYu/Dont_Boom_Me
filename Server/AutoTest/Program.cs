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

        var checks = new List<TestCheck>();
        var observedCardTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Console.WriteLine("=====================================================================");
        Console.WriteLine("  Dont Boom Me 全链路自动化联机自检 (1真人+4机器人 / 14张牌 / 死斗)");
        Console.WriteLine("=====================================================================");

        // ==================== Suite A + B: 标准 56 张牌 5 人局 + 超时验证 ====================
        Process? serverA = null;
        string? tempDirA = null;
        try
        {
            var defaultDeck = new Dictionary<string, int>
            {
                ["Bomb"] = 4, ["Defuse"] = 6, ["Prophecy"] = 4, ["SeeFuture"] = 5,
                ["Skip"] = 7, ["Reverse"] = 5, ["PassTheBuck"] = 5, ["PassTheBuckX2"] = 3,
                ["Shuffle"] = 4, ["DrawBottom"] = 4, ["Demand"] = 4, ["Swap"] = 3,
                ["Revive"] = 1, ["Greed"] = 1
            };

            (serverA, tempDirA) = await StartIsolatedTestServerAsync(
                httpPort: 5088, udpPort: 5089,
                turnTimeoutSeconds: 5,
                maxPlayersPerRoom: 5,
                initialHandSize: 5,
                botThinkMinMs: 120, botThinkMaxMs: 220,
                deckCounts: defaultDeck);

            string wsUrlA = "ws://127.0.0.1:5088/ws";
            Console.WriteLine($"[Suite A] 已启动标准 56 张牌权威服务端: {wsUrlA}");

            await using var human = await TestClient.ConnectAsync("真人玩家", wsUrlA);
            var helloRes = await human.HelloAsync("房主小明");
            if (!helloRes.Success)
            {
                throw new InvalidOperationException($"房主小明握手失败: {helloRes.ErrorCode} {helloRes.ErrorMessage}");
            }

            // 1. 重名拦截校验
            await using var dup = await TestClient.ConnectAsync("重名探测", wsUrlA);
            var dupRes = await dup.HelloAsync("房主小明");
            bool dupBlocked = !dupRes.Success && string.Equals(dupRes.ErrorCode, "NICKNAME_TAKEN", StringComparison.OrdinalIgnoreCase);
            checks.Add(new TestCheck("重名拦截校验", dupBlocked,
                dupBlocked ? $"已正确拦截重名 ({dupRes.ErrorCode}: {dupRes.ErrorMessage})" : $"拦截失败 ({dupRes.ErrorCode})"));

            // 2. 1 人建房直接开局 -> 验证自动补齐 4 名 (bot) 机器人
            await human.SendAsync("c2s_create_room", new { roomName = "5人全链路自检房" });
            await human.WaitForPacketAsync("s2c_room_state", TimeSpan.FromSeconds(5));
            await human.SendAsync("c2s_start_game", new { });

            var playersSync = await human.WaitForPacketAsync("RoomPlayersSync", TimeSpan.FromSeconds(5),
                p => p.Payload.TryGetProperty("players", out var arr) && arr.GetArrayLength() == 5);
            var playersArr = playersSync.Payload.GetProperty("players");
            int botCount = 0;
            var distinctNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var botNames = new List<string>();
            foreach (var p in playersArr.EnumerateArray())
            {
                string name = p.GetProperty("playerName").GetString() ?? "";
                bool isBot = p.TryGetProperty("isBot", out var bProp) && bProp.GetBoolean();
                distinctNames.Add(name);
                if (isBot && name.EndsWith("(bot)", StringComparison.OrdinalIgnoreCase))
                {
                    botCount++;
                    botNames.Add(name);
                }
            }

            bool botsOk = botCount == 4 && distinctNames.Count == 5;
            checks.Add(new TestCheck("1真人开局自动补齐4名(bot)与5人同步", botsOk,
                botsOk ? $"成功补齐 4 名机器人：{string.Join("、", botNames)}" : $"botCount={botCount}, distinctNames={distinctNames.Count}"));

            var firstTurnSync = await human.WaitForPacketAsync("TurnStateSync", TimeSpan.FromSeconds(5),
                p => p.Payload.TryGetProperty("roomState", out var rs) && rs.GetString() == "Playing");
            bool turnSyncOk = !string.IsNullOrEmpty(firstTurnSync.Payload.GetProperty("currentPlayerId").GetString())
                && firstTurnSync.Payload.GetProperty("turnDuration").GetSingle() >= 5f;
            checks.Add(new TestCheck("权威回合与引线倒计时同步 (TurnStateSync)", turnSyncOk,
                $"首回合={firstTurnSync.Payload.GetProperty("currentPlayerName").GetString()}, duration={firstTurnSync.Payload.GetProperty("turnDuration").GetSingle():F1}s"));

            // 3. 完整打完一整局 5 人对局（记录概率变化、事件与胜负结算）
            var probSamples = new HashSet<string>();
            bool sawSeeFuture = false;
            bool sawProphecyReorder = false;
            bool sawTargetedPass = false;
            bool sawGameOver = false;
            string winnerName = "";

            var matchDeadline = DateTime.UtcNow.AddSeconds(75);
            var nextProgressLog = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < matchDeadline)
            {
                while (human.TryDequeuePacket(out var pkt))
                {
                    if (pkt.Type == "s2c_see_future")
                    {
                        sawSeeFuture = true;
                    }
                    else if (pkt.Type == "s2c_error")
                    {
                        Console.WriteLine($"[Suite A][ERR] {pkt.Payload}");
                    }
                    else if (pkt.Type == "s2c_game_event")
                    {
                        string ct = pkt.Payload.TryGetProperty("cardType", out var ctEl) ? (ctEl.GetString() ?? "") : "";
                        if (!string.IsNullOrEmpty(ct)) observedCardTypes.Add(ct);
                        string evType = pkt.Payload.TryGetProperty("eventType", out var etEl) ? (etEl.GetString() ?? "") : "";
                        string targetId = pkt.Payload.TryGetProperty("targetPlayerId", out var tgEl) ? (tgEl.GetString() ?? "") : "";
                        if (evType == "CardPlayed" && (ct == "PassTheBuck" || ct == "PassTheBuckX2") && !string.IsNullOrEmpty(targetId))
                        {
                            sawTargetedPass = true;
                        }
                        if (evType == "CardPlayed" && ct == "Prophecy")
                        {
                            sawProphecyReorder = true;
                        }
                    }
                    else if (pkt.Type == "GameOver")
                    {
                        sawGameOver = true;
                        winnerName = pkt.Payload.TryGetProperty("winnerName", out var w) ? (w.GetString() ?? "") : "";
                    }
                }

                if (sawGameOver) break;

                if (human.LatestRoomState is { } snap)
                {
                    string state = snap.GetProperty("state").GetString() ?? "";
                    if (state == "Finished")
                    {
                        await Task.Delay(150);
                        continue;
                    }

                    int deckCount = snap.GetProperty("deckCount").GetInt32();
                    int remBombs = snap.GetProperty("remainingBombs").GetInt32();
                    if (deckCount > 0)
                    {
                        probSamples.Add($"{remBombs}/{deckCount}");
                    }

                    foreach (var hc in snap.GetProperty("myHand").EnumerateArray())
                    {
                        string ct = hc.GetProperty("cardType").GetString() ?? "";
                        if (!string.IsNullOrEmpty(ct)) observedCardTypes.Add(ct);
                    }

                    var pending = snap.GetProperty("pendingAction");
                    string pendingType = pending.GetProperty("actionType").GetString() ?? "None";
                    string pendingActor = pending.GetProperty("actorPlayerId").GetString() ?? "";

                    if (pendingType != "None" && pendingActor == human.PlayerId)
                    {
                        if (pendingType == "DefuseInsertBomb")
                        {
                            observedCardTypes.Add("Defuse");
                            await human.SendAsync("c2s_defuse_insert", new { insertIndex = 0 });
                            await Task.Delay(120);
                        }
                        else if (pendingType == "ProphecyReorder")
                        {
                            var ids = new List<string>();
                            foreach (var pc in pending.GetProperty("previewCards").EnumerateArray())
                            {
                                ids.Add(pc.GetProperty("instanceId").GetString() ?? "");
                            }
                            ids.Reverse();
                            await human.SendAsync("c2s_prophecy_reorder", new { orderedCardInstanceIds = ids });
                            sawProphecyReorder = true;
                            await Task.Delay(120);
                        }
                        else if (pendingType == "DemandGiveCard")
                        {
                            var hand = snap.GetProperty("myHand");
                            if (hand.GetArrayLength() > 0)
                            {
                                string giveId = hand[0].GetProperty("instanceId").GetString() ?? "";
                                await human.SendAsync("c2s_demand_give", new { cardInstanceId = giveId });
                                await Task.Delay(120);
                            }
                        }
                    }
                    else if (pendingType == "None" && snap.GetProperty("currentTurnPlayerId").GetString() == human.PlayerId)
                    {
                        bool isDeathmatch = snap.GetProperty("isDeathmatch").GetBoolean();
                        await PlayHumanAutoTurnAsync(human, snap, isDeathmatch);
                        await Task.Delay(140);
                    }
                }

                if (DateTime.UtcNow >= nextProgressLog && human.LatestRoomState is { } dbg)
                {
                    nextProgressLog = DateTime.UtcNow.AddSeconds(3);
                    Console.WriteLine($"[Suite A][进度] state={dbg.GetProperty("state").GetString()} deck={dbg.GetProperty("deckCount").GetInt32()} bombs={dbg.GetProperty("remainingBombs").GetInt32()} alive={dbg.GetProperty("alivePlayerCount").GetInt32()} turn={dbg.GetProperty("currentTurnPlayerId").GetString()} pending={dbg.GetProperty("pendingAction").GetProperty("actionType").GetString()}");
                }

                await Task.Delay(80);
            }

            Console.WriteLine($"[Suite A] 结束循环: sawGameOver={sawGameOver}, winner={winnerName}, wsOpen={human.IsOpen}");

            checks.Add(new TestCheck("5人完整对局打完并产生唯一胜者 (GameOver)", sawGameOver && !string.IsNullOrEmpty(winnerName),
                sawGameOver ? $"对局顺利完结！胜者：{winnerName}" : "75s 内未收到 GameOver"));

            checks.Add(new TestCheck("炸弹概率随牌堆消耗动态变化", probSamples.Count >= 3,
                $"捕获到 {probSamples.Count} 组不同的 (剩余炸弹/剩余牌数) 样本: {string.Join(", ", probSamples.Take(6))}"));

            // 4. 回合超时权威验证（新开一局并故意挂机等待超时）
            await human.SendAsync("c2s_leave_room", new { });
            await Task.Delay(150);
            await human.SendAsync("c2s_create_room", new { roomName = "超时验证房" });
            await human.WaitForPacketAsync("s2c_room_state", TimeSpan.FromSeconds(5));
            await human.SendAsync("c2s_start_game", new { });

            bool sawTimeout = false;
            var timeoutDeadline = DateTime.UtcNow.AddSeconds(25);
            while (DateTime.UtcNow < timeoutDeadline && !sawTimeout)
            {
                while (human.TryDequeuePacket(out var pkt))
                {
                    if (pkt.Type == "s2c_game_event" &&
                        pkt.Payload.TryGetProperty("eventType", out var et) &&
                        et.GetString() == "TurnTimeout")
                    {
                        sawTimeout = true;
                    }
                }
                // 真人故意不操作，等轮到真人后 5 秒超时
                await Task.Delay(120);
            }
            checks.Add(new TestCheck("服务端权威回合超时自动处理 (TurnTimeout)", sawTimeout,
                sawTimeout ? "真人挂机超过 5s 后服务端准确触发 TurnTimeout 并自动推进回合" : "未在规定时间内触发 TurnTimeout"));

            Console.WriteLine($"[Suite A] 完成。期间观察到 透视={sawSeeFuture}, 预言重排={sawProphecyReorder}, 指定甩锅={sawTargetedPass}");
        }
        finally
        {
            StopProcessSafely(serverA, tempDirA);
        }

        // ==================== Suite C: 14张牌定向全覆盖 + 复活移雷 + 0雷残局死斗 ====================
        Process? serverC = null;
        string? tempDirC = null;
        try
        {
            // 定向牌库：1 炸弹 + 0 拆除 + 6 复活 + 8 过回合牌，initialHandSize=7（2人共发完全部14张非炸弹牌，确保双方均手握复活+过回合牌，牌堆唯一1张就是炸弹！）
            var deathmatchDeck = new Dictionary<string, int>
            {
                ["Bomb"] = 1,
                ["Defuse"] = 0,
                ["Revive"] = 6,
                ["Prophecy"] = 0,
                ["SeeFuture"] = 0,
                ["Skip"] = 4,
                ["Reverse"] = 2,
                ["PassTheBuck"] = 1,
                ["PassTheBuckX2"] = 1,
                ["Shuffle"] = 0,
                ["DrawBottom"] = 0,
                ["Demand"] = 0,
                ["Swap"] = 0,
                ["Greed"] = 0
            };

            (serverC, tempDirC) = await StartIsolatedTestServerAsync(
                httpPort: 5090, udpPort: 5091,
                turnTimeoutSeconds: 6,
                maxPlayersPerRoom: 2,
                initialHandSize: 7,
                botThinkMinMs: 120, botThinkMaxMs: 180,
                deckCounts: deathmatchDeck);

            string wsUrlC = "ws://127.0.0.1:5090/ws";
            Console.WriteLine($"[Suite C] 已启动定向 14 牌 & 残局死斗测试服: {wsUrlC}");

            await using var tester = await TestClient.ConnectAsync("死斗测试员", wsUrlC);
            await tester.HelloAsync("死斗测试员");
            await tester.SendAsync("c2s_create_room", new { roomName = "死斗与复活验证房" });
            await tester.WaitForPacketAsync("s2c_room_state", TimeSpan.FromSeconds(5));
            await tester.SendAsync("c2s_start_game", new { });

            bool sawRevive = false;
            bool sawDeathmatch = false;
            bool sawDeathmatchNoDrawBlocked = false;
            bool sawDeathmatchGameOver = false;
            bool triedDrawInDeathmatch = false;

            var deadlineC = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < deadlineC && !sawDeathmatchGameOver)
            {
                while (tester.TryDequeuePacket(out var pkt))
                {
                    if (pkt.Type == "s2c_game_event")
                    {
                        string evType = pkt.Payload.TryGetProperty("eventType", out var et) ? (et.GetString() ?? "") : "";
                        string ct = pkt.Payload.TryGetProperty("cardType", out var c) ? (c.GetString() ?? "") : "";
                        if (!string.IsNullOrEmpty(ct)) observedCardTypes.Add(ct);
                        if (evType == "BombRevived") sawRevive = true;
                        if (evType == "DeathmatchStarted") sawDeathmatch = true;
                    }
                    else if (pkt.Type == "s2c_error")
                    {
                        string code = pkt.Payload.TryGetProperty("code", out var cd) ? (cd.GetString() ?? "") : "";
                        if (code == "DEATHMATCH_NO_DRAW") sawDeathmatchNoDrawBlocked = true;
                    }
                    else if (pkt.Type == "GameOver")
                    {
                        sawDeathmatchGameOver = true;
                    }
                }

                if (sawDeathmatchGameOver) break;

                if (tester.LatestRoomState is { } snap)
                {
                    foreach (var hc in snap.GetProperty("myHand").EnumerateArray())
                    {
                        string ct = hc.GetProperty("cardType").GetString() ?? "";
                        if (!string.IsNullOrEmpty(ct)) observedCardTypes.Add(ct);
                    }

                    if (snap.GetProperty("isDeathmatch").GetBoolean())
                    {
                        sawDeathmatch = true;
                    }

                    var pending = snap.GetProperty("pendingAction");
                    string pType = pending.GetProperty("actionType").GetString() ?? "None";
                    string pActor = pending.GetProperty("actorPlayerId").GetString() ?? "";

                    if (pType == "ProphecyReorder" && pActor == tester.PlayerId)
                    {
                        var ids = new List<string>();
                        foreach (var pc in pending.GetProperty("previewCards").EnumerateArray())
                            ids.Add(pc.GetProperty("instanceId").GetString() ?? "");
                        await tester.SendAsync("c2s_prophecy_reorder", new { orderedCardInstanceIds = ids });
                        await Task.Delay(120);
                    }
                    else if (pType == "DemandGiveCard" && pActor == tester.PlayerId)
                    {
                        var hand = snap.GetProperty("myHand");
                        if (hand.GetArrayLength() > 0)
                        {
                            await tester.SendAsync("c2s_demand_give", new { cardInstanceId = hand[0].GetProperty("instanceId").GetString() ?? "" });
                            await Task.Delay(120);
                        }
                    }
                    else if (pType == "None" && snap.GetProperty("currentTurnPlayerId").GetString() == tester.PlayerId)
                    {
                        bool dm = snap.GetProperty("isDeathmatch").GetBoolean();
                        if (dm && !triedDrawInDeathmatch)
                        {
                            triedDrawInDeathmatch = true;
                            await tester.SendAsync("c2s_draw_card", new { });
                            await Task.Delay(150);
                        }

                        // 在非死斗期优先快速摸牌触发炸弹+复活；进入死斗后打过回合牌直至决出胜负
                        if (!dm)
                        {
                            await tester.SendAsync("c2s_draw_card", new { });
                        }
                        else
                        {
                            await PlayHumanAutoTurnAsync(tester, snap, isDeathmatch: true);
                        }
                        await Task.Delay(140);
                    }
                }

                await Task.Delay(80);
            }

            checks.Add(new TestCheck("【复活】触发并永久移出炸弹 -> 自动进入残局死斗", sawRevive && sawDeathmatch,
                $"sawRevive={sawRevive}, sawDeathmatch={sawDeathmatch}"));
            checks.Add(new TestCheck("残局死斗禁止摸牌拦截 & 决出唯一胜者", sawDeathmatchGameOver && (!triedDrawInDeathmatch || sawDeathmatchNoDrawBlocked),
                $"noDrawBlocked={sawDeathmatchNoDrawBlocked}, gameOver={sawDeathmatchGameOver}"));
        }
        finally
        {
            StopProcessSafely(serverC, tempDirC);
        }

        string[] all14 =
        {
            "Bomb", "Defuse", "Prophecy", "SeeFuture", "Skip", "Reverse",
            "PassTheBuck", "PassTheBuckX2", "Shuffle", "DrawBottom", "Demand", "Swap", "Revive", "Greed"
        };
        var missing = all14.Where(c => !observedCardTypes.Contains(c)).ToList();
        checks.Add(new TestCheck("14 张卡牌类型全覆盖校验", missing.Count == 0,
            missing.Count == 0
                ? $"全部 14 种卡牌均已覆盖：{string.Join(", ", all14)}"
                : $"缺失未观测卡牌 ({missing.Count})：{string.Join(", ", missing)}"));

        // 输出最终测试报告
        Console.WriteLine();
        Console.WriteLine("======================== 自动化测试报告 ========================");
        int passed = 0;
        foreach (var c in checks)
        {
            string tag = c.Passed ? "[PASS]" : "[FAIL]";
            if (c.Passed) passed++;
            Console.WriteLine($"{tag} {c.Name}");
            Console.WriteLine($"       -> {c.Detail}");
        }
        Console.WriteLine("================================================================");
        Console.WriteLine($"总计: {passed}/{checks.Count} 项通过");

        return passed == checks.Count ? 0 : 1;
    }

    private static async Task PlayHumanAutoTurnAsync(TestClient human, JsonElement snap, bool isDeathmatch)
    {
        var hand = snap.GetProperty("myHand");
        var aliveOpponents = new List<(string Id, int HandCount)>();
        foreach (var p in snap.GetProperty("players").EnumerateArray())
        {
            string id = p.GetProperty("playerId").GetString() ?? "";
            bool alive = p.GetProperty("isAlive").GetBoolean();
            bool spec = p.GetProperty("isSpectator").GetBoolean();
            int hc = p.GetProperty("handCount").GetInt32();
            if (alive && !spec && id != human.PlayerId)
            {
                aliveOpponents.Add((id, hc));
            }
        }

        if (isDeathmatch)
        {
            foreach (var c in hand.EnumerateArray())
            {
                string ct = c.GetProperty("cardType").GetString() ?? "";
                if (ct is "Skip" or "Reverse" or "PassTheBuck" or "PassTheBuckX2")
                {
                    string target = (ct is "PassTheBuck" or "PassTheBuckX2") && aliveOpponents.Count > 0
                        ? aliveOpponents[0].Id
                        : "";
                    await human.SendAsync("c2s_play_card", new { cardInstanceId = c.GetProperty("instanceId").GetString(), targetPlayerId = target });
                    return;
                }
            }
            // 无过回合牌可出，等待超时判负
            await Task.Delay(300);
            return;
        }

        // 优先主动打出各类功能牌以充分覆盖 14 张牌协议
        string[] preferredOrder =
        {
            "Greed", "Prophecy", "SeeFuture", "PassTheBuckX2", "PassTheBuck",
            "Demand", "Swap", "DrawBottom", "Reverse", "Skip", "Shuffle"
        };

        int deckCount = snap.GetProperty("deckCount").GetInt32();
        foreach (string pref in preferredOrder)
        {
            foreach (var c in hand.EnumerateArray())
            {
                string ct = c.GetProperty("cardType").GetString() ?? "";
                if (ct != pref) continue;
                if (ct == "Demand" && !aliveOpponents.Any(o => o.HandCount > 0)) continue;
                if (ct is "Swap" or "PassTheBuck" or "PassTheBuckX2" && aliveOpponents.Count == 0) continue;
                if (ct is "Prophecy" or "SeeFuture" or "DrawBottom" or "Greed" && deckCount == 0) continue;

                string target = ct switch
                {
                    "Demand" => aliveOpponents.First(o => o.HandCount > 0).Id,
                    "Swap" or "PassTheBuck" or "PassTheBuckX2" => aliveOpponents[0].Id,
                    _ => ""
                };

                await human.SendAsync("c2s_play_card", new { cardInstanceId = c.GetProperty("instanceId").GetString(), targetPlayerId = target });
                return;
            }
        }

        await human.SendAsync("c2s_draw_card", new { });
    }

    private static async Task<(Process ServerProcess, string TempDir)> StartIsolatedTestServerAsync(
        int httpPort,
        int udpPort,
        int turnTimeoutSeconds,
        int maxPlayersPerRoom,
        int initialHandSize,
        int botThinkMinMs,
        int botThinkMaxMs,
        Dictionary<string, int> deckCounts)
    {
        string serverProjectDir = ResolveServerProjectDirectory();
        string tempDir = Path.Combine(Path.GetTempPath(), $"dbm_autotest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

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

        var testConfig = new
        {
            serverName = "Dont Boom Me 全自动测试服",
            httpPort,
            udpDiscoveryPort = udpPort,
            udpBeaconIntervalSeconds = 10,
            maxPlayers = 20,
            maxRooms = 5,
            maxPlayersPerRoom,
            adminUsername = "admin",
            adminPassword = "testpassword",
            turnTimeoutSeconds,
            pendingActionTimeoutSeconds = 5,
            initialHandSize,
            autoFillBots = true,
            botThinkDelayMinMs = botThinkMinMs,
            botThinkDelayMaxMs = botThinkMaxMs,
            seeFutureLookCount = 3,
            seeFutureFromBottom = false,
            deckCounts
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
        // 异步排空子进程标准输出与错误流，防止 Windows 4KB 管道缓冲区写满导致服务端 Console.WriteLine 阻塞
        proc.OutputDataReceived += (_, _) => { };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine($"[ServerErr] {e.Data}"); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(500) };
        var startDeadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < startDeadline)
        {
            if (proc.HasExited)
            {
                string err = await proc.StandardError.ReadToEndAsync();
                throw new InvalidOperationException($"服务端意外退出: {err}");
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
                // 等待端口就绪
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
            if (File.Exists(candidate)) return dir.FullName;
            string sub = Path.Combine(dir.FullName, "Server", "DontBoomMe.Server.csproj");
            if (File.Exists(sub)) return Path.Combine(dir.FullName, "Server");
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("未找到 Server/DontBoomMe.Server.csproj");
    }

    private static void StopProcessSafely(Process? proc, string? tempDir)
    {
        if (proc != null)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            proc.Dispose();
        }
        if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir))
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class TestClient : IAsyncDisposable
    {
        private readonly ClientWebSocket _ws = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentQueue<ReceivedPacket> _inbox = new();
        private readonly SemaphoreSlim _signal = new(0);
        private long _seq;
        private Task? _receiveLoop;

        public string Label { get; }
        public string PlayerId { get; private set; } = string.Empty;
        public JsonElement? LatestRoomState { get; private set; }
        public bool IsOpen => _ws.State == WebSocketState.Open;

        private TestClient(string label) => Label = label;

        public static async Task<TestClient> ConnectAsync(string label, string wsUrl)
        {
            var client = new TestClient(label);
            await client._ws.ConnectAsync(new Uri(wsUrl), client._cts.Token);
            client._receiveLoop = Task.Run(client.ReceiveLoopAsync);
            return client;
        }

        public bool TryDequeuePacket(out ReceivedPacket pkt) => _inbox.TryDequeue(out pkt!);

        public async Task<(bool Success, string ErrorCode, string ErrorMessage)> HelloAsync(string nickname)
        {
            await SendAsync("c2s_hello", new { nickname, reconnectToken = string.Empty });
            var pkt = await WaitForAnyAsync(new[] { "s2c_welcome", "s2c_error" }, TimeSpan.FromSeconds(5));
            if (pkt.Type == "s2c_welcome")
            {
                PlayerId = pkt.Payload.GetProperty("playerId").GetString() ?? string.Empty;
                return (true, string.Empty, string.Empty);
            }
            string code = pkt.Payload.TryGetProperty("code", out var c) ? (c.GetString() ?? "") : "";
            string msg = pkt.Payload.TryGetProperty("message", out var m) ? (m.GetString() ?? "") : "";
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

            await _ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, _cts.Token);
        }

        public Task<ReceivedPacket> WaitForPacketAsync(string expectedType, TimeSpan timeout, Func<ReceivedPacket, bool>? predicate = null)
            => WaitForAnyAsync(new[] { expectedType }, timeout, predicate);

        private async Task<ReceivedPacket> WaitForAnyAsync(string[] expectedTypes, TimeSpan timeout, Func<ReceivedPacket, bool>? predicate = null)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                while (_inbox.TryDequeue(out var pkt))
                {
                    if (expectedTypes.Contains(pkt.Type, StringComparer.Ordinal) && (predicate == null || predicate(pkt)))
                    {
                        return pkt;
                    }
                }
                var rem = deadline - DateTime.UtcNow;
                if (rem <= TimeSpan.Zero) break;
                await _signal.WaitAsync(rem, _cts.Token);
            }
            throw new TimeoutException($"[{Label}] 等待 [{string.Join("/", expectedTypes)}] 超时");
        }

        private async Task ReceiveLoopAsync()
        {
            var buffer = new byte[16 * 1024];
            try
            {
                while (_ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await _ws.ReceiveAsync(buffer, _cts.Token);
                        if (res.MessageType == WebSocketMessageType.Close) return;
                        ms.Write(buffer, 0, res.Count);
                    } while (!res.EndOfMessage);

                    if (res.MessageType != WebSocketMessageType.Text) continue;

                    using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
                    var root = doc.RootElement;
                    string type = root.TryGetProperty("type", out var t) ? (t.GetString() ?? "") : "";
                    long seq = root.TryGetProperty("seq", out var s) && s.TryGetInt64(out var sVal) ? sVal : 0;
                    JsonElement payload = root.TryGetProperty("payload", out var p) ? p.Clone() : default;

                    if (type == "s2c_room_state") LatestRoomState = payload;

                    _inbox.Enqueue(new ReceivedPacket(type, seq, payload));
                    _signal.Release();
                }
            }
            catch { }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            if (_ws.State == WebSocketState.Open)
            {
                try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None); } catch { }
            }
            if (_receiveLoop != null)
            {
                try { await _receiveLoop; } catch { }
            }
            _ws.Dispose();
            _signal.Dispose();
            _cts.Dispose();
        }
    }
}
