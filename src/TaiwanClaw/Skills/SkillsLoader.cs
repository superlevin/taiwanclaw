using System.Text;

namespace TaiwanClaw.Skills;

public record SkillInfo(string Name, string Description, string Source, string Path);

public class SkillsLoader
{
    private readonly string _workspaceSkillsDir;
    private readonly string _globalSkillsDir;

    public SkillsLoader(string workspace)
    {
        _workspaceSkillsDir = System.IO.Path.Combine(workspace, "skills");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _globalSkillsDir = System.IO.Path.Combine(home, ".taiwanclaw", "skills");
    }

    public List<SkillInfo> ListSkills()
    {
        var skills = new Dictionary<string, SkillInfo>();

        // Global skills (lower priority)
        LoadSkillsFromDir(_globalSkillsDir, "global", skills);

        // Workspace skills (higher priority, override global)
        LoadSkillsFromDir(_workspaceSkillsDir, "workspace", skills);

        return skills.Values.ToList();
    }

    private static void LoadSkillsFromDir(string dir, string source, Dictionary<string, SkillInfo> skills)
    {
        if (!Directory.Exists(dir)) return;

        foreach (var subDir in Directory.GetDirectories(dir))
        {
            var skillMd = System.IO.Path.Combine(subDir, "SKILL.md");
            if (!File.Exists(skillMd)) continue;

            var name = System.IO.Path.GetFileName(subDir);
            var metadata = ExtractMetadata(skillMd);
            var desc = metadata.Description ?? ExtractDescription(skillMd);

            skills[name] = new SkillInfo(
                metadata.Name ?? name,
                desc,
                source,
                subDir);
        }
    }

    public string? LoadSkill(string name)
    {
        // Try workspace first
        var path = System.IO.Path.Combine(_workspaceSkillsDir, name, "SKILL.md");
        if (File.Exists(path)) return StripFrontmatter(File.ReadAllText(path));

        // Then global
        path = System.IO.Path.Combine(_globalSkillsDir, name, "SKILL.md");
        if (File.Exists(path)) return StripFrontmatter(File.ReadAllText(path));

        return null;
    }

    public string LoadSkillsForContext(IEnumerable<string> skillNames)
    {
        var sb = new StringBuilder();
        foreach (var name in skillNames)
        {
            var content = LoadSkill(name);
            if (content != null)
            {
                sb.AppendLine($"## Skill: {name}\n");
                sb.AppendLine(content);
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    public string BuildSkillsSummary()
    {
        var skills = ListSkills();
        if (skills.Count == 0) return "";

        var sb = new StringBuilder();
        foreach (var s in skills)
        {
            sb.AppendLine($"- **{s.Name}**: {s.Description}");
            sb.AppendLine($"  Path: {s.Path}/SKILL.md");
        }
        return sb.ToString();
    }

    private static SkillMetadata ExtractMetadata(string skillMdPath)
    {
        try
        {
            var content = File.ReadAllText(skillMdPath);
            var frontmatter = ExtractFrontmatter(content);
            if (frontmatter != null)
            {
                var parsed = ParseSimpleYaml(frontmatter);
                return new SkillMetadata
                {
                    Name = parsed.GetValueOrDefault("name"),
                    Description = parsed.GetValueOrDefault("description")
                };
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"[skills] Failed to extract metadata from {skillMdPath}: {ex.Message}"); }
        return new SkillMetadata();
    }

    private static string ExtractDescription(string skillMdPath)
    {
        try
        {
            var lines = File.ReadLines(skillMdPath).Take(10);
            bool pastFrontmatter = false;
            bool inFrontmatter = false;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (!pastFrontmatter && trimmed == "---")
                {
                    inFrontmatter = !inFrontmatter;
                    if (!inFrontmatter) pastFrontmatter = true;
                    continue;
                }
                if (inFrontmatter) continue;

                if (trimmed.Length > 0 && !trimmed.StartsWith('#') && !trimmed.StartsWith("---"))
                    return trimmed;
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"[skills] Failed to extract description: {ex.Message}"); }
        return "No description";
    }

    private static string? ExtractFrontmatter(string content)
    {
        if (!content.StartsWith("---")) return null;
        var end = content.IndexOf("---", 3, StringComparison.Ordinal);
        if (end < 0) return null;
        return content[3..end].Trim();
    }

    private static string StripFrontmatter(string content)
    {
        if (!content.StartsWith("---")) return content;
        var end = content.IndexOf("---", 3, StringComparison.Ordinal);
        if (end < 0) return content;
        return content[(end + 3)..].TrimStart();
    }

    private static Dictionary<string, string> ParseSimpleYaml(string content)
    {
        var result = new Dictionary<string, string>();
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim();
            var colonIdx = trimmed.IndexOf(':');
            if (colonIdx > 0)
            {
                var key = trimmed[..colonIdx].Trim();
                var value = trimmed[(colonIdx + 1)..].Trim().Trim('"', '\'');
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(value))
                    result[key] = value;
            }
        }
        return result;
    }
}

internal class SkillMetadata
{
    public string? Name { get; set; }
    public string? Description { get; set; }
}
