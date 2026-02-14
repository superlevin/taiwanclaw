using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaiwanClaw.Config;

public class AppConfig
{
    [JsonPropertyName("agents")]
    public AgentsConfig Agents { get; set; } = new();

    [JsonPropertyName("providers")]
    public ProvidersConfig Providers { get; set; } = new();

    [JsonPropertyName("tools")]
    public ToolsConfig Tools { get; set; } = new();

    [JsonPropertyName("heartbeat")]
    public HeartbeatConfig Heartbeat { get; set; } = new();

    [JsonPropertyName("channels")]
    public ChannelsConfig Channels { get; set; } = new();

    [JsonPropertyName("gateway")]
    public GatewayConfig Gateway { get; set; } = new();

    public string WorkspacePath()
    {
        var path = Agents.Defaults.Workspace;
        if (string.IsNullOrEmpty(path)) return DefaultWorkspace();
        if (path.StartsWith('~'))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = Path.Combine(home, path[1..].TrimStart('/', '\\'));
        }
        return Path.GetFullPath(path);
    }

    public static string DefaultConfigPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".taiwanclaw", "config.json");
    }

    private static string DefaultWorkspace()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".taiwanclaw", "workspace");
    }

    public static AppConfig Default() => new()
    {
        Agents = new AgentsConfig
        {
            Defaults = new AgentDefaults
            {
                Workspace = "~/.taiwanclaw/workspace",
                RestrictToWorkspace = true,
                Model = "gpt-4o-mini",
                MaxTokens = 8192,
                Temperature = 0.7,
                MaxToolIterations = 20
            }
        },
        Providers = new ProvidersConfig(),
        Tools = new ToolsConfig
        {
            Web = new WebToolsConfig
            {
                DuckDuckGo = new DuckDuckGoConfig { Enabled = true, MaxResults = 5 }
            }
        },
        Channels = new ChannelsConfig(),
        Heartbeat = new HeartbeatConfig { Enabled = true, Interval = 30 },
        Gateway = new GatewayConfig { Host = "0.0.0.0", Port = 18790 }
    };

    public static AppConfig Load(string path)
    {
        var cfg = Default();
        if (File.Exists(path))
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
            if (loaded != null) cfg = loaded;
        }
        ApplyEnvOverrides(cfg);
        return cfg;
    }

    public static void Save(string path, AppConfig cfg)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(cfg, JsonOpts);
        File.WriteAllText(path, json);
    }

    private static void ApplyEnvOverrides(AppConfig cfg)
    {
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        if (env("TAIWANCLAW_AGENTS_DEFAULTS_MODEL") is string m && m != "")
            cfg.Agents.Defaults.Model = m;
        if (env("TAIWANCLAW_AGENTS_DEFAULTS_WORKSPACE") is string w && w != "")
            cfg.Agents.Defaults.Workspace = w;
        if (env("TAIWANCLAW_CHANNELS_LINE_ENABLED") is string le)
            cfg.Channels.Line.Enabled = le.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (env("TAIWANCLAW_CHANNELS_LINE_CHANNEL_SECRET") is string ls && ls != "")
            cfg.Channels.Line.ChannelSecret = ls;
        if (env("TAIWANCLAW_CHANNELS_LINE_CHANNEL_ACCESS_TOKEN") is string la && la != "")
            cfg.Channels.Line.ChannelAccessToken = la;
        if (env("TAIWANCLAW_CHANNELS_LINE_WEBHOOK_HOST") is string lh && lh != "")
            cfg.Channels.Line.WebhookHost = lh;
        if (env("TAIWANCLAW_CHANNELS_LINE_WEBHOOK_PORT") is string lp && int.TryParse(lp, out var lport))
            cfg.Channels.Line.WebhookPort = lport;
        if (env("TAIWANCLAW_HEARTBEAT_ENABLED") is string he)
            cfg.Heartbeat.Enabled = he.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (env("TAIWANCLAW_HEARTBEAT_INTERVAL") is string hi && int.TryParse(hi, out var interval))
            cfg.Heartbeat.Interval = interval;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

public class AgentsConfig
{
    [JsonPropertyName("defaults")]
    public AgentDefaults Defaults { get; set; } = new();
}

public class AgentDefaults
{
    [JsonPropertyName("workspace")]
    public string Workspace { get; set; } = "~/.taiwanclaw/workspace";

    [JsonPropertyName("restrict_to_workspace")]
    public bool RestrictToWorkspace { get; set; } = true;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "";

    [JsonPropertyName("model")]
    public string Model { get; set; } = "gpt-4o-mini";

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; } = 8192;

    [JsonPropertyName("temperature")]
    public double Temperature { get; set; } = 0.7;

    [JsonPropertyName("context_window")]
    public int ContextWindow { get; set; } = 128000;

    [JsonPropertyName("max_tool_iterations")]
    public int MaxToolIterations { get; set; } = 20;
}

public class ProvidersConfig
{
    [JsonPropertyName("openrouter")]
    public ProviderEntry OpenRouter { get; set; } = new();

    [JsonPropertyName("openai")]
    public ProviderEntry OpenAI { get; set; } = new();

    [JsonPropertyName("anthropic")]
    public ProviderEntry Anthropic { get; set; } = new();

    [JsonPropertyName("zhipu")]
    public ProviderEntry Zhipu { get; set; } = new();

    [JsonPropertyName("gemini")]
    public ProviderEntry Gemini { get; set; } = new();

    [JsonPropertyName("groq")]
    public ProviderEntry Groq { get; set; } = new();

    [JsonPropertyName("deepseek")]
    public ProviderEntry DeepSeek { get; set; } = new();

    [JsonPropertyName("vllm")]
    public ProviderEntry VLLM { get; set; } = new();
}

public class ProviderEntry
{
    [JsonPropertyName("api_key")]
    public string ApiKey { get; set; } = "";

    [JsonPropertyName("api_base")]
    public string ApiBase { get; set; } = "";

    [JsonPropertyName("proxy")]
    public string? Proxy { get; set; }
}

public class ToolsConfig
{
    [JsonPropertyName("web")]
    public WebToolsConfig Web { get; set; } = new();
}

public class WebToolsConfig
{
    [JsonPropertyName("brave")]
    public BraveConfig Brave { get; set; } = new();

    [JsonPropertyName("duckduckgo")]
    public DuckDuckGoConfig DuckDuckGo { get; set; } = new();
}

public class BraveConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("api_key")]
    public string ApiKey { get; set; } = "";

    [JsonPropertyName("max_results")]
    public int MaxResults { get; set; } = 5;
}

public class DuckDuckGoConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("max_results")]
    public int MaxResults { get; set; } = 5;
}

public class HeartbeatConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("interval")]
    public int Interval { get; set; } = 30;
}

public class ChannelsConfig
{
    [JsonPropertyName("line")]
    public LineChannelConfig Line { get; set; } = new();
}

public class LineChannelConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("channel_secret")]
    public string ChannelSecret { get; set; } = "";

    [JsonPropertyName("channel_access_token")]
    public string ChannelAccessToken { get; set; } = "";

    [JsonPropertyName("webhook_host")]
    public string WebhookHost { get; set; } = "localhost";

    [JsonPropertyName("webhook_port")]
    public int WebhookPort { get; set; } = 18791;

    [JsonPropertyName("webhook_path")]
    public string WebhookPath { get; set; } = "/webhook/line";

    [JsonPropertyName("allow_from")]
    public List<string> AllowFrom { get; set; } = new();
}

public class GatewayConfig
{
    [JsonPropertyName("host")]
    public string Host { get; set; } = "0.0.0.0";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 18790;
}
