using System.Threading.Channels;

namespace TaiwanClaw.Bus;

public record InboundMessage
{
    public string Channel { get; init; } = "";
    public string SenderID { get; init; } = "";
    public string ChatID { get; init; } = "";
    public string Content { get; init; } = "";
    public List<string>? Media { get; init; }
    public string SessionKey { get; init; } = "";
    public Dictionary<string, string>? Metadata { get; init; }
}

public record OutboundMessage
{
    public string Channel { get; init; } = "";
    public string ChatID { get; init; } = "";
    public string Content { get; init; } = "";
}

public class MessageBus : IDisposable
{
    private readonly Channel<InboundMessage> _inbound = System.Threading.Channels.Channel.CreateBounded<InboundMessage>(100);
    private readonly Channel<OutboundMessage> _outbound = System.Threading.Channels.Channel.CreateBounded<OutboundMessage>(100);

    public void PublishInbound(InboundMessage msg)
    {
        if (!_inbound.Writer.TryWrite(msg))
            Console.Error.WriteLine($"[bus] Inbound channel full, message from {msg.Channel}:{msg.ChatID} dropped");
    }

    public async ValueTask<InboundMessage?> ConsumeInboundAsync(CancellationToken ct)
    {
        try
        {
            return await _inbound.Reader.ReadAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void PublishOutbound(OutboundMessage msg)
    {
        if (!_outbound.Writer.TryWrite(msg))
            Console.Error.WriteLine($"[bus] Outbound channel full, message to {msg.Channel}:{msg.ChatID} dropped");
    }

    public async ValueTask<OutboundMessage?> SubscribeOutboundAsync(CancellationToken ct)
    {
        try
        {
            return await _outbound.Reader.ReadAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _inbound.Writer.TryComplete();
        _outbound.Writer.TryComplete();
    }
}
