using System.Collections.Concurrent;
using TaiwanClaw.Bus;
using TaiwanClaw.Config;
using TaiwanClaw.Providers;
using TaiwanClaw.Session;
using TaiwanClaw.Tools;

namespace TaiwanClaw.Agent;

public class AgentLoop
{
    private readonly MessageBus _bus;
    private readonly ILLMProvider _provider;
    private readonly string _workspace;
    private readonly string _model;
    private readonly int _maxTokens;
    private readonly double _temperature;
    private readonly int _contextWindow;
    private readonly int _maxIterations;
    private readonly SessionManager _sessions;
    private readonly ContextBuilder _contextBuilder;
    private readonly ToolRegistry _tools;
    private volatile bool _running;
    private readonly ConcurrentDictionary<string, byte> _summarizing = new();

    public AgentLoop(AppConfig cfg, MessageBus bus, ILLMProvider provider)
    {
        _bus = bus;
        _provider = provider;
        _workspace = cfg.WorkspacePath();
        _model = cfg.Agents.Defaults.Model;
        _maxTokens = cfg.Agents.Defaults.MaxTokens;
        _temperature = cfg.Agents.Defaults.Temperature;
        _contextWindow = cfg.Agents.Defaults.ContextWindow;
        _maxIterations = cfg.Agents.Defaults.MaxToolIterations;

        Directory.CreateDirectory(_workspace);

        var restrict = cfg.Agents.Defaults.RestrictToWorkspace;
        _tools = CreateToolRegistry(_workspace, restrict, cfg, bus, provider);
        _sessions = new SessionManager(Path.Combine(_workspace, "sessions"));
        _contextBuilder = new ContextBuilder(_workspace);
        _contextBuilder.SetToolsRegistry(_tools);
    }

    public void RegisterTool(ITool tool) => _tools.Register(tool);

    public ToolRegistry Tools => _tools;

    private static ToolRegistry CreateToolRegistry(string workspace, bool restrict, AppConfig cfg, MessageBus bus, ILLMProvider provider)
    {
        var registry = new ToolRegistry();

        // Filesystem tools
        registry.Register(new ReadFileTool(workspace, restrict));
        registry.Register(new WriteFileTool(workspace, restrict));
        registry.Register(new ListDirTool(workspace, restrict));
        registry.Register(new EditFileTool(workspace, restrict));
        registry.Register(new AppendFileTool(workspace, restrict));

        // Shell
        registry.Register(new ExecTool(workspace, restrict));

        // Web
        var searchTool = new WebSearchTool(
            cfg.Tools.Web.Brave.ApiKey,
            cfg.Tools.Web.Brave.Enabled,
            cfg.Tools.Web.DuckDuckGo.Enabled,
            cfg.Tools.Web.DuckDuckGo.MaxResults);
        registry.Register(searchTool);
        registry.Register(new WebFetchTool(50000));

        // Message
        var msgTool = new MessageTool();
        msgTool.SetSendCallback((channel, chatID, content) =>
        {
            bus.PublishOutbound(new OutboundMessage
            {
                Channel = channel,
                ChatID = chatID,
                Content = content
            });
            return Task.CompletedTask;
        });
        registry.Register(msgTool);

        // Cron (as LLM tool)
        var cronStorePath = Path.Combine(workspace, "cron", "jobs.json");
        registry.Register(new CronTool(cronStorePath));

        // Subagent tools
        var subagentManager = new SubagentManager(provider, cfg.Agents.Defaults.Model, workspace, bus);
        subagentManager.SetTools(registry);
        registry.Register(new SpawnTool(subagentManager));
        registry.Register(new SubagentTool(subagentManager));

        return registry;
    }

    /// <summary>
    /// Process a message directly (for CLI usage).
    /// </summary>
    public async Task<string> ProcessDirectAsync(string content, string sessionKey, CancellationToken ct = default)
    {
        return await RunAgentLoopAsync(new ProcessOptions
        {
            SessionKey = sessionKey,
            Channel = "cli",
            ChatID = "direct",
            UserMessage = content,
            EnableSummary = true
        }, ct);
    }

    /// <summary>
    /// Process a message with explicit channel/chatID.
    /// </summary>
    public async Task<string> ProcessDirectWithChannelAsync(string content, string sessionKey, string channel, string chatID, CancellationToken ct = default)
    {
        return await RunAgentLoopAsync(new ProcessOptions
        {
            SessionKey = sessionKey,
            Channel = channel,
            ChatID = chatID,
            UserMessage = content,
            EnableSummary = true
        }, ct);
    }

    /// <summary>
    /// Run the gateway loop: consume from bus, process, publish responses.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        _running = true;
        while (_running && !ct.IsCancellationRequested)
        {
            var msg = await _bus.ConsumeInboundAsync(ct);
            if (msg == null) continue;

            var response = await RunAgentLoopAsync(new ProcessOptions
            {
                SessionKey = msg.SessionKey,
                Channel = msg.Channel,
                ChatID = msg.ChatID,
                UserMessage = msg.Content,
                EnableSummary = true
            }, ct);

            if (!string.IsNullOrEmpty(response))
            {
                // Check if message tool already sent response
                var msgTool = _tools.Get("message") as MessageTool;
                if (msgTool == null || !msgTool.HasSentInRound)
                {
                    _bus.PublishOutbound(new OutboundMessage
                    {
                        Channel = msg.Channel,
                        ChatID = msg.ChatID,
                        Content = response
                    });
                }
            }
        }
    }

    public void Stop() => _running = false;

    public StartupInfo GetStartupInfo()
    {
        var skillsInfo = _contextBuilder.GetSkillsInfo();
        return new StartupInfo
        {
            ToolCount = _tools.List().Count,
            ToolNames = _tools.List(),
            SkillsTotal = skillsInfo.Total,
            SkillsAvailable = skillsInfo.Available,
            SkillNames = skillsInfo.Names
        };
    }

    private async Task<string> RunAgentLoopAsync(ProcessOptions opts, CancellationToken ct)
    {
        // Update tool contexts
        foreach (var toolName in _tools.List())
        {
            if (_tools.Get(toolName) is IContextualTool ctx)
                ctx.SetContext(opts.Channel, opts.ChatID);
        }

        // Build messages
        var history = opts.NoHistory ? new List<LLMMessage>() : _sessions.GetHistory(opts.SessionKey);
        var summary = opts.NoHistory ? "" : _sessions.GetSummary(opts.SessionKey);
        var messages = _contextBuilder.BuildMessages(history, summary, opts.UserMessage, opts.Channel, opts.ChatID);

        // Save user message
        _sessions.AddMessage(opts.SessionKey, "user", opts.UserMessage);

        // LLM iteration loop
        var (finalContent, iterations) = await RunLLMIterationAsync(messages, opts, ct);

        if (string.IsNullOrEmpty(finalContent))
            finalContent = "I've completed processing but have no response to give.";

        // Save assistant response
        _sessions.AddMessage(opts.SessionKey, "assistant", finalContent);
        _sessions.Save(opts.SessionKey);

        // Summarize if needed
        if (opts.EnableSummary)
            MaybeSummarize(opts.SessionKey);

        return finalContent;
    }

    private async Task<(string content, int iterations)> RunLLMIterationAsync(
        List<LLMMessage> messages, ProcessOptions opts, CancellationToken ct)
    {
        string finalContent = "";
        int lastIteration = 0;

        for (int iteration = 1; iteration <= _maxIterations; iteration++)
        {
            var toolDefs = _tools.ToProviderDefs();
            var options = new Dictionary<string, object?>
            {
                ["max_tokens"] = _maxTokens,
                ["temperature"] = _temperature
            };

            lastIteration = iteration;

            LLMResponse response;
            try
            {
                response = await _provider.ChatAsync(messages, toolDefs, _model, options, ct);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[agent] LLM call failed (iteration {iteration}): {ex.Message}");
                return ($"Error calling LLM: {ex.Message}", iteration);
            }

            // No tool calls -> direct answer
            if (response.ToolCalls.Count == 0)
            {
                finalContent = response.Content;
                break;
            }

            // Build assistant message with tool calls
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
            _sessions.AddFullMessage(opts.SessionKey, assistantMsg);

            // Execute each tool call
            foreach (var tc in response.ToolCalls)
            {
                var toolName = tc.Name ?? tc.Function?.Name ?? "";
                Console.Error.WriteLine($"[agent] Tool call: {toolName}");

                var result = await _tools.ExecuteAsync(toolName, tc.Arguments, opts.Channel, opts.ChatID, ct);

                var contentForLLM = result.ForLLM;
                if (string.IsNullOrEmpty(contentForLLM) && result.Err != null)
                    contentForLLM = result.Err.Message;

                var toolResultMsg = new LLMMessage
                {
                    Role = "tool",
                    Content = contentForLLM,
                    ToolCallID = tc.ID
                };
                messages.Add(toolResultMsg);
                _sessions.AddFullMessage(opts.SessionKey, toolResultMsg);
            }
        }

        return (finalContent, lastIteration);
    }

    private void MaybeSummarize(string sessionKey)
    {
        var history = _sessions.GetHistory(sessionKey);
        var tokenEstimate = history.Sum(m => m.Content.Length / 4);

        if (history.Count > 20 || tokenEstimate > _contextWindow * 75 / 100)
        {
            // Prevent duplicate summarization for the same session
            if (!_summarizing.TryAdd(sessionKey, 0))
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    await SummarizeSessionAsync(sessionKey);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[agent] Summarization failed: {ex.Message}");
                }
                finally
                {
                    _summarizing.TryRemove(sessionKey, out _);
                }
            });
        }
    }

    private async Task SummarizeSessionAsync(string sessionKey)
    {
        var history = _sessions.GetHistory(sessionKey);
        if (history.Count <= 4) return;

        var toSummarize = history.Take(history.Count - 4)
            .Where(m => m.Role is "user" or "assistant")
            .Where(m => m.Content.Length / 4 < _contextWindow / 2)
            .ToList();

        if (toSummarize.Count == 0) return;

        var existingSummary = _sessions.GetSummary(sessionKey);
        var prompt = "Provide a concise summary of this conversation, preserving core context and key points.";
        if (!string.IsNullOrEmpty(existingSummary))
            prompt += $"\n\nPrevious summary:\n{existingSummary}";
        prompt += "\n\nCONVERSATION:\n" + string.Join('\n', toSummarize.Select(m => $"{m.Role}: {m.Content}"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var response = await _provider.ChatAsync(
            new[] { new LLMMessage { Role = "user", Content = prompt } },
            null, _model,
            new Dictionary<string, object?> { ["max_tokens"] = 1024, ["temperature"] = 0.3 },
            cts.Token);

        if (!string.IsNullOrEmpty(response.Content))
        {
            _sessions.SetSummary(sessionKey, response.Content);
            _sessions.TruncateHistory(sessionKey, 4);
            _sessions.Save(sessionKey);
        }
    }
}

internal class ProcessOptions
{
    public string SessionKey { get; set; } = "";
    public string Channel { get; set; } = "";
    public string ChatID { get; set; } = "";
    public string UserMessage { get; set; } = "";
    public bool EnableSummary { get; set; }
    public bool NoHistory { get; set; }
}

public class StartupInfo
{
    public int ToolCount { get; set; }
    public List<string> ToolNames { get; set; } = new();
    public int SkillsTotal { get; set; }
    public int SkillsAvailable { get; set; }
    public List<string> SkillNames { get; set; } = new();
}
