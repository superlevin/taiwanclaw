using TaiwanClaw.Bus;

namespace TaiwanClaw.Channels;

public interface IChannel
{
    string Name { get; }
    bool IsRunning { get; }
    bool IsAllowed(string senderID);
    Task StartAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task SendAsync(OutboundMessage msg, CancellationToken ct);
}

public abstract class BaseChannel : IChannel
{
    private readonly string _name;
    private readonly MessageBus _bus;
    private readonly List<string> _allowList;
    private volatile bool _running;

    protected BaseChannel(string name, MessageBus bus, List<string>? allowList)
    {
        _name = name;
        _bus = bus;
        _allowList = allowList ?? new List<string>();
    }

    public string Name => _name;
    public bool IsRunning => _running;
    protected void SetRunning(bool value) => _running = value;

    public abstract Task StartAsync(CancellationToken ct);
    public abstract Task StopAsync(CancellationToken ct);
    public abstract Task SendAsync(OutboundMessage msg, CancellationToken ct);

    public bool IsAllowed(string senderID)
    {
        if (_allowList.Count == 0) return true;

        var idPart = senderID;
        var userPart = "";
        var pipeIdx = senderID.IndexOf('|');
        if (pipeIdx > 0)
        {
            idPart = senderID[..pipeIdx];
            userPart = senderID[(pipeIdx + 1)..];
        }

        foreach (var allowed in _allowList)
        {
            var trimmed = allowed.TrimStart('@');
            if (senderID == allowed || senderID == trimmed ||
                idPart == allowed || idPart == trimmed)
                return true;
            if (!string.IsNullOrEmpty(userPart) &&
                (userPart == allowed || userPart == trimmed))
                return true;
        }

        return false;
    }

    protected void HandleMessage(string senderID, string chatID, string content,
        List<string>? media = null, Dictionary<string, string>? metadata = null)
    {
        if (!IsAllowed(senderID)) return;

        _bus.PublishInbound(new InboundMessage
        {
            Channel = _name,
            SenderID = senderID,
            ChatID = chatID,
            Content = content,
            Media = media,
            SessionKey = $"{_name}:{chatID}",
            Metadata = metadata
        });
    }
}
