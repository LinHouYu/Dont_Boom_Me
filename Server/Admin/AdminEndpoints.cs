using DontBoomMe.Server.Config;
using DontBoomMe.Server.Game;
using DontBoomMe.Server.Logging;

namespace DontBoomMe.Server.Admin;

public sealed record AdminLoginRequest(string Username, string Password);

public static class AdminEndpoints
{
    public static void MapAdminApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin");

        group.MapPost("/login", (AdminLoginRequest req, AdminAuthService auth, BattleLogHub logHub) =>
        {
            var token = auth.TryLogin(req.Username ?? "", req.Password ?? "");
            if (token is null)
            {
                return Results.Unauthorized();
            }

            logHub.Info("Admin", $"管理员 {req.Username} 已登录 Web GUI");
            return Results.Ok(new { token });
        });

        group.MapGet("/overview", (HttpRequest req, AdminAuthService auth, RoomManager roomManager) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            return Results.Ok(roomManager.GetAdminOverview());
        });

        group.MapGet("/logs", (HttpRequest req, long? afterId, AdminAuthService auth, BattleLogHub logHub) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            var entries = logHub.GetSince(afterId ?? 0);
            return Results.Ok(new { entries });
        });

        group.MapGet("/config", (HttpRequest req, AdminAuthService auth, ServerConfigService configService) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            return Results.Ok(new
            {
                configPath = configService.ConfigFilePath,
                config = configService.Current
            });
        });

        group.MapPut("/config", (HttpRequest req, ServerConfig newConfig, AdminAuthService auth, ServerConfigService configService, BattleLogHub logHub) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            var saved = configService.UpdateAndSave(newConfig);
            logHub.Info("Config", $"Web GUI 已更新并热重载 server_config.json（牌库总数：{saved.GetTotalCardCount()} 张）");
            return Results.Ok(new
            {
                message = "配置已保存并热重载生效（监听端口变更需重启服务端）",
                totalCards = saved.GetTotalCardCount(),
                config = saved
            });
        });

        group.MapPost("/config/reload", (HttpRequest req, AdminAuthService auth, ServerConfigService configService, BattleLogHub logHub) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            var reloaded = configService.ReloadFromDisk();
            logHub.Info("Config", $"已从磁盘热重载 server_config.json（牌库总数：{reloaded.GetTotalCardCount()} 张）");
            return Results.Ok(new { config = reloaded });
        });

        group.MapPost("/kick/{playerId}", async (HttpRequest req, string playerId, AdminAuthService auth, RoomManager roomManager) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            var ok = await roomManager.KickPlayerAsync(playerId, "管理员强制移出服务器");
            return ok ? Results.Ok(new { success = true }) : Results.NotFound(new { message = "玩家不存在" });
        });

        group.MapPost("/rooms/{roomId}/disband", async (HttpRequest req, string roomId, AdminAuthService auth, RoomManager roomManager) =>
        {
            if (!auth.IsAuthorized(req)) return Results.Unauthorized();
            var ok = await roomManager.DisbandRoomAsync(roomId, "管理员解散了房间");
            return ok ? Results.Ok(new { success = true }) : Results.NotFound(new { message = "房间不存在" });
        });
    }
}
