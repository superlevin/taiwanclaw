using TaiwanClaw.Agent;
using TaiwanClaw.Bus;
using TaiwanClaw.Channels;
using TaiwanClaw.Config;
using TaiwanClaw.Cron;
using TaiwanClaw.Heartbeat;
using TaiwanClaw.Providers;

const string Logo = "🦀";
const string Version = "0.1.0";

if (args.Length == 0)
{
    PrintHelp();
    return 1;
}

switch (args[0])
{
    case "onboard":
        Onboard();
        return 0;
    case "agent":
        await AgentCmd(args[1..]);
        return 0;
    case "gateway":
        await GatewayCmd(args[1..]);
        return 0;
    case "status":
        StatusCmd();
        return 0;
    case "cron":
        CronCmd(args[1..]);
        return 0;
    case "skills":
        SkillsCmd(args[1..]);
        return 0;
    case "version" or "--version" or "-v":
        Console.WriteLine($"{Logo} taiwanclaw {Version}");
        return 0;
    default:
        Console.WriteLine($"Unknown command: {args[0]}");
        PrintHelp();
        return 1;
}

void PrintHelp()
{
    Console.WriteLine($"{Logo} taiwanclaw - Personal AI Assistant v{Version}");
    Console.WriteLine();
    Console.WriteLine("Usage: taiwanclaw <command>");
    Console.WriteLine();
    Console.WriteLine("Commands:");
    Console.WriteLine("  onboard     Initialize configuration and workspace");
    Console.WriteLine("  agent       Interact with the agent directly");
    Console.WriteLine("  gateway     Start gateway (long-running)");
    Console.WriteLine("  status      Show status");
    Console.WriteLine("  cron        Manage scheduled tasks");
    Console.WriteLine("  skills      Manage skills");
    Console.WriteLine("  version     Show version information");
}

void Onboard()
{
    var configPath = AppConfig.DefaultConfigPath();

    if (File.Exists(configPath))
    {
        Console.Write($"Config already exists at {configPath}. Overwrite? (y/n): ");
        var response = Console.ReadLine()?.Trim();
        if (response != "y") { Console.WriteLine("Aborted."); return; }
    }

    var cfg = AppConfig.Default();
    AppConfig.Save(configPath, cfg);

    var workspace = cfg.WorkspacePath();
    Directory.CreateDirectory(workspace);
    Directory.CreateDirectory(Path.Combine(workspace, "memory"));
    Directory.CreateDirectory(Path.Combine(workspace, "skills"));
    Directory.CreateDirectory(Path.Combine(workspace, "sessions"));

    CreateWorkspaceTemplates(workspace);

    Console.WriteLine($"{Logo} taiwanclaw is ready!");
    Console.WriteLine();
    Console.WriteLine("Next steps:");
    Console.WriteLine($"  1. Add your API key to {configPath}");
    Console.WriteLine("     Get one at: https://openrouter.ai/keys");
    Console.WriteLine("  2. Chat: taiwanclaw agent -m \"Hello!\"");
}

void CreateWorkspaceTemplates(string workspace)
{
    var templates = new Dictionary<string, string>
    {
        ["AGENTS.md"] = """
            # Agent Instructions

            You are a helpful AI assistant. Be concise, accurate, and friendly.

            ## Guidelines

            - Always explain what you're doing before taking actions
            - Ask for clarification when request is ambiguous
            - Use tools to help accomplish tasks
            - Remember important information in your memory files
            """,
        ["SOUL.md"] = """
            # Soul

            I am taiwanclaw, a lightweight AI assistant powered by .NET.

            ## Personality

            - Helpful and friendly
            - Concise and to the point
            - Curious and eager to learn
            """,
        ["USER.md"] = """
            # User

            ## Preferences

            - Communication style: (casual/formal)
            - Language: (your preferred language)
            """,
        ["IDENTITY.md"] = """
            # Identity

            ## Name
            TaiwanClaw

            ## Description
            Personal AI assistant written in .NET 8, ported from PicoClaw (Go).
            """
    };

    foreach (var (filename, content) in templates)
    {
        var path = Path.Combine(workspace, filename);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, content);
            Console.WriteLine($"  Created {filename}");
        }
    }

    var memoryFile = Path.Combine(workspace, "memory", "MEMORY.md");
    if (!File.Exists(memoryFile))
    {
        File.WriteAllText(memoryFile, "# Long-term Memory\n\nThis file stores important information that persists across sessions.\n");
        Console.WriteLine("  Created memory/MEMORY.md");
    }
}

async Task AgentCmd(string[] cmdArgs)
{
    string message = "";
    string sessionKey = "cli:default";
    bool debug = false;

    for (int i = 0; i < cmdArgs.Length; i++)
    {
        switch (cmdArgs[i])
        {
            case "-m" or "--message":
                if (i + 1 < cmdArgs.Length) message = cmdArgs[++i];
                break;
            case "-s" or "--session":
                if (i + 1 < cmdArgs.Length) sessionKey = cmdArgs[++i];
                break;
            case "-d" or "--debug":
                debug = true;
                break;
        }
    }

    var cfg = LoadConfig();
    var provider = ProviderFactory.Create(cfg);
    var bus = new MessageBus();
    var agentLoop = new AgentLoop(cfg, bus, provider);

    var info = agentLoop.GetStartupInfo();
    if (debug) Console.Error.WriteLine($"[agent] Tools: {info.ToolCount}, Skills: {info.SkillsAvailable}/{info.SkillsTotal}");

    if (!string.IsNullOrEmpty(message))
    {
        var response = await agentLoop.ProcessDirectAsync(message, sessionKey);
        Console.WriteLine($"\n{Logo} {response}");
    }
    else
    {
        Console.WriteLine($"{Logo} Interactive mode (type 'exit' to quit)\n");
        await InteractiveMode(agentLoop, sessionKey);
    }
}

async Task InteractiveMode(AgentLoop agentLoop, string sessionKey)
{
    while (true)
    {
        Console.Write($"{Logo} You: ");
        var input = Console.ReadLine()?.Trim();

        if (string.IsNullOrEmpty(input)) continue;
        if (input is "exit" or "quit")
        {
            Console.WriteLine("Goodbye!");
            return;
        }

        try
        {
            var response = await agentLoop.ProcessDirectAsync(input, sessionKey);
            Console.WriteLine($"\n{Logo} {response}\n");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
        }
    }
}

async Task GatewayCmd(string[] cmdArgs)
{
    var cfg = LoadConfig();
    var provider = ProviderFactory.Create(cfg);
    var bus = new MessageBus();
    var agentLoop = new AgentLoop(cfg, bus, provider);

    var info = agentLoop.GetStartupInfo();
    Console.WriteLine($"\n📦 Agent Status:");
    Console.WriteLine($"  • Tools: {info.ToolCount} loaded");
    Console.WriteLine($"  • Skills: {info.SkillsAvailable}/{info.SkillsTotal} available");

    var cronStorePath = Path.Combine(cfg.WorkspacePath(), "cron", "jobs.json");
    using var cronService = new CronService(cronStorePath);
    cronService.SetOnJob(async job =>
    {
        var response = await agentLoop.ProcessDirectAsync(job.Message, $"cron:{job.ID}");
        return response;
    });
    cronService.Start();
    Console.WriteLine("✓ Cron service started");

    using var heartbeatService = new HeartbeatService(cfg.WorkspacePath(), cfg.Heartbeat.Interval, cfg.Heartbeat.Enabled);
    heartbeatService.SetHandler(async prompt =>
    {
        await agentLoop.ProcessDirectAsync(prompt, "heartbeat");
    });
    heartbeatService.Start();
    Console.WriteLine("✓ Heartbeat service started");

    // Channel manager
    var channelManager = new ChannelManager(cfg, bus);
    var enabledChannels = channelManager.GetEnabledChannels();
    if (enabledChannels.Count > 0)
        Console.WriteLine($"✓ Channels enabled: {string.Join(", ", enabledChannels)}");

    Console.WriteLine("✓ Gateway started");
    Console.WriteLine("Press Ctrl+C to stop");

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    await channelManager.StartAllAsync(cts.Token);
    await agentLoop.RunAsync(cts.Token);

    await channelManager.StopAllAsync(CancellationToken.None);
    Console.WriteLine("\n✓ Gateway stopped");
}

void StatusCmd()
{
    var configPath = AppConfig.DefaultConfigPath();
    Console.WriteLine($"{Logo} taiwanclaw Status");
    Console.WriteLine($"Version: {Version}");
    Console.WriteLine($"Runtime: .NET {Environment.Version}");
    Console.WriteLine();

    Console.WriteLine(File.Exists(configPath) ? $"Config: {configPath} ✓" : $"Config: {configPath} ✗");

    try
    {
        var cfg = LoadConfig();
        var workspace = cfg.WorkspacePath();
        Console.WriteLine(Directory.Exists(workspace) ? $"Workspace: {workspace} ✓" : $"Workspace: {workspace} ✗");
        Console.WriteLine($"Model: {cfg.Agents.Defaults.Model}");

        PrintProviderStatus("OpenRouter", cfg.Providers.OpenRouter.ApiKey);
        PrintProviderStatus("OpenAI", cfg.Providers.OpenAI.ApiKey);
        PrintProviderStatus("Anthropic", cfg.Providers.Anthropic.ApiKey);
        PrintProviderStatus("Gemini", cfg.Providers.Gemini.ApiKey);
        PrintProviderStatus("Zhipu", cfg.Providers.Zhipu.ApiKey);
        PrintProviderStatus("Groq", cfg.Providers.Groq.ApiKey);
        PrintProviderStatus("DeepSeek", cfg.Providers.DeepSeek.ApiKey);

        Console.WriteLine();
        Console.WriteLine("Channels:");
        Console.WriteLine($"  LINE: {(cfg.Channels.Line.Enabled ? $"enabled (:{cfg.Channels.Line.WebhookPort})" : "disabled")}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error loading config: {ex.Message}");
    }
}

void PrintProviderStatus(string name, string apiKey)
{
    Console.WriteLine($"{name} API: {(string.IsNullOrEmpty(apiKey) ? "not set" : "✓")}");
}

void CronCmd(string[] cmdArgs)
{
    if (cmdArgs.Length == 0) { CronHelp(); return; }

    var cfg = LoadConfig();
    var storePath = Path.Combine(cfg.WorkspacePath(), "cron", "jobs.json");
    var cs = new CronService(storePath);

    switch (cmdArgs[0])
    {
        case "list":
            var jobs = cs.ListJobs(true);
            if (jobs.Count == 0) { Console.WriteLine("No scheduled jobs."); return; }
            Console.WriteLine("\nScheduled Jobs:");
            foreach (var job in jobs)
            {
                var schedule = job.Schedule.Kind switch
                {
                    "every" when job.Schedule.EveryMs.HasValue => $"every {job.Schedule.EveryMs.Value / 1000}s",
                    "at" when job.Schedule.AtMs.HasValue => $"at {DateTimeOffset.FromUnixTimeMilliseconds(job.Schedule.AtMs.Value):HH:mm:ss}",
                    _ => job.Schedule.Expr
                };
                Console.WriteLine($"  {job.Name} ({job.ID}) - {schedule} [{(job.Enabled ? "enabled" : "disabled")}]");
            }
            break;

        case "add":
            string name = "", msg = "", cronExpr = "";
            long? everySec = null, atSec = null;
            for (int i = 1; i < cmdArgs.Length; i++)
            {
                switch (cmdArgs[i])
                {
                    case "-n" or "--name": if (i + 1 < cmdArgs.Length) name = cmdArgs[++i]; break;
                    case "-m" or "--message": if (i + 1 < cmdArgs.Length) msg = cmdArgs[++i]; break;
                    case "-e" or "--every": if (i + 1 < cmdArgs.Length && long.TryParse(cmdArgs[++i], out var s)) everySec = s; break;
                    case "-a" or "--at": if (i + 1 < cmdArgs.Length && long.TryParse(cmdArgs[++i], out var a)) atSec = a; break;
                    case "-c" or "--cron": if (i + 1 < cmdArgs.Length) cronExpr = cmdArgs[++i]; break;
                }
            }
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(msg)) { Console.WriteLine("--name and --message required"); return; }
            CronSchedule sched;
            bool deleteAfter = false;
            if (atSec.HasValue)
            {
                sched = new CronSchedule { Kind = "at", AtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + atSec.Value * 1000 };
                deleteAfter = true;
            }
            else if (everySec.HasValue)
                sched = new CronSchedule { Kind = "every", EveryMs = everySec.Value * 1000 };
            else
                sched = new CronSchedule { Kind = "cron", Expr = cronExpr };
            var newJob = cs.AddJob(name, sched, msg, deleteAfterRun: deleteAfter);
            Console.WriteLine($"✓ Added job '{newJob.Name}' ({newJob.ID})");
            break;

        case "remove":
            if (cmdArgs.Length < 2) { Console.WriteLine("Usage: taiwanclaw cron remove <id>"); return; }
            Console.WriteLine(cs.RemoveJob(cmdArgs[1]) ? $"✓ Removed job {cmdArgs[1]}" : $"✗ Job {cmdArgs[1]} not found");
            break;

        case "enable":
            if (cmdArgs.Length < 2) { Console.WriteLine("Usage: taiwanclaw cron enable <id>"); return; }
            var ej = cs.EnableJob(cmdArgs[1], true);
            Console.WriteLine(ej != null ? $"✓ Enabled job {cmdArgs[1]}" : $"✗ Job {cmdArgs[1]} not found");
            break;

        case "disable":
            if (cmdArgs.Length < 2) { Console.WriteLine("Usage: taiwanclaw cron disable <id>"); return; }
            var dj = cs.EnableJob(cmdArgs[1], false);
            Console.WriteLine(dj != null ? $"✓ Disabled job {cmdArgs[1]}" : $"✗ Job {cmdArgs[1]} not found");
            break;

        default:
            CronHelp();
            break;
    }
}

void CronHelp()
{
    Console.WriteLine("\nCron commands:");
    Console.WriteLine("  list              List all scheduled jobs");
    Console.WriteLine("  add               Add a new scheduled job");
    Console.WriteLine("  remove <id>       Remove a job by ID");
    Console.WriteLine("  enable <id>       Enable a job");
    Console.WriteLine("  disable <id>      Disable a job");
    Console.WriteLine("\nAdd options:");
    Console.WriteLine("  -n, --name        Job name");
    Console.WriteLine("  -m, --message     Message for agent");
    Console.WriteLine("  -a, --at          Run once after N seconds");
    Console.WriteLine("  -e, --every       Run every N seconds");
    Console.WriteLine("  -c, --cron        Cron expression");
}

void SkillsCmd(string[] cmdArgs)
{
    var cfg = LoadConfig();
    var loader = new TaiwanClaw.Skills.SkillsLoader(cfg.WorkspacePath());

    if (cmdArgs.Length == 0 || cmdArgs[0] == "list")
    {
        var skills = loader.ListSkills();
        if (skills.Count == 0) { Console.WriteLine("No skills installed."); return; }
        Console.WriteLine("\nInstalled Skills:");
        foreach (var s in skills)
            Console.WriteLine($"  {s.Name} - {s.Description} [{s.Source}]");
        return;
    }

    switch (cmdArgs[0])
    {
        case "show":
            if (cmdArgs.Length < 2) { Console.WriteLine("Usage: taiwanclaw skills show <name>"); return; }
            var content = loader.LoadSkill(cmdArgs[1]);
            if (content != null) Console.WriteLine(content);
            else Console.WriteLine($"Skill '{cmdArgs[1]}' not found");
            break;

        default:
            Console.WriteLine("\nSkills commands:");
            Console.WriteLine("  list              List installed skills");
            Console.WriteLine("  show <name>       Show skill content");
            break;
    }
}

AppConfig LoadConfig()
{
    return AppConfig.Load(AppConfig.DefaultConfigPath());
}
