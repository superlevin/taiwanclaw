using System.Collections.Concurrent;
using System.Text.Json;
using TaiwanClaw.Providers;

namespace TaiwanClaw.Session;

public class SessionManager
{
    private readonly string _baseDir;
    private readonly ConcurrentDictionary<string, SessionData> _sessions = new();

    public SessionManager(string baseDir)
    {
        _baseDir = baseDir;
        Directory.CreateDirectory(baseDir);
    }

    public List<LLMMessage> GetHistory(string sessionKey)
    {
        var session = GetOrLoad(sessionKey);
        lock (session) return new List<LLMMessage>(session.History);
    }

    public string GetSummary(string sessionKey)
    {
        var session = GetOrLoad(sessionKey);
        lock (session) return session.Summary;
    }

    public void SetSummary(string sessionKey, string summary)
    {
        var session = GetOrLoad(sessionKey);
        lock (session) session.Summary = summary;
    }

    public void AddMessage(string sessionKey, string role, string content)
    {
        var session = GetOrLoad(sessionKey);
        lock (session) session.History.Add(new LLMMessage { Role = role, Content = content });
    }

    public void AddFullMessage(string sessionKey, LLMMessage msg)
    {
        var session = GetOrLoad(sessionKey);
        lock (session) session.History.Add(msg);
    }

    public void TruncateHistory(string sessionKey, int keepLast)
    {
        var session = GetOrLoad(sessionKey);
        lock (session)
        {
            if (session.History.Count > keepLast)
                session.History = session.History.TakeLast(keepLast).ToList();
        }
    }

    public void Save(string sessionKey)
    {
        if (!_sessions.TryGetValue(sessionKey, out var session)) return;

        var safeName = SanitizeKey(sessionKey);
        var path = Path.Combine(_baseDir, $"{safeName}.json");

        lock (session)
        {
            var json = JsonSerializer.Serialize(session, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
    }

    private SessionData GetOrLoad(string sessionKey)
    {
        return _sessions.GetOrAdd(sessionKey, key =>
        {
            var safeName = SanitizeKey(key);
            var path = Path.Combine(_baseDir, $"{safeName}.json");
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    return JsonSerializer.Deserialize<SessionData>(json) ?? new SessionData();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[session] Failed to load session '{key}': {ex.Message}");
                    return new SessionData();
                }
            }
            return new SessionData();
        });
    }

    private static string SanitizeKey(string key)
        => string.Join("_", key.Split(Path.GetInvalidFileNameChars()));
}

public class SessionData
{
    public List<LLMMessage> History { get; set; } = new();
    public string Summary { get; set; } = "";
}
