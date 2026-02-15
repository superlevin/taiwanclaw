using System.Text.Json;
using Cronos;

namespace TaiwanClaw.Cron;

public class CronJob
{
    public string ID { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Message { get; set; } = "";
    public CronSchedule Schedule { get; set; } = new();
    public bool Enabled { get; set; } = true;
    public CronJobState State { get; set; } = new();
    public bool Deliver { get; set; }
    public string Channel { get; set; } = "";
    public string To { get; set; } = "";
    public bool DeleteAfterRun { get; set; }
    public long CreatedAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long UpdatedAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public class CronSchedule
{
    public string Kind { get; set; } = ""; // "at", "every", or "cron"
    public long? AtMs { get; set; }        // One-time: absolute timestamp ms
    public long? EveryMs { get; set; }     // Recurring: interval ms
    public string Expr { get; set; } = ""; // Cron expression
    public string TZ { get; set; } = "";   // Timezone
}

public class CronJobState
{
    public long? NextRunAtMs { get; set; }
}

public class CronService : IDisposable
{
    private readonly string _storePath;
    private List<CronJob> _jobs = new();
    private Timer? _timer;
    private Func<CronJob, Task<string>>? _onJob;

    public CronService(string storePath)
    {
        _storePath = storePath;
        LoadJobs();
    }

    public void SetOnJob(Func<CronJob, Task<string>> handler) => _onJob = handler;

    public void Start()
    {
        _timer?.Dispose();
        _timer = new Timer(async _ => await Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public CronJob AddJob(string name, CronSchedule schedule, string message,
        bool deliver = false, string channel = "", string to = "", bool deleteAfterRun = false)
    {
        var job = new CronJob
        {
            Name = name,
            Message = message,
            Schedule = schedule,
            Deliver = deliver,
            Channel = channel,
            To = to,
            DeleteAfterRun = deleteAfterRun
        };
        ComputeNextRun(job);
        _jobs.Add(job);
        SaveJobs();
        return job;
    }

    public bool RemoveJob(string id)
    {
        var removed = _jobs.RemoveAll(j => j.ID == id) > 0;
        if (removed) SaveJobs();
        return removed;
    }

    public CronJob? EnableJob(string id, bool enabled)
    {
        var job = _jobs.FirstOrDefault(j => j.ID == id);
        if (job != null)
        {
            job.Enabled = enabled;
            if (enabled) ComputeNextRun(job);
            SaveJobs();
        }
        return job;
    }

    public List<CronJob> ListJobs(bool includeDisabled = false)
        => includeDisabled ? _jobs.ToList() : _jobs.Where(j => j.Enabled).ToList();

    public Dictionary<string, object> Status()
    {
        return new Dictionary<string, object>
        {
            ["total"] = _jobs.Count,
            ["enabled"] = _jobs.Count(j => j.Enabled),
            ["running"] = _timer != null
        };
    }

    private async Task Tick()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var toRemove = new List<string>();

        foreach (var job in _jobs.Where(j => j.Enabled))
        {
            if (job.State.NextRunAtMs.HasValue && now >= job.State.NextRunAtMs.Value)
            {
                try
                {
                    if (_onJob != null)
                        await _onJob(job);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[cron] Job '{job.Name}' failed: {ex.Message}");
                }

                if (job.DeleteAfterRun)
                {
                    toRemove.Add(job.ID);
                }
                else
                {
                    ComputeNextRun(job);
                    job.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                }
            }
        }

        if (toRemove.Count > 0)
            _jobs.RemoveAll(j => toRemove.Contains(j.ID));

        SaveJobs();
    }

    private void ComputeNextRun(CronJob job)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        switch (job.Schedule.Kind)
        {
            case "at" when job.Schedule.AtMs.HasValue:
                job.State.NextRunAtMs = job.Schedule.AtMs.Value;
                break;

            case "every" when job.Schedule.EveryMs.HasValue:
                job.State.NextRunAtMs = now + job.Schedule.EveryMs.Value;
                break;

            case "cron" when !string.IsNullOrEmpty(job.Schedule.Expr):
                try
                {
                    var tz = string.IsNullOrEmpty(job.Schedule.TZ)
                        ? TimeZoneInfo.Local
                        : TimeZoneInfo.FindSystemTimeZoneById(job.Schedule.TZ);
                    var expr = CronExpression.Parse(job.Schedule.Expr);
                    var next = expr.GetNextOccurrence(DateTimeOffset.UtcNow, tz);
                    job.State.NextRunAtMs = next?.ToUnixTimeMilliseconds();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[cron] Failed to parse cron expression '{job.Schedule.Expr}' for job '{job.Name}': {ex.Message}");
                    job.State.NextRunAtMs = now + 3600_000; // fallback: 1 hour
                }
                break;
        }
    }

    private void LoadJobs()
    {
        if (File.Exists(_storePath))
        {
            try
            {
                var json = File.ReadAllText(_storePath);
                _jobs = JsonSerializer.Deserialize<List<CronJob>>(json) ?? new();
            }
            catch (Exception ex) { Console.Error.WriteLine($"[cron] Failed to load jobs from {_storePath}: {ex.Message}"); _jobs = new(); }
        }
    }

    private void SaveJobs()
    {
        var dir = Path.GetDirectoryName(_storePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(_jobs, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_storePath, json);
    }

    public void Dispose() => Stop();
}
