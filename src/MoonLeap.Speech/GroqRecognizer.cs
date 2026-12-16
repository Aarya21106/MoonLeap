using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Speech;

namespace MoonLeap.Speech;

/// <summary>The cloud engine failed in a way the user can act on (no key, wrong key, rate limit, offline). The message is shown to them.</summary>
public sealed class CloudSpeechException(string message) : Exception(message);

/// <summary>
/// Groq's hosted Whisper (OpenAI-compatible transcription endpoint). Audio leaves the PC only while this engine is selected, and
/// only the clip being transcribed is sent. The API key is the user's own and is supplied by the caller (it is never kept here).
/// </summary>
public sealed class GroqRecognizer : ISpeechRecognizer
{
    private const int MaxPromptChars = 400;

    private readonly Func<string?> _apiKey;
    private readonly Func<string> _model;
    private readonly Func<IReadOnlyList<string>>? _names;
    private readonly HttpClient _http;
    private readonly Func<CloudPrepMode> _prep;
    private readonly ISpeechSpanDetector? _detector;

    /// <param name="prep">How the audio is treated before upload (see <see cref="CloudAudioPrep"/>).</param>
    /// <param name="names">App and contact names sent as Whisper's context hint (a soft bias, much weaker than local hotwords); null sends none.</param>
    public GroqRecognizer(Func<string?> apiKey, Func<string> model, Func<IReadOnlyList<string>>? names = null, HttpClient? http = null, Func<CloudPrepMode>? prep = null, ISpeechSpanDetector? detector = null)
    {
        _detector = detector ?? SileroSpeechDetector.Shared;
        _prep = prep ?? (() => CloudAudioPrep.Default);
        _apiKey = apiKey;
        _model = model;
        _names = names;
        _http = http ?? GroqApi.SharedClient;
    }

    private long _lastContactTicks = DateTime.UtcNow.Ticks - TimeSpan.FromHours(1).Ticks;
    private static readonly TimeSpan WarmFor = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Called when the hotkey goes down: if the connection has been idle, opens it now (a HEAD request with no key and no audio, so it costs no quota)
    /// so the TLS handshake overlaps with speaking instead of delaying the transcript.
    /// </summary>
    public Task Prepare()
    {
        if (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastContactTicks) < WarmFor.Ticks) return Task.CompletedTask;
        Interlocked.Exchange(ref _lastContactTicks, DateTime.UtcNow.Ticks);
        _ = Task.Run(async () =>
        {
            try { using var head = new HttpRequestMessage(HttpMethod.Head, GroqApi.BaseUrl); using var _ = await _http.SendAsync(head).ConfigureAwait(false); }
            catch (Exception) { /* only a head start: the real request reports any problem */ }
        });
        return Task.CompletedTask;
    }

    // Each preview would be a paid request and a network round trip, so the live text is a local-engine feature.
    public string? TryPreview(float[] samples) => null;

    public async Task<string> TranscribeAsync(float[] samples)
    {
        var key = _apiKey()?.Trim();
        if (string.IsNullOrEmpty(key)) throw new CloudSpeechException("No Groq API key. Add one in Settings > Speech.");
        var prompt = BuildPrompt(_names?.Invoke() ?? []);

        using var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(WavEncoder.Encode(CloudAudioPrep.Prepare(samples, _prep(), _detector), AudioFraming.SampleRate));
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "speech.wav");
        form.Add(new StringContent(_model()), "model");
        form.Add(new StringContent("json"), "response_format");
        form.Add(new StringContent("en"), "language");
        form.Add(new StringContent("0"), "temperature");
        if (prompt.Length > 0) form.Add(new StringContent(prompt), "prompt");

        using var request = new HttpRequestMessage(HttpMethod.Post, GroqApi.TranscriptionUrl) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await Send(request).ConfigureAwait(false);
        Interlocked.Exchange(ref _lastContactTicks, DateTime.UtcNow.Ticks);
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new CloudSpeechException(GroqApi.FailureMessage(response.StatusCode));

        string text;
        try
        {
            using var doc = JsonDocument.Parse(body);
            text = doc.RootElement.GetProperty("text").GetString()?.Trim() ?? "";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new CloudSpeechException("Groq sent a reply MoonLeap could not read.");
        }
        return IsPromptEcho(text, prompt) ? "" : text;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request)
    {
        try { return await _http.SendAsync(request).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new CloudSpeechException(GroqApi.Unreachable); }
    }

    /// <summary>"MoonLeap, WhatsApp, Visual Studio Code." Names that sound like a command word are left out, as with local hotwords ("Claude" would steal "close").</summary>
    public static string BuildPrompt(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return "";
        var sb = new StringBuilder("MoonLeap");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MoonLeap" };
        foreach (var raw in names)
        {
            var name = raw.Trim();
            var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first is null || name.Length < 3 || HotwordBuilder.SoundsLikeCommandWord(first) || !seen.Add(name)) continue;
            if (sb.Length + name.Length + 3 > MaxPromptChars) break;
            sb.Append(", ").Append(name);
        }
        return sb.Length == "MoonLeap".Length ? "" : sb.Append('.').ToString();
    }

    /// <summary>On near-silence Whisper sometimes answers with its own context hint. Two or more words taken in order from the hint are never a command.</summary>
    public static bool IsPromptEcho(string text, string prompt)
    {
        if (prompt.Length == 0) return false;
        static string[] Words(string s) => s.ToLowerInvariant().Split([' ', ',', '.', '!', '?', ';', ':'], StringSplitOptions.RemoveEmptyEntries);
        var t = Words(text);
        var p = string.Join(' ', Words(prompt));
        return t.Length >= 2 && (' ' + p + ' ').Contains(' ' + string.Join(' ', t) + ' ');
    }
}

/// <summary>Minimal 16-bit PCM mono WAV writer for the upload.</summary>
public static class WavEncoder
{
    public static byte[] Encode(float[] samples, int sampleRate)
    {
        var data = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
            BitConverter.TryWriteBytes(data.AsSpan(i * 2), (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue));
        using var ms = new MemoryStream(44 + data.Length);
        using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
        w.Flush();
        return ms.ToArray();
    }
}
