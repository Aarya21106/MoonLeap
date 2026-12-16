using System.Net;
using System.Net.Http.Headers;

namespace MoonLeap.Core.Speech;

/// <summary>What the Settings window and the cloud recogniser share about Groq: the endpoints, the plain-language failures, and a key check that sends no audio.</summary>
public static class GroqApi
{
    public const string TranscriptionUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
    public const string ModelsUrl = "https://api.groq.com/openai/v1/models";

    // One long-lived connection: the TLS handshake costs 30 to 100 ms, so it is kept open between utterances instead of being paid for each one.
    public static readonly HttpClient SharedClient = new(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2), PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
        { Timeout = TimeSpan.FromSeconds(20) };

    public const string BaseUrl = "https://api.groq.com/";

    public const string Unreachable = "Could not reach Groq. Check your connection.";

    public static string FailureMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Groq rejected the API key. Check it in Settings > Speech.",
        HttpStatusCode.TooManyRequests => "Groq's free limit was reached. Try again in a minute.",
        HttpStatusCode.RequestEntityTooLarge => "That recording was too long for Groq.",
        _ => $"Groq could not transcribe that (HTTP {(int)status}).",
    };

    /// <summary>Checks a key without sending audio; null means it works, otherwise what to tell the user.</summary>
    public static async Task<string?> CheckKeyAsync(string apiKey, HttpClient? http = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ModelsUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        try
        {
            using var response = await (http ?? SharedClient).SendAsync(request).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? null : FailureMessage(response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return Unreachable; }
    }
}
