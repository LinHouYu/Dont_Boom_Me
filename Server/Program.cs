using System.Net.WebSockets;
using System.Text;
using DontBoomMe.Server.Admin;
using DontBoomMe.Server.Config;
using DontBoomMe.Server.Game;
using DontBoomMe.Server.Logging;
using DontBoomMe.Server.Network;
using Microsoft.Extensions.FileProviders;

// 配置文件默认生成并读取于可执行文件同级目录（跨平台安全路径拼接）
var configService = new ServerConfigService(AppContext.BaseDirectory);
var initialConfig = configService.Current;

var builder = WebApplication.CreateBuilder(args);

// 强制监听 0.0.0.0，确保同一局域网下的安卓/PC 设备均可连接
builder.WebHost.UseUrls($"http://0.0.0.0:{initialConfig.HttpPort}");
builder.Logging.ClearProviders();

builder.Services.AddSingleton(configService);
builder.Services.AddSingleton<BattleLogHub>();
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddSingleton<AdminAuthService>();
builder.Services.AddHostedService<LanDiscoveryService>();
builder.Services.AddHostedService<RoomTimeoutWorker>();

var app = builder.Build();

var logHub = app.Services.GetRequiredService<BattleLogHub>();
var roomManager = app.Services.GetRequiredService<RoomManager>();

// 静态文件目录（兼容开发期与单文件自包含发布）
var wwwrootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(wwwrootPath))
{
    wwwrootPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
}

if (Directory.Exists(wwwrootPath))
{
    var fileProvider = new PhysicalFileProvider(wwwrootPath);
    app.UseDefaultFiles(new DefaultFilesOptions
    {
        FileProvider = fileProvider
    });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = fileProvider
    });
}

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(15)
});

// 访问根路径或 /admin 自动指向管理面板（直接定位 index.html，避免尾部斜杠重定向循环或路由歧义）
app.MapGet("/", () => Results.Redirect("/admin/index.html"));
app.MapGet("/admin", () => Results.Redirect("/admin/index.html"));

// 映射管理面板 API
app.MapAdminApi();

// 映射游戏主通道 WebSocket (/ws)
app.Map("/ws", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("仅支持 WebSocket 升级连接");
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    var session = new WebSocketSession(socket, remoteIp);

    var buffer = new byte[16 * 1024];
    try
    {
        while (socket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await session.CloseAsync("客户端关闭连接");
                    return;
                }

                ms.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Text)
            {
                var rawJson = Encoding.UTF8.GetString(ms.ToArray());
                await roomManager.HandleMessageAsync(session, rawJson);
            }
        }
    }
    catch (OperationCanceledException)
    {
        // 服务端退出或连接取消
    }
    catch (WebSocketException)
    {
        // 客户端异常断开
    }
    finally
    {
        await roomManager.OnSessionDisconnectedAsync(session);
    }
});

// 启动横幅：打印所有有效局域网 IPv4 地址
var lanIps = LanNetworkHelper.GetLocalLanIpv4Addresses();
logHub.Info("Server", "==================================================");
logHub.Info("Server", $"Dont Boom Me 局域网权威服务端已启动 ({initialConfig.ServerName})");
logHub.Info("Server", $"配置文件路径: {configService.ConfigFilePath}");
logHub.Info("Server", $"默认牌库总数: {initialConfig.GetTotalCardCount()} 张 | 最大在线: {initialConfig.MaxPlayers} | 最大房间: {initialConfig.MaxRooms}");
foreach (var ip in lanIps)
{
    logHub.Info("Server", $"局域网 WebSocket: ws://{ip}:{initialConfig.HttpPort}/ws");
    logHub.Info("Server", $"局域网 Web GUI : http://{ip}:{initialConfig.HttpPort}/admin");
}
logHub.Info("Server", $"UDP 局域网发现端口: {initialConfig.UdpDiscoveryPort}");
logHub.Info("Server", "==================================================");

app.Run();
