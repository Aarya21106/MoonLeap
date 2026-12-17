using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain;

/// <summary>
/// A brain behind Anthropic's Messages API (<c>{baseUrl}/messages</c>, baseUrl like "https://api.anthropic.com/v1").
/// System-role messages become the top-level "system" field; only user/assistant turns go in "messages".
/// </summary>
public sealed class AnthropicBrain(BrainTier tier, string baseUrl, string model, string? apiKey, HttpClient http, TimeSpan timeout) : IBrain
{
    internal const string ApiVersion = "2023-06-01";

    private readonly string _baseUrl = baseUrl ?? throw new ArgumentNullException(nameof(baseUrl));
    private readonly string? _apiKey = apiKey;
    private readonly HttpClient _http = http ?? throw new ArgumentNullException(nameof(http));
    private readonly TimeSpan _timeout = BrainArgs.CheckTimeout(timeout);

    public BrainProvider Provider => BrainProvider.Anthropic;
    public string Model { get; } = model ?? throw new ArgumentNullException(nameof(model));
    public BrainTier Tier { get; } = tier;

    private const string Who = nameof(BrainProvider.Anthropic);

    public async Task<BrainReply> CompleteAsync(BrainRequest request, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        using var message = Prepare(request, stream: false, out var key);
        var body = await BrainHttp.SendForBodyAsync(_http, message, key, _timeout, Who, ct).ConfigureAwait(false);
        var reply = BrainHttp.Parse(body, BrainJsonContext.Default.AnthropicResponse, Who);
        if (reply.Error is { } error) throw BrainHttp.Bad(Who, "the server returned an error: " + BrainHttp.ErrorText(error, key));
        if (reply.Content is null) throw BrainHttp.Bad(Who, "the reply had no content.");
        var text = new StringBuilder();
        foreach (var block in reply.Content)
            if (block.Type == "text" && block.Text is not null) text.Append(block.Text);
        return new BrainReply(text.ToString(), reply.Usage?.InputTokens ?? 0, reply.Usage?.OutputTokens ?? 0, started.Elapsed, Provider, Model);
    }

    public async IAsyncEnumerable<string> StreamAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        using var message = Prepare(request, stream: true, out var key);
        using var sse = await SseReader.OpenAsync(_http, message, key, _timeout, Who, ct).ConfigureAwait(false);
        var stopReasonSeen = false;
        while (true)
        {
            var next = await sse.ReadAsync().ConfigureAwait(false);
            if (next is not { } evt)
            {
                if (!stopReasonSeen) throw BrainHttp.Bad(Who, "the reply stream ended early.");
                yield break;
            }
            if (string.IsNullOrWhiteSpace(evt.Data)) continue;
            var e = BrainHttp.Parse(evt.Data, BrainJsonContext.Default.AnthropicEvent, Who);
            switch (e.Type ?? evt.Name)
            {
                case "content_block_delta" when e.Delta is { Type: "text_delta", Text: { Length: > 0 } piece }:
                    yield return piece;
                    break;
                case "message_delta" when e.Delta?.StopReason is not null:
                    stopReasonSeen = true;
                    break;
                case "message_stop":
                    yield break;
                case "error":
                    throw StreamError(e, key);
                // message_start, content_block_start/stop, ping, and anything new: nothing to yield.
            }
        }
    }

    /// <summary>GET {baseUrl}/models with the Anthropic headers: the ids in the order the API gives (newest first).</summary>
    public static async Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? apiKey, HttpClient http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        var key = BrainHttp.NormalizeKey(apiKey, Who) ?? throw new BrainException(BrainFailure.NotConfigured, $"{Who}: no API key is set.");
        var uri = BrainHttp.Endpoint(baseUrl, "models?limit=1000", key, Who);
        using var message = new HttpRequestMessage(HttpMethod.Get, uri);
        AddHeaders(message, key, "application/json");
        var body = await BrainHttp.SendForBodyAsync(http, message, key, BrainHttp.ListTimeout, Who, ct).ConfigureAwait(false);
        var list = BrainHttp.Parse(body, BrainJsonContext.Default.ModelList, Who);
        if (list.Data is null) throw BrainHttp.Bad(Who, "the reply had no model list.");
        return list.Data.Select(m => m.Id).OfType<string>().Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
    }

    private static BrainException StreamError(AnthropicEvent e, string? key)
    {
        var kind = e.Error is { ValueKind: System.Text.Json.JsonValueKind.Object } err && err.TryGetProperty("type", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String
            ? t.GetString()
            : null;
        var failure = kind switch
        {
            "authentication_error" or "permission_error" => BrainFailure.Unauthorized,
            "rate_limit_error" => BrainFailure.RateLimited,
            _ => BrainFailure.BadResponse,
        };
        var detail = e.Error is { } error ? BrainHttp.ErrorText(error, key) : "";
        return new BrainException(failure, detail.Length == 0 ? $"{Who}: the stream reported an error." : $"{Who}: the stream reported an error: {detail}");
    }

    private HttpRequestMessage Prepare(BrainRequest request, bool stream, out string? key)
    {
        BrainArgs.CheckRequest(request);
        key = BrainHttp.NormalizeKey(_apiKey, Who) ?? throw new BrainException(BrainFailure.NotConfigured, $"{Who}: no API key is set.");
        if (string.IsNullOrWhiteSpace(Model)) throw new BrainException(BrainFailure.NotConfigured, $"{Who}: no model is chosen.");
        var uri = BrainHttp.Endpoint(_baseUrl, "messages", key, Who);
        var system = string.Join("\n\n", request.Messages.Where(m => IsRole(m, "system")).Select(m => m.Content));
        var turns = request.Messages
            .Where(m => IsRole(m, "user") || IsRole(m, "assistant"))
            .Select(m => new WireMessage { Role = m.Role.Trim().ToLowerInvariant(), Content = m.Content })
            .ToList();
        if (turns.Count == 0) throw new ArgumentException("A request needs at least one user message.", nameof(request));
        var payload = new AnthropicRequest
        {
            Model = Model,
            MaxTokens = request.MaxTokens,
            Temperature = request.Temperature,
            StopSequences = request.Stop is { Count: > 0 } stop ? [.. stop] : null,
            System = system.Length > 0 ? system : null,
            Messages = turns,
            Stream = stream,
        };
        var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = BrainHttp.JsonBody(payload, BrainJsonContext.Default.AnthropicRequest) };
        AddHeaders(message, key, stream ? "text/event-stream" : "application/json");
        return message;
    }

    private static bool IsRole(BrainMessage m, string role) => string.Equals(m.Role?.Trim(), role, StringComparison.OrdinalIgnoreCase);

    private static void AddHeaders(HttpRequestMessage message, string key, string accept)
    {
        message.Headers.TryAddWithoutValidation("x-api-key", key);
        message.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
    }
}
