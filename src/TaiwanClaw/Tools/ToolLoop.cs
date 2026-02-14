using TaiwanClaw.Providers;

namespace TaiwanClaw.Tools;

public class ToolLoopConfig
{
    public required ILLMProvider Provider { get; init; }
    public required string Model { get; init; }
    public required ToolRegistry Tools { get; init; }
    public int MaxIterations { get; init; } = 10;
    public Dictionary<string, object?> LLMOptions { get; init; } = new()
    {
        ["max_tokens"] = 4096,
        ["temperature"] = 0.7
    };
}

public class ToolLoopResult
{
    public string Content { get; set; } = "";
    public int Iterations { get; set; }
}

public static class ToolLoop
{
    public static async Task<ToolLoopResult> RunAsync(
        ToolLoopConfig config,
        List<LLMMessage> messages,
        string channel,
        string chatID,
        CancellationToken ct = default)
    {
        string finalContent = "";
        int iteration;

        for (iteration = 1; iteration <= config.MaxIterations; iteration++)
        {
            var toolDefs = config.Tools.ToProviderDefs();

            LLMResponse response;
            try
            {
                response = await config.Provider.ChatAsync(messages, toolDefs, config.Model, config.LLMOptions, ct);
            }
            catch (Exception ex)
            {
                return new ToolLoopResult { Content = $"Error: {ex.Message}", Iterations = iteration };
            }

            if (response.ToolCalls.Count == 0)
            {
                finalContent = response.Content;
                break;
            }

            // Build assistant message
            var assistantMsg = new LLMMessage
            {
                Role = "assistant",
                Content = response.Content,
                ToolCalls = response.ToolCalls.Select(tc => new LLMToolCall
                {
                    ID = tc.ID,
                    Type = "function",
                    Function = new LLMFunctionCall
                    {
                        Name = tc.Name ?? tc.Function?.Name ?? "",
                        Arguments = tc.Function?.Arguments ?? "{}"
                    }
                }).ToList()
            };
            messages.Add(assistantMsg);

            // Execute tools
            foreach (var tc in response.ToolCalls)
            {
                var toolName = tc.Name ?? tc.Function?.Name ?? "";
                var result = await config.Tools.ExecuteAsync(toolName, tc.Arguments, channel, chatID, ct);

                var content = result.ForLLM;
                if (string.IsNullOrEmpty(content) && result.Err != null)
                    content = result.Err.Message;

                messages.Add(new LLMMessage
                {
                    Role = "tool",
                    Content = content,
                    ToolCallID = tc.ID
                });
            }
        }

        return new ToolLoopResult { Content = finalContent, Iterations = iteration };
    }
}
