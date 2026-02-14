namespace TaiwanClaw.Tools;

public interface ITool
{
    string Name { get; }
    string Description { get; }
    Dictionary<string, object?> Parameters { get; }
    Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct = default);
}

public interface IContextualTool : ITool
{
    void SetContext(string channel, string chatID);
}

public class ToolResult
{
    public string ForLLM { get; set; } = "";
    public string ForUser { get; set; } = "";
    public bool IsError { get; set; }
    public bool Silent { get; set; }
    public bool Async { get; set; }
    public Exception? Err { get; set; }

    public static ToolResult Success(string content) => new() { ForLLM = content };
    public static ToolResult Error(string message) => new() { ForLLM = message, IsError = true };
    public static ToolResult SilentOk(string content) => new() { ForLLM = content, Silent = true };
    public static ToolResult WithUserContent(string forLLM, string forUser) => new() { ForLLM = forLLM, ForUser = forUser };
}
