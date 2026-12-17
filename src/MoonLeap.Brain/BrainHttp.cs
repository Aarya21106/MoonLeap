using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using MoonLeap.Core.Brain;

namespace MoonLeap.Brain;

/// <summary>
/// The HTTP plumbing both brains share: address and key checks, sending with a timeout, size-capped reading,
/// and turning every transport or protocol problem into a <see cref="BrainException"/>. Keys never appear in messages.
/// </summary>
internal static partial class BrainHttp
{
    /// <summary>The most a non-streamed reply body may be.</summary>
    internal const int MaxBodyBytes = 1 << 20;
    /// <summary>The most a streamed reply may be in total (SSE framing roughly triples the text).</summary>
    internal const int MaxStreamBytes = 4 << 20;
    /// <summary>The most of an error body read to describe a failure.</summary>
    internal const int MaxErrorBytes = 16 << 10;
    /// <summary>The most of an error body put into an exception message.</summary>
    internal const int MaxErrorChars = 200;
    /// <summary>Model listing has no timeout parameter; this bounds it besides the caller's token.</summary>
    internal static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The key to send, or null for none. A key with control characters is a configuration mistake (and a header-injection risk).</summary>
    internal static string? NormalizeKey(string? apiKey, string who)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return null;
        var key = apiKey.Trim();
        foreach (var c in key)
            if (char.IsControl(c)) throw new BrainException(BrainFailure.NotConfigured, $"{who}: the API key contains invalid characters.");
        return key;
    }

    /// <summary>
    /// {baseUrl}/{path}, refused for anything but http(s), and refused when a key would travel over plain http to another machine.
    /// </summary>
    internal static Uri Endpoint(string baseUrl, string path, string? key, string who)
    {
        var trimmed = (baseUrl ?? "").Trim().TrimEnd('/');
        if (trimmed.Length == 0) throw new BrainException(BrainFailure.NotConfigured, $"{who}: no server address is set.");
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var root) || root.IsFile || root.IsUnc)
        {
            if (trimmed.Contains("://", StringComparison.Ordinal) || trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                throw new BrainException(BrainFailure.Refused, $"{who}: only http and https addresses are allowed.");
            throw new BrainException(BrainFailure.NotConfigured, $"{who}: the server address is not a valid URL.");
        }
        if (root.Scheme != Uri.UriSchemeHttp && root.Scheme != Uri.UriSchemeHttps)
            throw new BrainException(BrainFailure.Refused, $"{who}: only http and https addresses are allowed.");
        if (!string.IsNullOrEmpty(root.Query) || !string.IsNullOrEmpty(root.Fragment) || !string.IsNullOrEmpty(root.UserInfo))
            throw new BrainException(BrainFailure.NotConfigured, $"{who}: the server address must not contain a query, fragment or user name.");
        if (key is not null && root.Scheme == Uri.UriSchemeHttp && !root.IsLoopback)
            throw new BrainException(BrainFailure.Refused, $"{who}: refusing to send an API key over plain http to another machine; use https.");
        return new Uri(trimmed + "/" + path, UriKind.Absolute);
    }

    internal static CancellationTokenSource Linked(TimeSpan timeout, CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout != Timeout.InfiniteTimeSpan) cts.CancelAfter(timeout);
        return cts;
    }

    internal static ByteArrayContent JsonBody<T>(T value, JsonTypeInfo<T> type)
    {
        var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value, type));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    /// <summary>Sends one request with a timeout and returns the whole (capped) body of a successful reply.</summary>
    internal static async Task<byte[]> SendForBodyAsync(HttpClient http, HttpRequestMessage request, string? key, TimeSpan timeout, string who, CancellationToken ct)
    {
        using var cts = Linked(timeout, ct);
        try
        {
            using var response = await SendCheckedAsync(http, request, key, who, cts.Token).ConfigureAwait(false);
            return await ReadCappedAsync(response.Content, MaxBodyBytes, who, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransport(ex, ct))
        {
            throw Translate(ex, who, ct);
        }
    }

    /// <summary>Sends with headers-read completion; a non-success status becomes a <see cref="BrainException"/> (body sanitized).</summary>
    internal static async Task<HttpResponseMessage> SendCheckedAsync(HttpClient http, HttpRequestMessage request, string? key, string who, CancellationToken token)
    {
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            string body;
            try { body = Encoding.UTF8.GetString(await ReadCappedAsync(response.Content, MaxErrorBytes, who, token, truncate: true).ConfigureAwait(false)); }
            catch (Exception ex) when (ex is IOException or HttpRequestException) { body = ""; }
            throw StatusFailure(response.StatusCode, body, key, who);
        }
    }

    internal static BrainException StatusFailure(HttpStatusCode status, string body, string? key, string who)
    {
        var code = (int)status;
        var failure = code switch
        {
            401 or 403 => BrainFailure.Unauthorized,
            429 => BrainFailure.RateLimited,
            _ => BrainFailure.BadResponse,
        };
        var detail = Describe(body, key);
        var lead = failure switch
        {
            BrainFailure.Unauthorized => "the API key was not accepted",
            BrainFailure.RateLimited => "too many requests or out of quota",
            _ => "the server returned an error",
        };
        return new BrainException(failure, detail.Length == 0 ? $"{who}: {lead} (HTTP {code})." : $"{who}: {lead} (HTTP {code}): {detail}");
    }

    /// <summary>Reads at most <paramref name="max"/> bytes; more is a bad reply (or, for error bodies, simply cut off).</summary>
    internal static async Task<byte[]> ReadCappedAsync(HttpContent content, int max, string who, CancellationToken token, bool truncate = false)
    {
        if (!truncate && content.Headers.ContentLength is long length && length > max)
            throw TooLarge(who);
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > max)
            {
                if (!truncate) throw TooLarge(who);
                buffer.Write(chunk, 0, (int)(max - buffer.Length));
                break;
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    internal static BrainException TooLarge(string who) =>
        new(BrainFailure.BadResponse, $"{who}: the reply was larger than allowed.");

    internal static BrainException Bad(string who, string what) => new(BrainFailure.BadResponse, $"{who}: {what}");

    /// <summary>Parses a reply body; malformed or empty JSON is a bad reply.</summary>
    internal static T Parse<T>(ReadOnlySpan<byte> json, JsonTypeInfo<T> type, string who) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(json, type) ?? throw Bad(who, "the reply was empty.");
        }
        catch (JsonException ex)
        {
            throw new BrainException(BrainFailure.BadResponse, $"{who}: the reply was not valid JSON.", ex);
        }
    }

    internal static T Parse<T>(string json, JsonTypeInfo<T> type, string who) where T : class =>
        Parse(Encoding.UTF8.GetBytes(json), type, who);

    /// <summary>A server-side "error" member (object with "message", or a plain string) as a sanitized, short text.</summary>
    internal static string ErrorText(JsonElement error, string? key)
    {
        var text = error.ValueKind switch
        {
            JsonValueKind.String => error.GetString() ?? "",
            JsonValueKind.Object when error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String => m.GetString() ?? "",
            _ => error.GetRawText(),
        };
        return Sanitize(text, key);
    }

    /// <summary>The error body's own message when it is JSON (OpenAI, Anthropic and Ollama all use "error"), else the raw text; sanitized.</summary>
    internal static string Describe(string body, string? key)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error))
                return ErrorText(error, key);
        }
        catch (JsonException)
        {
            // Not JSON (an HTML error page, plain text): fall through to the raw body.
        }
        return Sanitize(body, key);
    }

    /// <summary>Removes the key (and anything key- or token-shaped), flattens whitespace, and cuts to <see cref="MaxErrorChars"/>. Redact first, then cut.</summary>
    internal static string Sanitize(string text, string? key)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (!string.IsNullOrEmpty(key)) text = text.Replace(key, "***", StringComparison.Ordinal);
        text = BearerPattern().Replace(text, "Bearer ***");
        text = KeyPrefixPattern().Replace(text, "***");
        text = LongTokenPattern().Replace(text, "***");
        text = WhitespacePattern().Replace(text, " ").Trim();
        return text.Length <= MaxErrorChars ? text : text[..MaxErrorChars] + "...";
    }

    [GeneratedRegex(@"(?i)\bbearer\s+\S+")]
    private static partial Regex BearerPattern();

    // Common key shapes: sk-..., sk-ant-..., gsk_..., xai-..., sk-or-..., AIza... (Google).
    [GeneratedRegex(@"\b(?:sk|gsk|xai|pk|rk|key)[-_][A-Za-z0-9_\-]{6,}|\bAIza[A-Za-z0-9_\-]{10,}")]
    private static partial Regex KeyPrefixPattern();

    [GeneratedRegex(@"[A-Za-z0-9_\-]{32,}")]
    private static partial Regex LongTokenPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    /// <summary>
    /// True for the failures that must become a <see cref="BrainException"/>. A cancellation the caller asked for is not one of them:
    /// it propagates as <see cref="OperationCanceledException"/>.
    /// </summary>
    internal static bool IsTransport(Exception ex, CancellationToken callerCt) => ex switch
    {
        BrainException => false,
        OperationCanceledException => !callerCt.IsCancellationRequested,
        HttpRequestException or IOException or JsonException or TimeoutException or SocketException => true,
        _ => false,
    };

    /// <summary>Maps a transport failure; if the caller has cancelled meanwhile, that wins.</summary>
    internal static Exception Translate(Exception ex, string who, CancellationToken callerCt)
    {
        if (callerCt.IsCancellationRequested) return new OperationCanceledException(callerCt);
        return ex switch
        {
            OperationCanceledException or TimeoutException => new BrainException(BrainFailure.Timeout, $"{who}: no answer in time.", ex),
            HttpRequestException h when IsUnreachable(h) => new BrainException(BrainFailure.Unreachable, $"{who}: the server could not be reached.", ex),
            JsonException => new BrainException(BrainFailure.BadResponse, $"{who}: the reply was not valid JSON.", ex),
            _ => new BrainException(BrainFailure.BadResponse, $"{who}: the reply was cut off or malformed.", ex),
        };
    }

    private static bool IsUnreachable(HttpRequestException ex) => ex.HttpRequestError switch
    {
        HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
            or HttpRequestError.ProxyTunnelError => true,
        HttpRequestError.ResponseEnded or HttpRequestError.InvalidResponse or HttpRequestError.ConfigurationLimitExceeded => false,
        _ => ex.StatusCode is null,
    };
}
