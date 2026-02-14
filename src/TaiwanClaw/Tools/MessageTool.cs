namespace TaiwanClaw.Tools;

public class MessageTool : IContextualTool
{
    private string _channel = "";
    private string _chatID = "";
    private Func<string, string, string, Task>? _sendCallback;
    private bool _hasSentInRound;

    public string Name => "message";
    public string Description => "Send a message to the user on their current channel";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("content", "string", "Message content to send", true),
        ("channel", "string", "Target channel (optional, defaults to current)", false),
        ("chat_id", "string", "Target chat ID (optional, defaults to current)", false));

    public void SetContext(string channel, string chatID)
    {
        _channel = channel;
        _chatID = chatID;
        _hasSentInRound = false;
    }

    public void SetSendCallback(Func<string, string, string, Task> callback)
    {
        _sendCallback = callback;
    }

    public bool HasSentInRound => _hasSentInRound;

    public async Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var content = ToolHelpers.GetString(args, "content");
        if (string.IsNullOrWhiteSpace(content))
            return ToolResult.Error("Message content is empty");

        var channel = ToolHelpers.GetString(args, "channel");
        var chatID = ToolHelpers.GetString(args, "chat_id");

        if (string.IsNullOrEmpty(channel)) channel = _channel;
        if (string.IsNullOrEmpty(chatID)) chatID = _chatID;

        if (_sendCallback != null)
        {
            await _sendCallback(channel, chatID, content);
            _hasSentInRound = true;
            return ToolResult.SilentOk($"Message sent to {channel}:{chatID}");
        }

        return ToolResult.Error("No send callback configured");
    }
}
