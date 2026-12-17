using System.Collections.Concurrent;

namespace DontBoomMe.Server.Logging;

public sealed record BattleLogEntry(long Id, string Time, string Level, string Category, string Message);

/// <summary>
/// 线程安全的实时对战日志中心，供控制台与 Web GUI 同步查看。
/// </summary>
public sealed class BattleLogHub
{
    private const int MaxEntries = 300;
    private readonly ConcurrentQueue<BattleLogEntry> _entries = new();
    private long _nextId;

    public void Add(string level, string category, string message)
    {
        var id = Interlocked.Increment(ref _nextId);
        var time = DateTime.Now.ToString("HH:mm:ss");
        var entry = new BattleLogEntry(id, time, level, category, message);

        _entries.Enqueue(entry);
        while (_entries.Count > MaxEntries)
        {
            _entries.TryDequeue(out _);
        }

        Console.WriteLine($"[{time}] [{level}] [{category}] {message}");
    }

    public void Info(string category, string message) => Add("INFO", category, message);
    public void Warn(string category, string message) => Add("WARN", category, message);
    public void Error(string category, string message) => Add("ERROR", category, message);

    public IReadOnlyList<BattleLogEntry> GetSince(long afterId)
    {
        var list = new List<BattleLogEntry>();
        foreach (var entry in _entries)
        {
            if (entry.Id > afterId)
            {
                list.Add(entry);
            }
        }
        return list;
    }
}
