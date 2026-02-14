using System.Text.Json;

namespace TaiwanClaw.Tools;

/// <summary>
/// Helper methods for extracting typed values from tool argument dictionaries.
/// LLM tool call arguments arrive as Dictionary&lt;string, object?&gt; with
/// JsonElement values; these helpers handle the conversion.
/// </summary>
public static class ToolHelpers
{
    public static string GetString(Dictionary<string, object?> args, string key, string defaultValue = "")
    {
        if (!args.TryGetValue(key, out var val) || val is null) return defaultValue;
        if (val is string s) return s;
        if (val is JsonElement je && je.ValueKind == JsonValueKind.String) return je.GetString() ?? defaultValue;
        return val.ToString() ?? defaultValue;
    }

    public static int GetInt(Dictionary<string, object?> args, string key, int defaultValue = 0)
    {
        if (!args.TryGetValue(key, out var val) || val is null) return defaultValue;
        if (val is int i) return i;
        if (val is long l) return (int)l;
        if (val is double d) return (int)d;
        if (val is JsonElement je && je.ValueKind == JsonValueKind.Number) return je.GetInt32();
        if (int.TryParse(val.ToString(), out var parsed)) return parsed;
        return defaultValue;
    }

    public static bool GetBool(Dictionary<string, object?> args, string key, bool defaultValue = false)
    {
        if (!args.TryGetValue(key, out var val) || val is null) return defaultValue;
        if (val is bool b) return b;
        if (val is JsonElement je) return je.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => defaultValue
        };
        return defaultValue;
    }

    /// <summary>
    /// Build a standard JSON Schema parameters object for tool definitions.
    /// </summary>
    public static Dictionary<string, object?> MakeParams(params (string name, string type, string desc, bool required)[] props)
    {
        var properties = new Dictionary<string, object?>();
        var required = new List<string>();

        foreach (var (name, type, desc, req) in props)
        {
            properties[name] = new Dictionary<string, object?>
            {
                ["type"] = type,
                ["description"] = desc
            };
            if (req) required.Add(name);
        }

        return new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required
        };
    }
}
