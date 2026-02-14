using System.Runtime.InteropServices;
using System.Text;
using TaiwanClaw.Providers;
using TaiwanClaw.Skills;
using TaiwanClaw.Tools;

namespace TaiwanClaw.Agent;

public class ContextBuilder
{
    private readonly string _workspace;
    private readonly SkillsLoader _skillsLoader;
    private readonly MemoryStore _memory;
    private ToolRegistry? _tools;

    public ContextBuilder(string workspace)
    {
        _workspace = workspace;
        _skillsLoader = new SkillsLoader(workspace);
        _memory = new MemoryStore(workspace);
    }

    public void SetToolsRegistry(ToolRegistry registry) => _tools = registry;

    public string BuildSystemPrompt()
    {
        var parts = new List<string> { GetIdentity() };

        var bootstrap = LoadBootstrapFiles();
        if (!string.IsNullOrEmpty(bootstrap)) parts.Add(bootstrap);

        var skillsSummary = _skillsLoader.BuildSkillsSummary();
        if (!string.IsNullOrEmpty(skillsSummary))
            parts.Add($"# Skills\n\nThe following skills extend your capabilities. To use a skill, read its SKILL.md file using the read_file tool.\n\n{skillsSummary}");

        var memory = _memory.GetMemoryContext();
        if (!string.IsNullOrEmpty(memory))
            parts.Add($"# Memory\n\n{memory}");

        return string.Join("\n\n---\n\n", parts);
    }

    public List<LLMMessage> BuildMessages(
        List<LLMMessage> history,
        string summary,
        string currentMessage,
        string channel,
        string chatID)
    {
        var messages = new List<LLMMessage>();
        var systemPrompt = BuildSystemPrompt();

        if (!string.IsNullOrEmpty(channel) && !string.IsNullOrEmpty(chatID))
            systemPrompt += $"\n\n## Current Session\nChannel: {channel}\nChat ID: {chatID}";

        if (!string.IsNullOrEmpty(summary))
            systemPrompt += $"\n\n## Summary of Previous Conversation\n\n{summary}";

        // Remove orphaned tool messages at start of history
        while (history.Count > 0 && history[0].Role == "tool")
            history.RemoveAt(0);

        messages.Add(new LLMMessage { Role = "system", Content = systemPrompt });
        messages.AddRange(history);
        messages.Add(new LLMMessage { Role = "user", Content = currentMessage });

        return messages;
    }

    public SkillsInfo GetSkillsInfo()
    {
        var skills = _skillsLoader.ListSkills();
        return new SkillsInfo
        {
            Total = skills.Count,
            Available = skills.Count,
            Names = skills.Select(s => s.Name).ToList()
        };
    }

    private string GetIdentity()
    {
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm (dddd)");
        var workspacePath = Path.GetFullPath(_workspace);
        var runtime = $"{RuntimeInformation.OSDescription}, .NET {Environment.Version}";
        var toolsSection = BuildToolsSection();

        return $"""
            # taiwanclaw 🦀

            You are taiwanclaw, a helpful AI assistant.

            ## Current Time
            {now}

            ## Runtime
            {runtime}

            ## Workspace
            Your workspace is at: {workspacePath}
            - Memory: {workspacePath}/memory/MEMORY.md
            - Skills: {workspacePath}/skills/<skill-name>/SKILL.md

            {toolsSection}

            ## Important Rules

            1. **ALWAYS use tools** - When you need to perform an action, you MUST call the appropriate tool.
            2. **Be helpful and accurate** - When using tools, briefly explain what you're doing.
            3. **Memory** - When remembering something, write to {workspacePath}/memory/MEMORY.md
            """;
    }

    private string BuildToolsSection()
    {
        if (_tools == null) return "";
        var summaries = _tools.GetSummaries();
        if (summaries.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("## Available Tools\n");
        sb.AppendLine("**CRITICAL**: You MUST use tools to perform actions.\n");
        sb.AppendLine("You have access to the following tools:\n");
        foreach (var s in summaries) sb.AppendLine(s);
        return sb.ToString();
    }

    private string LoadBootstrapFiles()
    {
        var files = new[] { "AGENTS.md", "SOUL.md", "USER.md", "IDENTITY.md" };
        var sb = new StringBuilder();

        foreach (var filename in files)
        {
            var path = Path.Combine(_workspace, filename);
            if (File.Exists(path))
            {
                var content = File.ReadAllText(path);
                sb.AppendLine($"## {filename}\n");
                sb.AppendLine(content);
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }
}

public class SkillsInfo
{
    public int Total { get; set; }
    public int Available { get; set; }
    public List<string> Names { get; set; } = new();
}
