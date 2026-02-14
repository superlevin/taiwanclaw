using System.Collections.Concurrent;
using System.Diagnostics;
using TaiwanClaw.Providers;

namespace TaiwanClaw.Tools;

public class ToolRegistry
{
    private readonly ConcurrentDictionary<string, ITool> _tools = new();

    public void Register(ITool tool) => _tools[tool.Name] = tool;

    public ITool? Get(string name) => _tools.TryGetValue(name, out var tool) ? tool : null;

    public async Task<ToolResult> ExecuteAsync(string name, Dictionary<string, object?> args, string channel = "", string chatID = "", CancellationToken ct = default)
    {
        if (!_tools.TryGetValue(name, out var tool))
            return ToolResult.Error($"Tool \"{name}\" not found");

        if (tool is IContextualTool contextual && !string.IsNullOrEmpty(channel))
            contextual.SetContext(channel, chatID);

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await tool.ExecuteAsync(args, ct);
            sw.Stop();
            Console.Error.WriteLine($"[tool] {name} completed in {sw.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Console.Error.WriteLine($"[tool] {name} failed in {sw.ElapsedMilliseconds}ms: {ex.Message}");
            return ToolResult.Error($"Tool execution failed: {ex.Message}");
        }
    }

    public List<ToolDefinition> ToProviderDefs()
    {
        return _tools.Values.Select(tool => new ToolDefinition
        {
            Type = "function",
            Function = new ToolFunctionDef
            {
                Name = tool.Name,
                Description = tool.Description,
                Parameters = tool.Parameters
            }
        }).ToList();
    }

    public List<string> List() => _tools.Keys.ToList();

    public List<string> GetSummaries()
        => _tools.Values.Select(t => $"- `{t.Name}` - {t.Description}").ToList();
}
