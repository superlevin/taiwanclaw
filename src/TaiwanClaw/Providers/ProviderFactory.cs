using TaiwanClaw.Config;

namespace TaiwanClaw.Providers;

public static class ProviderFactory
{
    public static ILLMProvider Create(AppConfig cfg)
    {
        var model = cfg.Agents.Defaults.Model;
        var providerName = cfg.Agents.Defaults.Provider.ToLowerInvariant();
        var lowerModel = model.ToLowerInvariant();

        string apiKey = "", apiBase = "";
        string? proxy = null;

        // 1. Explicit provider config
        if (!string.IsNullOrEmpty(providerName))
        {
            (apiKey, apiBase, proxy) = providerName switch
            {
                "openai" or "gpt" => (cfg.Providers.OpenAI.ApiKey, cfg.Providers.OpenAI.ApiBase.DefaultIfEmpty("https://api.openai.com/v1"), cfg.Providers.OpenAI.Proxy),
                "anthropic" or "claude" => (cfg.Providers.Anthropic.ApiKey, cfg.Providers.Anthropic.ApiBase.DefaultIfEmpty("https://api.anthropic.com/v1"), cfg.Providers.Anthropic.Proxy),
                "openrouter" => (cfg.Providers.OpenRouter.ApiKey, cfg.Providers.OpenRouter.ApiBase.DefaultIfEmpty("https://openrouter.ai/api/v1"), cfg.Providers.OpenRouter.Proxy),
                "zhipu" or "glm" => (cfg.Providers.Zhipu.ApiKey, cfg.Providers.Zhipu.ApiBase.DefaultIfEmpty("https://open.bigmodel.cn/api/paas/v4"), cfg.Providers.Zhipu.Proxy),
                "gemini" or "google" => (cfg.Providers.Gemini.ApiKey, cfg.Providers.Gemini.ApiBase.DefaultIfEmpty("https://generativelanguage.googleapis.com/v1beta"), cfg.Providers.Gemini.Proxy),
                "groq" => (cfg.Providers.Groq.ApiKey, cfg.Providers.Groq.ApiBase.DefaultIfEmpty("https://api.groq.com/openai/v1"), cfg.Providers.Groq.Proxy),
                "deepseek" => (cfg.Providers.DeepSeek.ApiKey, cfg.Providers.DeepSeek.ApiBase.DefaultIfEmpty("https://api.deepseek.com/v1"), cfg.Providers.DeepSeek.Proxy),
                "vllm" => (cfg.Providers.VLLM.ApiKey, cfg.Providers.VLLM.ApiBase, cfg.Providers.VLLM.Proxy),
                _ => ("", "", (string?)null)
            };
        }

        // 2. Auto-detect from model name
        if (string.IsNullOrEmpty(apiKey) && string.IsNullOrEmpty(apiBase))
        {
            if (HasPrefix(model, "openrouter/", "anthropic/", "openai/", "meta-llama/", "deepseek/", "google/") && !string.IsNullOrEmpty(cfg.Providers.OpenRouter.ApiKey))
            {
                apiKey = cfg.Providers.OpenRouter.ApiKey;
                apiBase = cfg.Providers.OpenRouter.ApiBase.DefaultIfEmpty("https://openrouter.ai/api/v1");
                proxy = cfg.Providers.OpenRouter.Proxy;
            }
            else if (lowerModel.Contains("claude") && !string.IsNullOrEmpty(cfg.Providers.Anthropic.ApiKey))
            {
                apiKey = cfg.Providers.Anthropic.ApiKey;
                apiBase = cfg.Providers.Anthropic.ApiBase.DefaultIfEmpty("https://api.anthropic.com/v1");
                proxy = cfg.Providers.Anthropic.Proxy;
            }
            else if (lowerModel.Contains("gpt") && !string.IsNullOrEmpty(cfg.Providers.OpenAI.ApiKey))
            {
                apiKey = cfg.Providers.OpenAI.ApiKey;
                apiBase = cfg.Providers.OpenAI.ApiBase.DefaultIfEmpty("https://api.openai.com/v1");
                proxy = cfg.Providers.OpenAI.Proxy;
            }
            else if (lowerModel.Contains("gemini") && !string.IsNullOrEmpty(cfg.Providers.Gemini.ApiKey))
            {
                apiKey = cfg.Providers.Gemini.ApiKey;
                apiBase = cfg.Providers.Gemini.ApiBase.DefaultIfEmpty("https://generativelanguage.googleapis.com/v1beta");
                proxy = cfg.Providers.Gemini.Proxy;
            }
            else if ((lowerModel.Contains("glm") || lowerModel.Contains("zhipu")) && !string.IsNullOrEmpty(cfg.Providers.Zhipu.ApiKey))
            {
                apiKey = cfg.Providers.Zhipu.ApiKey;
                apiBase = cfg.Providers.Zhipu.ApiBase.DefaultIfEmpty("https://open.bigmodel.cn/api/paas/v4");
                proxy = cfg.Providers.Zhipu.Proxy;
            }
            else if (!string.IsNullOrEmpty(cfg.Providers.OpenRouter.ApiKey))
            {
                // Fallback to OpenRouter
                apiKey = cfg.Providers.OpenRouter.ApiKey;
                apiBase = cfg.Providers.OpenRouter.ApiBase.DefaultIfEmpty("https://openrouter.ai/api/v1");
                proxy = cfg.Providers.OpenRouter.Proxy;
            }
        }

        if (string.IsNullOrEmpty(apiKey))
            throw new InvalidOperationException($"No API key configured for model: {model}");
        if (string.IsNullOrEmpty(apiBase))
            throw new InvalidOperationException($"No API base configured for model: {model}");

        return new HttpProvider(apiKey, apiBase, proxy);
    }

    private static bool HasPrefix(string model, params string[] prefixes)
        => prefixes.Any(p => model.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}

internal static class StringExtensions
{
    public static string DefaultIfEmpty(this string value, string defaultValue)
        => string.IsNullOrEmpty(value) ? defaultValue : value;
}
