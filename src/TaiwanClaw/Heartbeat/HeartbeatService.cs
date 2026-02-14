namespace TaiwanClaw.Heartbeat;

public class HeartbeatService : IDisposable
{
    private readonly string _workspace;
    private readonly int _intervalMinutes;
    private readonly bool _enabled;
    private Timer? _timer;
    private Func<string, Task>? _handler;

    public HeartbeatService(string workspace, int intervalMinutes, bool enabled)
    {
        _workspace = workspace;
        _intervalMinutes = Math.Max(intervalMinutes, 5);
        _enabled = enabled;
    }

    public void SetHandler(Func<string, Task> handler) => _handler = handler;

    public void Start()
    {
        if (!_enabled) return;
        var interval = TimeSpan.FromMinutes(_intervalMinutes);
        _timer = new Timer(async _ => await Tick(), null, interval, interval);
        Console.Error.WriteLine($"[heartbeat] Started (interval: {_intervalMinutes}m)");
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private async Task Tick()
    {
        var heartbeatFile = Path.Combine(_workspace, "HEARTBEAT.md");
        if (!File.Exists(heartbeatFile)) return;

        try
        {
            var content = File.ReadAllText(heartbeatFile);
            if (string.IsNullOrWhiteSpace(content)) return;

            if (_handler != null)
                await _handler(content);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[heartbeat] Error: {ex.Message}");
        }
    }

    public void Dispose() => Stop();
}
