using TaiwanClaw.Bus;
using TaiwanClaw.Channels.Line;
using TaiwanClaw.Config;

namespace TaiwanClaw.Channels;

public class ChannelManager
{
    private readonly Dictionary<string, IChannel> _channels = new();
    private readonly MessageBus _bus;
    private CancellationTokenSource? _dispatchCts;
    private Task? _dispatchTask;
    private bool _started;

    private static readonly HashSet<string> InternalChannels =
        ["cli", "system", "subagent", "cron", "heartbeat"];

    public ChannelManager(AppConfig cfg, MessageBus bus)
    {
        _bus = bus;
        InitChannels(cfg);
    }

    private void InitChannels(AppConfig cfg)
    {
        if (cfg.Channels.Line.Enabled &&
            !string.IsNullOrEmpty(cfg.Channels.Line.ChannelAccessToken) &&
            !string.IsNullOrEmpty(cfg.Channels.Line.ChannelSecret))
        {
            try
            {
                var line = new LineChannel(cfg.Channels.Line, _bus);
                _channels["line"] = line;
                Console.Error.WriteLine("[channels] LINE channel initialized");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[channels] Failed to initialize LINE: {ex.Message}");
            }
        }
    }

    public List<string> GetEnabledChannels() => _channels.Keys.ToList();

    public async Task StartAllAsync(CancellationToken ct)
    {
        if (_channels.Count == 0) return;
        if (_started) { Console.Error.WriteLine("[channels] Already started, ignoring duplicate StartAllAsync call"); return; }
        _started = true;

        _dispatchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _dispatchTask = Task.Run(() => DispatchOutboundAsync(_dispatchCts.Token), ct);

        foreach (var (name, channel) in _channels)
        {
            try
            {
                await channel.StartAsync(ct);
                Console.Error.WriteLine($"[channels] {name} started");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[channels] Failed to start {name}: {ex.Message}");
            }
        }
    }

    public async Task StopAllAsync(CancellationToken ct)
    {
        _dispatchCts?.Cancel();

        foreach (var (name, channel) in _channels)
        {
            try
            {
                await channel.StopAsync(ct);
                Console.Error.WriteLine($"[channels] {name} stopped");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[channels] Error stopping {name}: {ex.Message}");
            }
        }

        if (_dispatchTask != null)
        {
            try { await _dispatchTask; } catch (OperationCanceledException) { }
        }
    }

    private async Task DispatchOutboundAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var msg = await _bus.SubscribeOutboundAsync(ct);
            if (msg == null) continue;
            if (InternalChannels.Contains(msg.Channel)) continue;

            if (_channels.TryGetValue(msg.Channel, out var channel))
            {
                try
                {
                    await channel.SendAsync(msg, ct);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[channels] Error sending to {msg.Channel}: {ex.Message}");
                }
            }
        }
    }

    public Dictionary<string, bool> GetStatus()
    {
        var status = new Dictionary<string, bool>();
        foreach (var (name, channel) in _channels)
            status[name] = channel.IsRunning;
        return status;
    }
}
