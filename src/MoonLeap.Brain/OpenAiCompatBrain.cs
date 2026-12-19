using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain;

/// <summary>
/// A brain behind an OpenAI-compatible <c>/chat/completions</c> endpoint: Ollama, LM Studio, llama-server, Groq, OpenAI,
/// OpenRouter, Gemini's OpenAI endpoint, or a custom server. <paramref name="baseUrl"/> includes the version path, e.g.
/// "http://127.0.0.1:11434/v1" or "https://api.groq.com/openai/v1".
/// </summary>
public sealed class OpenAiCompatBrain(BrainProvider provider, BrainTier tier, string baseUrl, string model, string? apiKey, HttpClient http, TimeSpan timeout) : IBrain
{
    private readonly string _baseUrl = baseUrl ?? throw new ArgumentNullException(nameof(baseUrl));
    private readonly string? _apiKey = apiKey;
    private readonly HttpClient _http = http ?? throw new ArgumentNullException(nameof(http));
    private readonly TimeSpan _timeout = BrainArgs.CheckTimeout(timeout);

    public BrainProvider Provider { get; } = provider;
    public string Model { get; } = model ?? throw new ArgumentNullException(nameof(model));
    public BrainTier Tier { get; } = tier;

    private string Who => Provider.ToString();

    public async Task<BrainReply> CompleteAsync(BrainRequest request, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        using var message = Prepare(request, stream: false, out var key);
        var body = await BrainHttp.SendForBodyAsync(_http, message, key, _timeout, Who, ct).ConfigureAwait(false);
        var reply = BrainHttp.Parse(body, BrainJsonContext.Default.OpenAiChatResponse, Who);
        if (reply.Error is { } error) throw BrainHttp.Bad(Who, "the server returned an error: " + BrainHttp.ErrorText(error, key));
        var text = reply.Choices is [var first, ..] ? first.Message?.Content : null;
        if (text is null) throw BrainHttp.Bad(Who, "the reply had no message content.");
        return new BrainReply(text, reply.Usage?.PromptTokens ?? 0, reply.Usage?.CompletionTokens ?? 0, started.Elapsed, Provider, Model);
    }

    public async IAsyncEnumerable<string> StreamAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        using var message = Prepare(request, stream: true, out var key);
        using var sse = await SseReader.OpenAsync(_http, message, key, _timeout, Who, ct).ConfigureAwait(false);
        var finished = false;
        while (true)
        {
            var next = await sse.ReadAsync().ConfigureAwait(false);
            if (next is not { } evt)
            {
                // No [DONE]: accept only if the server said the answer was finished (some servers end without the sentinel).
                if (!finished) throw BrainHttp.Bad(Who, "the reply stream ended early.");
                yield break;
            }
            var data = evt.Data.Trim();
            if (data.Length == 0) continue;
            if (data == "[DONE]") yield break;
            var chunk = BrainHttp.Parse(data, BrainJsonContext.Default.OpenAiChatResponse, Who);
            if (chunk.Error is { } error) throw BrainHttp.Bad(Who, "the server returned an error: " + BrainHttp.ErrorText(error, key));
            if (chunk.Choices is not [var choice, ..]) continue; // e.g. a usage-only chunk
            if (choice.FinishReason is not null) finished = true;
            if (choice.Delta?.Content is { Length: > 0 } piece) yield return piece;
        }
    }

    /// <summary>GET {baseUrl}/models: the ids the server offers, sorted.</summary>
    public static async Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? apiKey, HttpClient http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        const string who = "Model list";
        var key = BrainHttp.NormalizeKey(apiKey, who);
        var uri = BrainHttp.Endpoint(baseUrl, "models", key, who);
        using var message = new HttpRequestMessage(HttpMethod.Get, uri);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (key is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var body = await BrainHttp.SendForBodyAsync(http, message, key, BrainHttp.ListTimeout, who, ct).ConfigureAwait(false);
        var list = BrainHttp.Parse(body, BrainJsonContext.Default.ModelList, who);
        if (list.Data is null) throw BrainHttp.Bad(who, "the reply had no model list.");
        return list.Data.Select(m => m.Id).OfType<string>().Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private HttpRequestMessage Prepare(BrainRequest request, bool stream, out string? key)
    {
        BrainArgs.CheckRequest(request);
        key = BrainHttp.NormalizeKey(_apiKey, Who);
        if (string.IsNullOrWhiteSpace(Model)) throw new BrainException(BrainFailure.NotConfigured, $"{Who}: no model is chosen.");
        var uri = BrainHttp.Endpoint(_baseUrl, "chat/completions", key, Who);
        var payload = new OpenAiChatRequest
        {
            Model = Model,
            Messages = request.Messages.Select(BrainArgs.ToOpenAiWire).ToList(),
            MaxTokens = request.MaxTokens,
            Temperature = request.Temperature,
            Stop = request.Stop is { Count: > 0 } stop ? [.. stop] : null,
            Stream = stream,
            // Local servers (Ollama, LM Studio, llama.cpp) accept "none" to skip thinking; some cloud APIs reject the field, so it is not sent there.
            ReasoningEffort = Tier == BrainTier.Local && !request.Think ? "none" : null,
        };
        var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = BrainHttp.JsonBody(payload, BrainJsonContext.Default.OpenAiChatRequest) };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(stream ? "text/event-stream" : "application/json"));
        if (key is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return message;
    }
}

internal static class BrainArgs
{
    internal static TimeSpan CheckTimeout(TimeSpan timeout) =>
        timeout > TimeSpan.Zero || timeout == Timeout.InfiniteTimeSpan ? timeout : throw new ArgumentOutOfRangeException(nameof(timeout), "The timeout must be positive.");

    internal static void CheckRequest(BrainRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages is null || request.Messages.Count == 0) throw new ArgumentException("A request needs at least one message.", nameof(request));
        if (request.MaxTokens <= 0) throw new ArgumentOutOfRangeException(nameof(request), "MaxTokens must be positive.");
        long imageBytes = 0;
        foreach (var m in request.Messages)
        {
            if (m?.Images is not { Count: > 0 } images) continue;
            if (!string.Equals(m.Role?.Trim(), "user", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Images may only be sent with a user message.", nameof(request));
            foreach (var image in images)
            {
                if (image is null || !BrainImage.IsSupportedType(image.MediaType)) throw new ArgumentException("An image must be JPEG, PNG or WebP.", nameof(request));
                if (image.Data is not { Length: > 0 }) throw new ArgumentException("An image has no data.", nameof(request));
                imageBytes += image.Data.Length;
            }
        }
        if (imageBytes > BrainImage.MaxBytes)
            throw new ArgumentException($"The images are too large ({imageBytes / 1024} KB; at most {BrainImage.MaxBytes / 1024} KB).", nameof(request));
    }

    /// <summary>OpenAI-compatible: images (as data: URLs) first, then the text.</summary>
    internal static WireMessage ToOpenAiWire(BrainMessage m) => new()
    {
        Role = m.Role,
        Content = m.Content,
        Parts = m.Images is { Count: > 0 } images
            ? [.. images.Select(i => new WirePart { Type = "image_url", ImageUrl = new WireImageUrl { Url = $"data:{i.MediaType};base64,{Convert.ToBase64String(i.Data)}" } }),
               new WirePart { Type = "text", Text = m.Content }]
            : null,
    };

    /// <summary>Anthropic Messages: image blocks first (as the API recommends), then the text.</summary>
    internal static WireMessage ToAnthropicWire(BrainMessage m) => new()
    {
        Role = m.Role.Trim().ToLowerInvariant(),
        Content = m.Content,
        Parts = m.Images is { Count: > 0 } images
            ? [.. images.Select(i => new WirePart { Type = "image", Source = new WireImageSource { MediaType = i.MediaType, Data = Convert.ToBase64String(i.Data) } }),
               new WirePart { Type = "text", Text = m.Content }]
            : null,
    };
}
