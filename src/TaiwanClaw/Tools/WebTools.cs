using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TaiwanClaw.Tools;

public class WebSearchTool : ITool
{
    private readonly string? _braveApiKey;
    private readonly bool _braveEnabled;
    private readonly bool _ddgEnabled;
    private readonly int _maxResults;
    private readonly HttpClient _http = new();

    public WebSearchTool(string? braveApiKey, bool braveEnabled, bool ddgEnabled, int maxResults)
    {
        _braveApiKey = braveApiKey;
        _braveEnabled = braveEnabled && !string.IsNullOrEmpty(braveApiKey);
        _ddgEnabled = ddgEnabled;
        _maxResults = maxResults > 0 ? maxResults : 5;
    }

    public string Name => "web_search";
    public string Description => "Search the web using Brave Search or DuckDuckGo";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("query", "string", "Search query", true),
        ("max_results", "integer", "Maximum number of results (default: 5)", false));

    public async Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var query = ToolHelpers.GetString(args, "query");
        if (string.IsNullOrWhiteSpace(query))
            return ToolResult.Error("Query is empty");

        var maxResults = ToolHelpers.GetInt(args, "max_results", _maxResults);

        if (_braveEnabled)
            return await SearchBrave(query, maxResults, ct);
        if (_ddgEnabled)
            return await SearchDuckDuckGo(query, maxResults, ct);

        return ToolResult.Error("No search provider configured. Set brave.api_key or enable duckduckgo in config.");
    }

    private async Task<ToolResult> SearchBrave(string query, int maxResults, CancellationToken ct)
    {
        try
        {
            var url = $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={maxResults}";
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("X-Subscription-Token", _braveApiKey);
            req.Headers.Add("Accept", "application/json");

            var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
                return ToolResult.Error($"Brave Search API error: {resp.StatusCode}");

            using var doc = JsonDocument.Parse(body);
            var results = new List<string>();

            if (doc.RootElement.TryGetProperty("web", out var web) &&
                web.TryGetProperty("results", out var webResults))
            {
                foreach (var r in webResults.EnumerateArray().Take(maxResults))
                {
                    var title = r.TryGetProperty("title", out var t) ? t.GetString() : "";
                    var resultUrl = r.TryGetProperty("url", out var u) ? u.GetString() : "";
                    var desc = r.TryGetProperty("description", out var d) ? d.GetString() : "";
                    results.Add($"**{title}**\n{resultUrl}\n{desc}\n");
                }
            }

            return results.Count > 0
                ? ToolResult.Success($"Search results for \"{query}\":\n\n{string.Join("\n", results)}")
                : ToolResult.Success($"No results found for \"{query}\"");
        }
        catch (Exception ex)
        {
            return ToolResult.Error($"Brave search failed: {ex.Message}");
        }
    }

    private async Task<ToolResult> SearchDuckDuckGo(string query, int maxResults, CancellationToken ct)
    {
        try
        {
            // DuckDuckGo instant answer API (no key required)
            var url = $"https://api.duckduckgo.com/?q={Uri.EscapeDataString(query)}&format=json&no_html=1";
            var body = await _http.GetStringAsync(url, ct);

            using var doc = JsonDocument.Parse(body);
            var results = new List<string>();

            // Abstract
            if (doc.RootElement.TryGetProperty("Abstract", out var abs) && abs.GetString() is string absText && absText.Length > 0)
            {
                var absUrl = doc.RootElement.TryGetProperty("AbstractURL", out var au) ? au.GetString() : "";
                results.Add($"**Summary**\n{absUrl}\n{absText}\n");
            }

            // Related topics
            if (doc.RootElement.TryGetProperty("RelatedTopics", out var topics))
            {
                foreach (var topic in topics.EnumerateArray().Take(maxResults))
                {
                    if (topic.TryGetProperty("Text", out var text) && text.GetString() is string t && t.Length > 0)
                    {
                        var topicUrl = topic.TryGetProperty("FirstURL", out var fu) ? fu.GetString() : "";
                        results.Add($"{topicUrl}\n{t}\n");
                    }
                }
            }

            return results.Count > 0
                ? ToolResult.Success($"DuckDuckGo results for \"{query}\":\n\n{string.Join("\n", results)}")
                : ToolResult.Success($"No instant answers found for \"{query}\". Try a more specific query.");
        }
        catch (Exception ex)
        {
            return ToolResult.Error($"DuckDuckGo search failed: {ex.Message}");
        }
    }
}

public class WebFetchTool : ITool
{
    private readonly int _maxLength;
    private readonly HttpClient _http;

    public WebFetchTool(int maxLength = 50000)
    {
        _maxLength = maxLength;
        _http = new HttpClient();
        _http.DefaultRequestHeaders.Add("User-Agent", "TaiwanClaw/0.1");
    }

    public string Name => "web_fetch";
    public string Description => "Fetch and return the text content of a URL";
    public Dictionary<string, object?> Parameters => ToolHelpers.MakeParams(
        ("url", "string", "URL to fetch", true));

    public async Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct)
    {
        var url = ToolHelpers.GetString(args, "url");
        if (string.IsNullOrWhiteSpace(url))
            return ToolResult.Error("URL is empty");

        try
        {
            var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return ToolResult.Error($"HTTP {(int)response.StatusCode}: {response.ReasonPhrase}");

            var content = await response.Content.ReadAsStringAsync(ct);

            // Strip HTML tags for a rough text extraction
            content = StripHtml(content);

            if (content.Length > _maxLength)
                content = content[.._maxLength] + "\n... (truncated)";

            return ToolResult.Success(content);
        }
        catch (Exception ex)
        {
            return ToolResult.Error($"Fetch failed: {ex.Message}");
        }
    }

    private static string StripHtml(string html)
    {
        // Remove script and style blocks
        html = Regex.Replace(html, @"<(script|style)[^>]*>[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
        // Remove tags
        html = Regex.Replace(html, @"<[^>]+>", " ");
        // Decode entities
        html = WebUtility.HtmlDecode(html);
        // Collapse whitespace
        html = Regex.Replace(html, @"\s+", " ").Trim();
        return html;
    }
}
