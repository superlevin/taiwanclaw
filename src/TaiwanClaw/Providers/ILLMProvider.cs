namespace TaiwanClaw.Providers;

public interface ILLMProvider
{
    Task<LLMResponse> ChatAsync(
        IReadOnlyList<LLMMessage> messages,
        IReadOnlyList<ToolDefinition>? tools,
        string model,
        Dictionary<string, object?>? options = null,
        CancellationToken ct = default);

    string GetDefaultModel();
}
