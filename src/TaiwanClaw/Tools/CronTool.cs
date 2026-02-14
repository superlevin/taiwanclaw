using TaiwanClaw.Cron;

namespace TaiwanClaw.Tools;

public class CronTool : ITool
{
    private readonly CronService _cronService;

    public CronTool(string storePath)
    {
        _cronService = new CronService(storePath);
    }

    public string Name => "cron";
    public string Description => "Schedule reminders and recurring tasks. Use this to set up timed prompts.";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("action", "string", "Action: add, list, remove, enable, disable", true),
        ("message", "string", "Message/prompt for the scheduled task (for add)", false),
        ("at_seconds", "integer", "Schedule one-time execution after N seconds (for add)", false),
        ("every_seconds", "integer", "Schedule recurring execution every N seconds (for add)", false),
        ("cron_expr", "string", "Cron expression for scheduling (for add)", false),
        ("job_id", "string", "Job ID (for remove/enable/disable)", false),
        ("deliver", "boolean", "Whether to deliver result to user (for add)", false));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var action = ToolHelpers.GetString(args, "action").ToLowerInvariant();

        return action switch
        {
            "add" => Task.FromResult(AddJob(args)),
            "list" => Task.FromResult(ListJobs()),
            "remove" => Task.FromResult(RemoveJob(args)),
            "enable" => Task.FromResult(EnableJob(args, true)),
            "disable" => Task.FromResult(EnableJob(args, false)),
            _ => Task.FromResult(ToolResult.Error($"Unknown cron action: {action}. Use: add, list, remove, enable, disable"))
        };
    }

    private ToolResult AddJob(Dictionary<string, object?> args)
    {
        var message = ToolHelpers.GetString(args, "message");
        if (string.IsNullOrEmpty(message))
            return ToolResult.Error("message is required for add action");

        var atSeconds = ToolHelpers.GetInt(args, "at_seconds", 0);
        var everySeconds = ToolHelpers.GetInt(args, "every_seconds", 0);
        var cronExpr = ToolHelpers.GetString(args, "cron_expr");
        var deliver = ToolHelpers.GetBool(args, "deliver", false);

        CronSchedule schedule;
        if (atSeconds > 0)
        {
            schedule = new CronSchedule { Kind = "at", AtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + atSeconds * 1000L };
        }
        else if (everySeconds > 0)
        {
            schedule = new CronSchedule { Kind = "every", EveryMs = everySeconds * 1000L };
        }
        else if (!string.IsNullOrEmpty(cronExpr))
        {
            schedule = new CronSchedule { Kind = "cron", Expr = cronExpr };
        }
        else
        {
            return ToolResult.Error("Specify at_seconds, every_seconds, or cron_expr");
        }

        var job = _cronService.AddJob(
            name: $"agent-{DateTime.Now:HHmmss}",
            schedule: schedule,
            message: message,
            deliver: deliver,
            deleteAfterRun: atSeconds > 0);

        return ToolResult.Success($"Scheduled job '{job.Name}' ({job.ID}), next run: {job.State.NextRunAtMs}");
    }

    private ToolResult ListJobs()
    {
        var jobs = _cronService.ListJobs(true);
        if (jobs.Count == 0)
            return ToolResult.Success("No scheduled jobs.");

        var lines = jobs.Select(j =>
        {
            var sched = j.Schedule.Kind == "every" && j.Schedule.EveryMs.HasValue
                ? $"every {j.Schedule.EveryMs.Value / 1000}s"
                : j.Schedule.Kind == "at" && j.Schedule.AtMs.HasValue
                    ? $"at {DateTimeOffset.FromUnixTimeMilliseconds(j.Schedule.AtMs.Value):HH:mm:ss}"
                    : j.Schedule.Expr;
            return $"- {j.Name} ({j.ID}) - {sched} [{(j.Enabled ? "enabled" : "disabled")}]";
        });

        return ToolResult.Success("Scheduled jobs:\n" + string.Join('\n', lines));
    }

    private ToolResult RemoveJob(Dictionary<string, object?> args)
    {
        var jobId = ToolHelpers.GetString(args, "job_id");
        if (string.IsNullOrEmpty(jobId))
            return ToolResult.Error("job_id is required for remove action");

        return _cronService.RemoveJob(jobId)
            ? ToolResult.Success($"Removed job {jobId}")
            : ToolResult.Error($"Job {jobId} not found");
    }

    private ToolResult EnableJob(Dictionary<string, object?> args, bool enabled)
    {
        var jobId = ToolHelpers.GetString(args, "job_id");
        if (string.IsNullOrEmpty(jobId))
            return ToolResult.Error("job_id is required");

        var job = _cronService.EnableJob(jobId, enabled);
        return job != null
            ? ToolResult.Success($"Job {jobId} {(enabled ? "enabled" : "disabled")}")
            : ToolResult.Error($"Job {jobId} not found");
    }
}
