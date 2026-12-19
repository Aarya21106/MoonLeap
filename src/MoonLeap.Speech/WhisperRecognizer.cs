using MoonLeap.Core.Audio;
using MoonLeap.Core.Models;
using SherpaOnnx;

namespace MoonLeap.Speech;

/// <summary>
/// Offline OpenAI Whisper (int8, as exported by sherpa-onnx). Multilingual and trained on far more accents than Parakeet, at the cost
/// of more compute per utterance. Loaded lazily like <see cref="ParakeetRecognizer"/> and unloaded after an idle period.
/// </summary>
/// <remarks>
/// sherpa-onnx 2.0.1 fixes the language when the model loads (there is no per-utterance language and no initial prompt), so a change
/// of language in Settings reloads the model on the next utterance. Names are biased afterwards, by TranscriptRepair.
/// Whisper has no cheap partial result, so it gives no live text while you speak: a preview would hold up the real transcription.
/// </remarks>
public sealed class WhisperRecognizer : ISpeechRecognizer, IDisposable
{
    /// <summary>Settings value for English output: Tamil or Hindi words come out in Latin letters, which the command parser reads.</summary>
    public const string English = "en";
    /// <summary>Settings value for detecting the language of each utterance (Tamil comes out in Tamil script).</summary>
    public const string Auto = "auto";

    private readonly Func<string> _modelDir;
    private readonly Func<string> _language;
    private readonly TimeSpan _idleUnload;
    private readonly int _tailPaddingFrames;
    private readonly object _gate = new();
    private readonly Timer _idleTimer;
    private OfflineRecognizer? _recognizer;
    private (string Dir, string Language) _loadedFor;
    private Task? _loading;

    /// <param name="modelDir">Asked each time the model loads, so a model installed or chosen later is used without restarting.</param>
    /// <param name="language">"en", "auto", or a Whisper language code; read before each utterance and the model is reloaded when it changes.</param>
    /// <param name="tailPaddingFrames">
    /// Silent 10 ms frames added after the speech (sherpa-onnx's default is 1000). The encoder runs over speech plus padding, so fewer
    /// frames is faster; too few and Whisper may not find the end of the text.
    /// </param>
    public WhisperRecognizer(Func<string> modelDir, Func<string> language, TimeSpan idleUnload, int tailPaddingFrames = 1000)
    {
        _modelDir = modelDir;
        _language = language;
        _idleUnload = idleUnload;
        _tailPaddingFrames = tailPaddingFrames;
        _idleTimer = new Timer(_ => Unload(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public WhisperRecognizer(string modelDir, string language, TimeSpan idleUnload, int tailPaddingFrames = 1000)
        : this(() => modelDir, () => language, idleUnload, tailPaddingFrames) { }

    public bool IsLoaded { get { lock (_gate) return _recognizer is not null; } }

    /// <summary>The Whisper language code for a Settings value: "" (detect) for auto, otherwise the code itself, English when empty.</summary>
    public static string ConfigLanguage(string? setting) =>
        string.IsNullOrWhiteSpace(setting) ? English : setting.Trim().ToLowerInvariant() is Auto ? "" : setting.Trim().ToLowerInvariant();

    public Task Prepare()
    {
        string dir, language;
        try { (dir, language) = (_modelDir(), ConfigLanguage(_language())); }
        catch (Exception ex) { return Task.FromException(ex); }

        OfflineRecognizer? stale = null;
        Task result;
        lock (_gate)
        {
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (_recognizer is not null && _loadedFor != (dir, language)) { stale = _recognizer; _recognizer = null; }
            if (_recognizer is not null) return Task.CompletedTask;
            if (_loading is { IsFaulted: true }) _loading = null;
            result = _loading ??= Task.Run(() => Load(dir, language));
        }
        stale?.Dispose();
        return result;
    }

    private void Load(string dir, string language)
    {
        var prefix = ModelLocations.WhisperPrefix(dir) ?? throw new FileNotFoundException($"No Whisper model (…-encoder.int8.onnx, …-decoder.int8.onnx, …-tokens.txt) in {dir}.");
        var cfg = new OfflineRecognizerConfig();
        cfg.FeatConfig.SampleRate = AudioFraming.SampleRate;
        cfg.FeatConfig.FeatureDim = 80; // sherpa-onnx reads the real mel size (80, or 128 for large-v3 and turbo) from the model
        cfg.ModelConfig.Whisper.Encoder = Path.Combine(dir, prefix + "-encoder.int8.onnx");
        cfg.ModelConfig.Whisper.Decoder = Path.Combine(dir, prefix + "-decoder.int8.onnx");
        cfg.ModelConfig.Whisper.Language = language;
        cfg.ModelConfig.Whisper.Task = "transcribe";
        cfg.ModelConfig.Whisper.TailPaddings = _tailPaddingFrames;
        cfg.ModelConfig.Tokens = Path.Combine(dir, prefix + "-tokens.txt");
        cfg.ModelConfig.ModelType = "whisper";
        cfg.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        cfg.DecodingMethod = "greedy_search";

        var recognizer = new OfflineRecognizer(cfg);
        lock (_gate) { _recognizer = recognizer; _loadedFor = (dir, language); _loading = null; }
    }

    public async Task<string> TranscribeAsync(float[] samples)
    {
        while (true)
        {
            await Prepare().ConfigureAwait(false);
            lock (_gate)
            {
                if (_recognizer is null) continue; // unloaded (idle, or the language changed) between the two steps
                var text = Decode(_recognizer, samples);
                _idleTimer.Change(_idleUnload, Timeout.InfiniteTimeSpan);
                return text;
            }
        }
    }

    public string? TryPreview(float[] samples) => null;

    /// <summary>Whisper reads at most 30 s at a time; longer recordings are cut at pauses into pieces well under that.</summary>
    private static string Decode(OfflineRecognizer recognizer, float[] samples)
    {
        var parts = new List<string>();
        foreach (var piece in AudioFraming.SplitAtPauses(samples, maxSeconds: 25))
        {
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(AudioFraming.SampleRate, AudioFraming.Pad(piece));
            recognizer.Decode(stream);
            var text = Clean(stream.Result.Text);
            if (text.Length > 0) parts.Add(text);
        }
        return string.Join(' ', parts);
    }

    // Whisper's well-known inventions on near-silence, learned from video subtitles. Only dropped when they are the whole transcript;
    // "Thank you." is not here because it is also something people dictate into a chat.
    private static readonly string[] SilenceInventions =
    [
        "thanks for watching!", "thanks for watching.", "thank you for watching.", "thank you for watching!", "please subscribe.", ".", "...",
    ];

    /// <summary>Trims, and drops a transcript that is only one of Whisper's stock phrases for silence.</summary>
    public static string Clean(string text)
    {
        var t = text.Trim();
        return SilenceInventions.Contains(t, StringComparer.OrdinalIgnoreCase) ? "" : t;
    }

    private void Unload()
    {
        lock (_gate)
        {
            _recognizer?.Dispose();
            _recognizer = null;
        }
        GC.Collect();
    }

    public void Dispose()
    {
        _idleTimer.Dispose();
        Unload();
    }
}
