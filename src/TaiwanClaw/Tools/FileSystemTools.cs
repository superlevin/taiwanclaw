namespace TaiwanClaw.Tools;

public abstract class SandboxedTool
{
    protected readonly string Workspace;
    protected readonly bool Restrict;

    protected SandboxedTool(string workspace, bool restrict)
    {
        Workspace = Path.GetFullPath(workspace);
        Restrict = restrict;
    }

    protected bool IsPathAllowed(string path)
    {
        if (!Restrict) return true;
        var full = Path.GetFullPath(path);
        // Ensure workspace ends with separator to prevent sibling dir bypass
        // e.g. Workspace="C:\foo" must not allow "C:\foobar\secret.txt"
        var workspaceWithSep = Workspace.EndsWith(Path.DirectorySeparatorChar)
            ? Workspace
            : Workspace + Path.DirectorySeparatorChar;
        return full.Equals(Workspace, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(workspaceWithSep, StringComparison.OrdinalIgnoreCase);
    }

    protected string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
        return Path.GetFullPath(Path.Combine(Workspace, path));
    }
}

public class ReadFileTool : SandboxedTool, ITool
{
    public ReadFileTool(string workspace, bool restrict) : base(workspace, restrict) { }
    public string Name => "read_file";
    public string Description => "Read the contents of a file";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("path", "string", "Path to file", true),
        ("offset", "integer", "Line number to start from (0-based)", false),
        ("limit", "integer", "Number of lines to read", false));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var path = ResolvePath(ToolHelpers.GetString(args, "path"));
        if (!IsPathAllowed(path))
            return Task.FromResult(ToolResult.Error("Path outside workspace"));
        if (!File.Exists(path))
            return Task.FromResult(ToolResult.Error($"File not found: {path}"));

        var lines = File.ReadAllLines(path);
        var offset = ToolHelpers.GetInt(args, "offset", 0);
        var limit = ToolHelpers.GetInt(args, "limit", 0);

        if (offset > 0) lines = lines.Skip(offset).ToArray();
        if (limit > 0) lines = lines.Take(limit).ToArray();

        var content = string.Join('\n', lines.Select((l, i) => $"{offset + i + 1}: {l}"));
        if (content.Length > 50000) content = content[..50000] + "\n... (truncated)";

        return Task.FromResult(ToolResult.Success(content));
    }
}

public class WriteFileTool : SandboxedTool, ITool
{
    public WriteFileTool(string workspace, bool restrict) : base(workspace, restrict) { }
    public string Name => "write_file";
    public string Description => "Write content to a file (creates or overwrites)";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("path", "string", "Path to file", true),
        ("content", "string", "Content to write", true));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var path = ResolvePath(ToolHelpers.GetString(args, "path"));
        if (!IsPathAllowed(path))
            return Task.FromResult(ToolResult.Error("Path outside workspace"));

        var content = ToolHelpers.GetString(args, "content");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);

        return Task.FromResult(ToolResult.Success($"Written {content.Length} chars to {path}"));
    }
}

public class EditFileTool : SandboxedTool, ITool
{
    public EditFileTool(string workspace, bool restrict) : base(workspace, restrict) { }
    public string Name => "edit_file";
    public string Description => "Edit a file by replacing old text with new text";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("path", "string", "Path to file", true),
        ("old_text", "string", "Text to find and replace", true),
        ("new_text", "string", "Replacement text", true));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var path = ResolvePath(ToolHelpers.GetString(args, "path"));
        if (!IsPathAllowed(path))
            return Task.FromResult(ToolResult.Error("Path outside workspace"));
        if (!File.Exists(path))
            return Task.FromResult(ToolResult.Error($"File not found: {path}"));

        var content = File.ReadAllText(path);
        var oldText = ToolHelpers.GetString(args, "old_text");
        var newText = ToolHelpers.GetString(args, "new_text");

        if (!content.Contains(oldText))
            return Task.FromResult(ToolResult.Error("old_text not found in file"));

        var count = CountOccurrences(content, oldText);
        if (count > 1)
            return Task.FromResult(ToolResult.Error($"old_text found {count} times; provide more context to make it unique"));

        content = content.Replace(oldText, newText);
        File.WriteAllText(path, content);
        return Task.FromResult(ToolResult.Success("Edit applied successfully"));
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0) { count++; idx += pattern.Length; }
        return count;
    }
}

public class AppendFileTool : SandboxedTool, ITool
{
    public AppendFileTool(string workspace, bool restrict) : base(workspace, restrict) { }
    public string Name => "append_file";
    public string Description => "Append content to a file";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("path", "string", "Path to file", true),
        ("content", "string", "Content to append", true));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var path = ResolvePath(ToolHelpers.GetString(args, "path"));
        if (!IsPathAllowed(path))
            return Task.FromResult(ToolResult.Error("Path outside workspace"));

        var content = ToolHelpers.GetString(args, "content");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.AppendAllText(path, content);
        return Task.FromResult(ToolResult.Success($"Appended {content.Length} chars to {path}"));
    }
}

public class ListDirTool : SandboxedTool, ITool
{
    public ListDirTool(string workspace, bool restrict) : base(workspace, restrict) { }
    public string Name => "list_dir";
    public string Description => "List contents of a directory";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("path", "string", "Directory path (default: workspace root)", false));

    public Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var pathArg = ToolHelpers.GetString(args, "path");
        var path = string.IsNullOrEmpty(pathArg) ? Workspace : ResolvePath(pathArg);
        if (!IsPathAllowed(path))
            return Task.FromResult(ToolResult.Error("Path outside workspace"));
        if (!Directory.Exists(path))
            return Task.FromResult(ToolResult.Error($"Directory not found: {path}"));

        var entries = new List<string>();
        foreach (var dir in Directory.GetDirectories(path))
            entries.Add($"[DIR]  {Path.GetFileName(dir)}/");
        foreach (var file in Directory.GetFiles(path))
        {
            var info = new FileInfo(file);
            entries.Add($"[FILE] {info.Name} ({info.Length} bytes)");
        }

        return Task.FromResult(ToolResult.Success(string.Join('\n', entries)));
    }
}
