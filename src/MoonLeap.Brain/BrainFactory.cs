using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain;

/// <summary>Picks the HTTP dialect for a provider: Anthropic's Messages API, or OpenAI-compatible chat completions for everything else.</summary>
public static class BrainFactory
{
    public static IBrain Create(BrainProvider provider, BrainTier tier, string baseUrl, string model, string? apiKey, HttpClient http, TimeSpan timeout) =>
        provider == BrainProvider.Anthropic
            ? new AnthropicBrain(tier, baseUrl, model, apiKey, http, timeout)
            : new OpenAiCompatBrain(provider, tier, baseUrl, model, apiKey, http, timeout);

    public static Task<IReadOnlyList<string>> ListModelsAsync(BrainProvider provider, string baseUrl, string? apiKey, HttpClient http, CancellationToken ct) =>
        provider == BrainProvider.Anthropic
            ? AnthropicBrain.ListModelsAsync(baseUrl, apiKey, http, ct)
            : OpenAiCompatBrain.ListModelsAsync(baseUrl, apiKey, http, ct);
}
