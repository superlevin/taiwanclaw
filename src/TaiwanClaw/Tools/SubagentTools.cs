using TaiwanClaw.Bus;
using TaiwanClaw.Providers;

namespace TaiwanClaw.Tools;

public class SubagentTask
{
    public string ID { get; set; } = "";
    public string Task { get; set; } = "";
    public string Label { get; set; } = "";
    public string OriginChannel { get; set; } = "";
    public string OriginChatID { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string Result { get; set; } = "";
    public long Created { get; set; }
}

public class SubagentManager
{
    private readonly Dictionary<string, SubagentTask> _tasks = new();
    private readonly object _lock = new();
    private readonly ILLMProvider _provider;
    private readonly string _defaultModel;
    private readonly string _workspace;
    private readonly MessageBus? _bus;
    private ToolRegistry? _tools;
    private int _maxIterations = 10;
    private int _nextID = 1;

    public SubagentManager(ILLMProvider provider, string defaultModel, string workspace, MessageBus? bus = null)
    {
        _provider = provider;
        _defaultModel = defaultModel;
        _workspace = workspace;
        _bus = bus;
    }

    public void SetTools(ToolRegistry tools)
    {
        lock (_lock) _tools = tools;
    }

    public (string message, SubagentTask task) Spawn(string taskDescription, string label, string channel, string chatID, CancellationToken ct)
    {
        SubagentTask subTask;
        lock (_lock)
        {
            var taskID = $"subagent-{_nextID++}";
            subTask = new SubagentTask
            {
                ID = taskID,
                Task = taskDescription,
                Label = label,
                OriginChannel = channel,
                OriginChatID = chatID,
                Status = "running",
                Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            _tasks[taskID] = subTask;
        }

        // Run in background
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            await RunTaskAsync(subTask, ct);
        }, ct);

        var msg = string.IsNullOrEmpty(label)
            ? $"Spawned subagent for task: {taskDescription}"
            : $"Spawned subagent '{label}' for task: {taskDescription}";

        return (msg, subTask);
    }

    public async Task<ToolLoopResult> RunSyncAsync(string taskDescription, string label, string channel, string chatID, CancellationToken ct)
    {
        var messages = new List<LLMMessage>
        {
            new() { Role = "system", Content = "You are a subagent. Complete the given task independently and provide a clear, concise result." },
            new() { Role = "user", Content = taskDescription }
        };

        ToolRegistry tools;
        lock (_lock) { tools = _tools ?? new ToolRegistry(); }

        return await ToolLoop.RunAsync(new ToolLoopConfig
        {
            Provider = _provider,
            Model = _defaultModel,
            Tools = tools,
            MaxIterations = _maxIterations,
            LLMOptions = new Dictionary<string, object?>
            {
                ["max_tokens"] = 4096,
                ["temperature"] = 0.7
            }
        }, messages, channel, chatID, ct);
    }

    private async System.Threading.Tasks.Task RunTaskAsync(SubagentTask task, CancellationToken ct)
    {
        try
        {
            var messages = new List<LLMMessage>
            {
                new() { Role = "system", Content = "You are a subagent. Complete the given task independently and report the result.\nYou have access to tools - use them as needed to complete your task.\nAfter completing the task, provide a clear summary of what was done." },
                new() { Role = "user", Content = task.Task }
            };

            ToolRegistry tools;
            lock (_lock) { tools = _tools ?? new ToolRegistry(); }

            var result = await ToolLoop.RunAsync(new ToolLoopConfig
            {
                Provider = _provider,
                Model = _defaultModel,
                Tools = tools,
                MaxIterations = _maxIterations
            }, messages, task.OriginChannel, task.OriginChatID, ct);

            lock (_lock)
            {
                task.Status = "completed";
                task.Result = result.Content;
            }

            // Announce completion via bus
            if (_bus != null)
            {
                var label = string.IsNullOrEmpty(task.Label) ? task.ID : task.Label;
                _bus.PublishInbound(new InboundMessage
                {
                    Channel = "system",
                    SenderID = $"subagent:{task.ID}",
                    ChatID = $"{task.OriginChannel}:{task.OriginChatID}",
                    Content = $"Task '{label}' completed.\n\nResult:\n{task.Result}",
                    SessionKey = $"subagent:{task.ID}"
                });
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                task.Status = ct.IsCancellationRequested ? "cancelled" : "failed";
                task.Result = ct.IsCancellationRequested ? "Task cancelled" : $"Error: {ex.Message}";
            }
        }
    }

    public SubagentTask? GetTask(string taskID)
    {
        lock (_lock) { return _tasks.TryGetValue(taskID, out var t) ? t : null; }
    }

    public List<SubagentTask> ListTasks()
    {
        lock (_lock) { return _tasks.Values.ToList(); }
    }
}

public class SpawnTool : IContextualTool
{
    private readonly SubagentManager _manager;
    private string _channel = "cli";
    private string _chatID = "direct";

    public SpawnTool(SubagentManager manager) => _manager = manager;

    public string Name => "spawn";
    public string Description => "Spawn a subagent to handle a task in the background. Use this for complex or time-consuming tasks that can run independently.";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("task", "string", "The task for subagent to complete", true),
        ("label", "string", "Optional short label for the task", false));

    public void SetContext(string channel, string chatID)
    {
        _channel = channel;
        _chatID = chatID;
    }

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var task = ToolHelpers.GetString(args, "task");
        if (string.IsNullOrEmpty(task))
            return System.Threading.Tasks.Task.FromResult(ToolResult.Error("task is required"));

        var label = ToolHelpers.GetString(args, "label");
        var (message, _) = _manager.Spawn(task, label, _channel, _chatID, ct);

        return System.Threading.Tasks.Task.FromResult(new ToolResult
        {
            ForLLM = message,
            Async = true
        });
    }
}

public class SubagentTool : IContextualTool
{
    private readonly SubagentManager _manager;
    private string _channel = "cli";
    private string _chatID = "direct";

    public SubagentTool(SubagentManager manager) => _manager = manager;

    public string Name => "subagent";
    public string Description => "Execute a subagent task synchronously and return the result. Use this for delegating specific tasks to an independent agent instance.";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("task", "string", "The task for subagent to complete", true),
        ("label", "string", "Optional short label for the task", false));

    public void SetContext(string channel, string chatID)
    {
        _channel = channel;
        _chatID = chatID;
    }

    public async Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var task = ToolHelpers.GetString(args, "task");
        if (string.IsNullOrEmpty(task))
            return ToolResult.Error("task is required");

        var label = ToolHelpers.GetString(args, "label");

        try
        {
            var result = await _manager.RunSyncAsync(task, label, _channel, _chatID, ct);

            var labelStr = string.IsNullOrEmpty(label) ? "(unnamed)" : label;
            var llmContent = $"Subagent task completed:\nLabel: {labelStr}\nIterations: {result.Iterations}\nResult: {result.Content}";

            var userContent = result.Content;
            if (userContent.Length > 500)
                userContent = userContent[..500] + "...";

            return ToolResult.WithUserContent(llmContent, userContent);
        }
        catch (Exception ex)
        {
            return ToolResult.Error($"Subagent execution failed: {ex.Message}");
        }
    }
}
