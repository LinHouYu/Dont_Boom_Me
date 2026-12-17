using System.Collections.Concurrent;
using DontBoomMe.Server.Config;

namespace DontBoomMe.Server.Admin;

/// <summary>
/// Web GUI 轻量级管理员鉴权服务（读取 server_config.json 账号密码，支持热重载）。
/// </summary>
public sealed class AdminAuthService
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new();
    private readonly ServerConfigService _configService;

    public AdminAuthService(ServerConfigService configService)
    {
        _configService = configService;
    }

    public string? TryLogin(string username, string password)
    {
        var cfg = _configService.Current;
        if (!string.Equals(username, cfg.AdminUsername, StringComparison.Ordinal) ||
            !string.Equals(password, cfg.AdminPassword, StringComparison.Ordinal))
        {
            return null;
        }

        var token = $"adm_{Guid.NewGuid():N}";
        _tokens[token] = DateTimeOffset.UtcNow.AddHours(12);
        return token;
    }

    public bool IsAuthorized(HttpRequest request)
    {
        var authHeader = request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var token = authHeader["Bearer ".Length..].Trim();
        if (!_tokens.TryGetValue(token, out var expiresAt))
        {
            return false;
        }

        if (DateTimeOffset.UtcNow > expiresAt)
        {
            _tokens.TryRemove(token, out _);
            return false;
        }

        return true;
    }
}
