using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaiwanClaw.Providers;

public class HttpProvider : ILLMProvider
{
    private readonly string _apiKey;
    private readonly string _apiBase;
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public HttpProvider(string apiKey, string apiBase, string? proxy = null)
    {
        _apiKey = apiKey;
        _apiBase = apiBase.TrimEnd('/');

        var handler = new HttpClientHandler();
        if (!string.IsNullOrEmpty(proxy))
            handler.Proxy = new WebProxy(proxy);

        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
    }

    public async Task<LLMResponse> ChatAsync(
        IReadOnlyList<LLMMessage> messages,
        IReadOnlyList<ToolDefinition>? tools,
        string model,
        Dictionary<string, object?>? options = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiBase))
            throw new InvalidOperationException("API base not configured");

        // Strip provider prefix from model name
        var slashIdx = model.IndexOf('/');
        if (slashIdx >= 0)
        {
            var prefix = model[..slashIdx];
            if (prefix is "moonshot" or "nvidia")
                model = model[(slashIdx + 1)..];
        }

        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = messages
        };

        if (tools is { Count: > 0 })
        {
            body["tools"] = tools;
            body["tool_choice"] = "auto";
        }

        var maxTokens = 8192;
        var temperature = 0.7;
        if (options != null)
        {
            if (options.TryGetValue("max_tokens", out var mt) && mt is int mtVal) maxTokens = mtVal;
            if (options.TryGetValue("temperature", out var t) && t is double tVal) temperature = tVal;
        }

        var lowerModel = model.ToLowerInvariant();
        if (lowerModel.Contains("glm") || lowerModel.Contains("o1"))
            body["max_completion_tokens"] = maxTokens;
        else
            body["max_tokens"] = maxTokens;

        if (lowerModel.Contains("kimi") && lowerModel.Contains("k2"))
            body["temperature"] = 1.0;
        else
            body["temperature"] = temperature;

        var jsonData = JsonSerializer.Serialize(body, JsonOpts);
        var request = new HttpRequestMessage(HttpMethod.Post, $"{_apiBase}/chat/completions")
        {
            Content = new StringContent(jsonData, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrEmpty(_apiKey))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _http.SendAsync(request, ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"API request failed:\n  Status: {(int)response.StatusCode}\n  Body:   {responseBody}");

        return ParseResponse(responseBody);
    }

    private static LLMResponse ParseResponse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var result = new LLMResponse();

        if (root.TryGetProperty("usage", out var usage))
        {
            result.Usage = new UsageInfo
            {
                PromptTokens = usage.TryGetProperty("prompt_tokens", out var pt) ? pt.GetInt32() : 0,
                CompletionTokens = usage.TryGetProperty("completion_tokens", out var ct2) ? ct2.GetInt32() : 0,
                TotalTokens = usage.TryGetProperty("total_tokens", out var tt) ? tt.GetInt32() : 0
            };
        }

        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            result.FinishReason = "stop";
            return result;
        }

        var choice = choices[0];
        if (choice.TryGetProperty("finish_reason", out var fr))
            result.FinishReason = fr.GetString() ?? "stop";

        if (!choice.TryGetProperty("message", out var message))
        {
            result.FinishReason = "stop";
            return result;
        }
        if (message.TryGetProperty("content", out var content))
            result.Content = content.GetString() ?? "";

        if (message.TryGetProperty("tool_calls", out var toolCalls))
        {
            foreach (var tc in toolCalls.EnumerateArray())
            {
                var toolCall = new LLMToolCall
                {
                    ID = tc.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                    Type = tc.TryGetProperty("type", out var type) ? type.GetString() ?? "function" : "function"
                };

                if (tc.TryGetProperty("function", out var fn))
                {
                    var name = fn.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var argsStr = fn.TryGetProperty("arguments", out var a) ? a.GetString() ?? "{}" : "{}";

                    toolCall.Name = name;
                    toolCall.Function = new LLMFunctionCall { Name = name, Arguments = argsStr };

                    try
                    {
                        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(argsStr, JsonOpts);
                        if (args != null)
                        {
                            // JsonElement → primitive conversion
                            toolCall.Arguments = ConvertJsonElements(args);
                        }
                    }
                    catch
                    {
                        toolCall.Arguments = new Dictionary<string, object?> { ["raw"] = argsStr };
                    }
                }

                result.ToolCalls.Add(toolCall);
            }
        }

        return result;
    }

    private static Dictionary<string, object?> ConvertJsonElements(Dictionary<string, object?> raw)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (key, value) in raw)
        {
            result[key] = ConvertValue(value);
        }
        return result;
    }

    private static object? ConvertValue(object? value)
    {
        if (value is JsonElement je)
        {
            return je.ValueKind switch
            {
                JsonValueKind.String => je.GetString(),
                JsonValueKind.Number => je.TryGetInt64(out var l) ? l : je.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                JsonValueKind.Array => je.EnumerateArray().Select(e => ConvertValue(e)).ToList(),
                JsonValueKind.Object => je.EnumerateObject().ToDictionary(p => p.Name, p => ConvertValue(p.Value)),
                _ => je.GetRawText()
            };
        }
        return value;
    }

    public string GetDefaultModel() => "";
}
