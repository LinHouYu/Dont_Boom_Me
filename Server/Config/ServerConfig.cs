using System.Text.Json;
using System.Text.Json.Serialization;

namespace DontBoomMe.Server.Config;

/// <summary>
/// 服务端持久化配置（对应同级目录 server_config.json，支持运行时热重载）。
/// </summary>
public sealed class ServerConfig
{
    public string ServerName { get; set; } = "Dont Boom Me 局域网服务端";
    public int HttpPort { get; set; } = 5000;
    public int UdpDiscoveryPort { get; set; } = 5001;
    public int UdpBeaconIntervalSeconds { get; set; } = 3;

    public int MaxPlayers { get; set; } = 50;
    public int MaxRooms { get; set; } = 10;
    public int MaxPlayersPerRoom { get; set; } = 5;

    public string AdminUsername { get; set; } = "admin";
    public string AdminPassword { get; set; } = "admin123";

    public int TurnTimeoutSeconds { get; set; } = 30;
    public int PendingActionTimeoutSeconds { get; set; } = 20;
    public int InitialHandSize { get; set; } = 5;

    /// <summary>
    /// 默认 56 张牌库配置（键名与 Protocol.md 中的 CardType 一致）。
    /// </summary>
    public Dictionary<string, int> DeckCounts { get; set; } = CreateDefaultDeckCounts();

    public static Dictionary<string, int> CreateDefaultDeckCounts()
    {
        return new Dictionary<string, int>
        {
            ["Bomb"] = 4,
            ["Defuse"] = 6,
            ["Prophecy"] = 4,
            ["SeeFuture"] = 5,
            ["Skip"] = 7,
            ["Reverse"] = 5,
            ["PassTheBuck"] = 5,
            ["PassTheBuckX2"] = 3,
            ["Shuffle"] = 4,
            ["DrawBottom"] = 4,
            ["Demand"] = 4,
            ["Swap"] = 3,
            ["Revive"] = 1,
            ["Greed"] = 1
        };
    }

    public void Normalize()
    {
        ServerName = string.IsNullOrWhiteSpace(ServerName) ? "Dont Boom Me 局域网服务端" : ServerName.Trim();
        HttpPort = Math.Clamp(HttpPort, 1024, 65535);
        UdpDiscoveryPort = Math.Clamp(UdpDiscoveryPort, 1024, 65535);
        UdpBeaconIntervalSeconds = Math.Clamp(UdpBeaconIntervalSeconds, 1, 60);
        MaxPlayers = Math.Clamp(MaxPlayers, 2, 500);
        MaxRooms = Math.Clamp(MaxRooms, 1, 100);
        MaxPlayersPerRoom = Math.Clamp(MaxPlayersPerRoom, 2, 5);
        AdminUsername = string.IsNullOrWhiteSpace(AdminUsername) ? "admin" : AdminUsername.Trim();
        AdminPassword = string.IsNullOrWhiteSpace(AdminPassword) ? "admin123" : AdminPassword;
        TurnTimeoutSeconds = Math.Clamp(TurnTimeoutSeconds, 5, 300);
        PendingActionTimeoutSeconds = Math.Clamp(PendingActionTimeoutSeconds, 5, 180);
        InitialHandSize = Math.Clamp(InitialHandSize, 2, 10);

        var defaults = CreateDefaultDeckCounts();
        DeckCounts ??= new Dictionary<string, int>();
        foreach (var kvp in defaults)
        {
            if (!DeckCounts.TryGetValue(kvp.Key, out var count) || count < 0)
            {
                DeckCounts[kvp.Key] = kvp.Value;
            }
        }
    }

    public int GetTotalCardCount()
    {
        var total = 0;
        foreach (var count in DeckCounts.Values)
        {
            if (count > 0)
            {
                total += count;
            }
        }
        return total;
    }

    public ServerConfig Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<ServerConfig>(json) ?? new ServerConfig();
    }
}

/// <summary>
/// 负责 server_config.json 的加载、生成、保存与热重载通知。
/// </summary>
public sealed class ServerConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _lock = new();
    private ServerConfig _current;

    public string ConfigFilePath { get; }

    public event Action<ServerConfig>? ConfigReloaded;

    public ServerConfigService(string? baseDirectory = null)
    {
        var rootDir = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;

        ConfigFilePath = Path.Combine(rootDir, "server_config.json");
        _current = LoadOrCreateInternal();
    }

    public ServerConfig Current
    {
        get
        {
            lock (_lock)
            {
                return _current.Clone();
            }
        }
    }

    public ServerConfig ReloadFromDisk()
    {
        ServerConfig updated;
        lock (_lock)
        {
            _current = LoadOrCreateInternal();
            updated = _current.Clone();
        }

        ConfigReloaded?.Invoke(updated);
        return updated;
    }

    public ServerConfig UpdateAndSave(ServerConfig newConfig)
    {
        if (newConfig is null)
        {
            throw new ArgumentNullException(nameof(newConfig));
        }

        newConfig.Normalize();

        ServerConfig snapshot;
        lock (_lock)
        {
            _current = newConfig.Clone();
            SaveInternal(_current);
            snapshot = _current.Clone();
        }

        ConfigReloaded?.Invoke(snapshot);
        return snapshot;
    }

    private ServerConfig LoadOrCreateInternal()
    {
        if (!File.Exists(ConfigFilePath))
        {
            var created = new ServerConfig();
            created.Normalize();
            SaveInternal(created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(ConfigFilePath);
            var loaded = JsonSerializer.Deserialize<ServerConfig>(json, JsonOptions) ?? new ServerConfig();
            loaded.Normalize();
            return loaded;
        }
        catch
        {
            var fallback = new ServerConfig();
            fallback.Normalize();
            SaveInternal(fallback);
            return fallback;
        }
    }

    private void SaveInternal(ServerConfig config)
    {
        var dir = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigFilePath, json);
    }
}
