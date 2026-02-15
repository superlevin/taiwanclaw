using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace TaiwanClaw.Tools;

public class ExecTool : SandboxedTool, ITool
{
    private static readonly Regex[] DenyPatterns =
    [
        new(@"\brm\s+-[rf]{1,2}\b", RegexOptions.Compiled),
        new(@"\bdel\s+/[fq]\b", RegexOptions.Compiled),
        new(@"\brmdir\s+/s\b", RegexOptions.Compiled),
        new(@"\b(format|mkfs|diskpart)\b\s", RegexOptions.Compiled),
        new(@"\bdd\s+if=", RegexOptions.Compiled),
        new(@">\s*/dev/sd[a-z]\b", RegexOptions.Compiled),
        new(@"\b(shutdown|reboot|poweroff)\b", RegexOptions.Compiled),
        new(@":\(\)\s*\{.*\};\s*:", RegexOptions.Compiled),
    ];

    private Regex[]? _allowPatterns;

    public ExecTool(string workspace, bool restrict) : base(workspace, restrict) { }

    public string Name => "exec";
    public string Description => "Execute a shell command and return its output. Use with caution.";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("command", "string", "The shell command to execute", true),
        ("working_dir", "string", "Optional working directory for the command", false),
        ("timeout", "integer", "Timeout in seconds (default: 60)", false));

    public void SetAllowPatterns(string[] patterns)
    {
        _allowPatterns = patterns.Select(p => new Regex(p, RegexOptions.Compiled)).ToArray();
    }

    public async Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var command = ToolHelpers.GetString(args, "command");
        var timeout = ToolHelpers.GetInt(args, "timeout", 60);
        var workingDir = ToolHelpers.GetString(args, "working_dir");

        if (string.IsNullOrWhiteSpace(command))
            return ToolResult.Error("Command is empty");

        // Resolve working directory
        var cwd = Workspace;
        if (!string.IsNullOrEmpty(workingDir))
        {
            cwd = ResolvePath(workingDir);
            if (!IsPathAllowed(cwd))
                return ToolResult.Error("Working directory is outside workspace");
        }

        // Safety guard
        var guardError = GuardCommand(command, cwd);
        if (!string.IsNullOrEmpty(guardError))
            return ToolResult.Error(guardError);

        try
        {
            // Use -EncodedCommand to avoid shell escaping issues with special characters
            var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encodedCommand}",
                WorkingDirectory = cwd,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = new Process { StartInfo = psi };
            process.Start();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(timeout));

            // Read stdout and stderr in parallel to avoid deadlock
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(stdoutTask, stderrTask);

            await process.WaitForExitAsync(cts.Token);

            var stdout = stdoutTask.Result;
            var stderr = stderrTask.Result;

            var output = stdout;
            if (!string.IsNullOrEmpty(stderr))
                output += $"\nSTDERR:\n{stderr}";

            if (string.IsNullOrEmpty(output))
                output = "(no output)";

            if (output.Length > 10000)
                output = output[..10000] + $"\n... (truncated, {output.Length - 10000} more chars)";

            if (process.ExitCode != 0)
                return ToolResult.Error($"Exit code: {process.ExitCode}\n{output}");

            return ToolResult.Success(output);
        }
        catch (OperationCanceledException)
        {
            return ToolResult.Error($"Command timed out after {timeout}s");
        }
        catch (Exception ex)
        {
            return ToolResult.Error($"Failed to execute command: {ex.Message}");
        }
    }

    private string GuardCommand(string command, string cwd)
    {
        var lower = command.ToLowerInvariant();

        // Check deny patterns (regex-based)
        foreach (var pattern in DenyPatterns)
        {
            if (pattern.IsMatch(lower))
                return "Command blocked by safety guard (dangerous pattern detected)";
        }

        // Check allow patterns if configured
        if (_allowPatterns is { Length: > 0 })
        {
            if (!_allowPatterns.Any(p => p.IsMatch(lower)))
                return "Command blocked by safety guard (not in allowlist)";
        }

        // Workspace restriction: block path traversal and out-of-workspace paths
        if (Restrict)
        {
            if (command.Contains(@"..\") || command.Contains("../"))
                return "Command blocked by safety guard (path traversal detected)";

            var cwdPath = Path.GetFullPath(cwd);
            var pathPattern = new Regex(@"[A-Za-z]:\\[^\\\""']+|/[^\s\""']+");
            var matches = pathPattern.Matches(command);

            foreach (Match match in matches)
            {
                try
                {
                    var absPath = Path.GetFullPath(match.Value);
                    var rel = Path.GetRelativePath(cwdPath, absPath);
                    if (rel.StartsWith(".."))
                        return "Command blocked by safety guard (path outside working dir)";
                }
                catch
                {
                    // Skip invalid paths
                }
            }
        }

        return "";
    }
}
