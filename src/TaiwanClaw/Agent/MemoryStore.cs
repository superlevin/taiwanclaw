namespace TaiwanClaw.Agent;

public class MemoryStore
{
    private readonly string _workspace;
    private readonly string _memoryDir;
    private readonly string _memoryFile;

    public MemoryStore(string workspace)
    {
        _workspace = workspace;
        _memoryDir = Path.Combine(workspace, "memory");
        _memoryFile = Path.Combine(_memoryDir, "MEMORY.md");
        Directory.CreateDirectory(_memoryDir);
    }

    public string ReadLongTerm()
    {
        try
        {
            return File.Exists(_memoryFile) ? File.ReadAllText(_memoryFile) : "";
        }
        catch (Exception ex) { Console.Error.WriteLine($"[memory] Failed to read long-term memory: {ex.Message}"); return ""; }
    }

    public void WriteLongTerm(string content)
    {
        File.WriteAllText(_memoryFile, content);
    }

    public string ReadToday()
    {
        var todayFile = GetTodayFile();
        try
        {
            return File.Exists(todayFile) ? File.ReadAllText(todayFile) : "";
        }
        catch (Exception ex) { Console.Error.WriteLine($"[memory] Failed to read today's notes: {ex.Message}"); return ""; }
    }

    public void AppendToday(string content)
    {
        var todayFile = GetTodayFile();
        var monthDir = Path.GetDirectoryName(todayFile)!;
        Directory.CreateDirectory(monthDir);

        string existing = "";
        try { if (File.Exists(todayFile)) existing = File.ReadAllText(todayFile); }
        catch (Exception ex) { Console.Error.WriteLine($"[memory] Failed to read existing today file: {ex.Message}"); }

        string newContent;
        if (string.IsNullOrEmpty(existing))
        {
            var header = $"# {DateTime.Now:yyyy-MM-dd}\n\n";
            newContent = header + content;
        }
        else
        {
            newContent = existing + "\n" + content;
        }

        File.WriteAllText(todayFile, newContent);
    }

    public string GetRecentDailyNotes(int days)
    {
        var notes = new List<string>();
        for (int i = 0; i < days; i++)
        {
            var date = DateTime.Now.AddDays(-i);
            var dateStr = date.ToString("yyyyMMdd");
            var monthDir = dateStr[..6];
            var filePath = Path.Combine(_memoryDir, monthDir, dateStr + ".md");

            try
            {
                if (File.Exists(filePath))
                    notes.Add(File.ReadAllText(filePath));
            }
            catch (Exception ex) { Console.Error.WriteLine($"[memory] Failed to read daily note {filePath}: {ex.Message}"); }
        }

        if (notes.Count == 0) return "";
        return string.Join("\n\n---\n\n", notes);
    }

    public string GetMemoryContext()
    {
        var parts = new List<string>();

        var longTerm = ReadLongTerm();
        if (!string.IsNullOrEmpty(longTerm))
        {
            if (longTerm.Length > 4000)
                longTerm = longTerm[..4000] + "\n... (truncated)";
            parts.Add("## Long-term Memory\n\n" + longTerm);
        }

        var recentNotes = GetRecentDailyNotes(3);
        if (!string.IsNullOrEmpty(recentNotes))
            parts.Add("## Recent Daily Notes\n\n" + recentNotes);

        if (parts.Count == 0) return "";
        return string.Join("\n\n---\n\n", parts);
    }

    private string GetTodayFile()
    {
        var today = DateTime.Now.ToString("yyyyMMdd");
        var monthDir = today[..6];
        return Path.Combine(_memoryDir, monthDir, today + ".md");
    }
}
