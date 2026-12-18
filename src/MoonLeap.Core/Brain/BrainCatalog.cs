using System.Net;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Brain;

/// <summary>What MoonLeap knows about each brain provider: where it lives, whether it needs a key, and which address is safe to call.</summary>
public static class BrainCatalog
{
    /// <summary>
    /// What <see cref="Resolve"/> returns as the address of the built-in brain. It is deliberately not a URL (it fails
    /// <see cref="IsSafeBaseUrl"/> and every HTTP client), so nothing is ever sent to it: the host swaps it for the address of the
    /// llama-server it starts on demand.
    /// </summary>
    public const string BuiltInAddress = "builtin";

    /// <summary>
    /// Where the provider runs. Custom is Cloud here, because its address is unknown: ask with
    /// <see cref="TierOf(BrainProvider, string)"/> once the address is known.
    /// </summary>
    public static BrainTier TierOf(BrainProvider p) => p switch
    {
        BrainProvider.Ollama or BrainProvider.LmStudio or BrainProvider.LlamaServer or BrainProvider.BuiltIn => BrainTier.Local,
        _ => BrainTier.Cloud,
    };

    /// <summary>
    /// Where the provider really runs, given the address it will be called at. Cloud providers are always Cloud. Local servers and
    /// Custom are Local only when the address is on this PC (loopback); pointed anywhere else, the words leave the PC, so they are Cloud
    /// and get the cloud rules (Allow cloud, the budget, privacy apps). An empty address means the provider's default.
    /// The built-in brain is always Local: MoonLeap starts it itself, on 127.0.0.1, whatever address is passed.
    /// </summary>
    public static BrainTier TierOf(BrainProvider p, string baseUrl)
    {
        if (p == BrainProvider.BuiltIn) return BrainTier.Local;
        if (p is not (BrainProvider.Ollama or BrainProvider.LmStudio or BrainProvider.LlamaServer or BrainProvider.Custom)) return BrainTier.Cloud;
        var url = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl(p) : baseUrl.Trim();
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsLoopbackHost(uri) ? BrainTier.Local : BrainTier.Cloud;
    }

    /// <summary>The provider's OpenAI-compatible root (the "/v1" level). Empty for Custom (the user must give one) and for the
    /// built-in brain (its port is picked each time it starts).</summary>
    public static string DefaultBaseUrl(BrainProvider p) => p switch
    {
        BrainProvider.Ollama => "http://127.0.0.1:11434/v1",
        BrainProvider.LmStudio => "http://127.0.0.1:1234/v1",
        BrainProvider.LlamaServer => "http://127.0.0.1:8080/v1",
        BrainProvider.Groq => "https://api.groq.com/openai/v1",
        BrainProvider.OpenAI => "https://api.openai.com/v1",
        BrainProvider.OpenRouter => "https://openrouter.ai/api/v1",
        BrainProvider.Gemini => "https://generativelanguage.googleapis.com/v1beta/openai",
        BrainProvider.Anthropic => "https://api.anthropic.com/v1",
        _ => "",
    };

    /// <summary>The model used when the user has not picked one. Empty when the user must pick from the provider's model list.</summary>
    public static string DefaultModel(BrainProvider p) => p switch
    {
        BrainProvider.Anthropic => "claude-haiku-5-5",
        _ => "",
    };

    public static string DisplayName(BrainProvider p) => p switch
    {
        BrainProvider.Ollama => "Ollama",
        BrainProvider.LmStudio => "LM Studio",
        BrainProvider.LlamaServer => "llama.cpp server",
        BrainProvider.Groq => "Groq",
        BrainProvider.OpenAI => "OpenAI",
        BrainProvider.OpenRouter => "OpenRouter",
        BrainProvider.Gemini => "Google Gemini",
        BrainProvider.Anthropic => "Anthropic (Claude)",
        BrainProvider.Custom => "Custom (OpenAI-compatible)",
        BrainProvider.BuiltIn => "Built-in (MoonLeap)",
        _ => p.ToString(),
    };

    /// <summary>Whether an API key is required. Local servers need none; for Custom a key is optional.</summary>
    public static bool NeedsKey(BrainProvider p) => p is BrainProvider.Groq or BrainProvider.OpenAI or BrainProvider.OpenRouter or BrainProvider.Gemini or BrainProvider.Anthropic;

    /// <summary>Whether the provider speaks Anthropic's Messages API rather than the OpenAI chat API.</summary>
    public static bool UsesAnthropicApi(BrainProvider p) => p == BrainProvider.Anthropic;

    /// <summary>
    /// The effective base URL (no trailing slash) and model for a provider: the user's choice from settings, else the defaults.
    /// Null when the address is missing (Custom with none) or not safe (see <see cref="IsSafeBaseUrl"/>). The model may be empty:
    /// the user has not picked one and the provider has no default. The built-in brain resolves to (<see cref="BuiltInAddress"/>,
    /// <see cref="BrainSettings.BuiltInModel"/>); its Providers entry, if any, is ignored.
    /// </summary>
    public static (string BaseUrl, string Model)? Resolve(BrainSettings settings, BrainProvider p)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (p == BrainProvider.BuiltIn) return (BuiltInAddress, (settings.BuiltInModel ?? "").Trim());
        var chosen = (settings.Providers ?? []).LastOrDefault(s => s is not null && s.Provider == p);
        var url = chosen?.BaseUrl?.Trim() is { Length: > 0 } u ? u : DefaultBaseUrl(p);
        var model = chosen?.Model?.Trim() is { Length: > 0 } m ? m : DefaultModel(p);
        if (!IsSafeBaseUrl(url)) return null;
        return (url.TrimEnd('/'), model);
    }

    /// <summary>
    /// Whether MoonLeap may send words (and keys) to this address: an absolute http or https URL with no user name or password in it,
    /// and https unless the host is this PC (127.0.0.1, ::1, localhost). No query or fragment: it is a base to add paths to.
    /// </summary>
    public static bool IsSafeBaseUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (uri.UserInfo.Length > 0 || uri.Host.Length == 0) return false;
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0) return false;
        return uri.Scheme == Uri.UriSchemeHttps || IsLoopbackHost(uri);
    }

    private static bool IsLoopbackHost(Uri uri)
    {
        var host = uri.Host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }
}
