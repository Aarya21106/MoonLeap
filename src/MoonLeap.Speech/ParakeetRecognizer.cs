using MoonLeap.Core.Audio;
using SherpaOnnx;

namespace MoonLeap.Speech;

/// <summary>
/// Offline Parakeet (NeMo transducer, int8). The model (about 700 MB for the 0.6B ones, 190 MB for the 110M one) is
/// loaded lazily (call <see cref="Prepare"/> when the hotkey goes down so loading overlaps with speaking) and unloaded
/// after an idle period, so MoonLeap holds no speech memory while you are not talking to it.
/// </summary>
public sealed class ParakeetRecognizer : ISpeechRecognizer, IDisposable
{
    private readonly Func<string> _modelDir;
    private readonly TimeSpan _idleUnload;
    private readonly object _gate = new();
    private readonly Timer _idleTimer;
    private OfflineRecognizer? _recognizer;
    private Task? _loading;

    private readonly Func<IReadOnlyList<string>>? _hotwordPhrases;
    private readonly float _hotwordScore;

    /// <param name="hotwordPhrases">App and contact names the decoder should favour; read each time the model loads.</param>
    public ParakeetRecognizer(string modelDir, TimeSpan idleUnload, Func<IReadOnlyList<string>>? hotwordPhrases = null, float hotwordScore = 1.0f)
        : this(() => modelDir, idleUnload, hotwordPhrases, hotwordScore) { }

    /// <param name="modelDir">Asked each time the model loads, so a model installed or chosen later is used without restarting.</param>
    public ParakeetRecognizer(Func<string> modelDir, TimeSpan idleUnload, Func<IReadOnlyList<string>>? hotwordPhrases = null, float hotwordScore = 1.0f)
    {
        _modelDir = modelDir;
        _idleUnload = idleUnload;
        _hotwordPhrases = hotwordPhrases;
        _hotwordScore = hotwordScore;
        _idleTimer = new Timer(_ => Unload(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>How many hotword lines the loaded model is biased towards (0 if none).</summary>
    public int HotwordCount { get; private set; }

    public bool IsLoaded { get { lock (_gate) return _recognizer is not null; } }

    /// <summary>Starts loading in the background if needed. Cheap when already loaded.</summary>
    public Task Prepare()
    {
        lock (_gate)
        {
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (_recognizer is not null) return Task.CompletedTask;
            if (_loading is { IsFaulted: true }) _loading = null; // e.g. the model was missing; try again now that it may be installed
            return _loading ??= Task.Run(Load);
        }
    }

    private void Load()
    {
        var modelDir = _modelDir();
        var cfg = new OfflineRecognizerConfig();
        cfg.FeatConfig.SampleRate = 16000;
        cfg.FeatConfig.FeatureDim = 80;
        cfg.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
        cfg.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
        cfg.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
        cfg.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
        cfg.ModelConfig.ModelType = "nemo_transducer";
        cfg.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

        if (_hotwordPhrases is not null)
        {
            var lines = HotwordBuilder.PlainLines(_hotwordPhrases(), _hotwordScore, maxLines: 80);
            if (lines.Count > 0)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap");
                Directory.CreateDirectory(dir);
                var hotwordsFile = Path.Combine(dir, "hotwords.txt");
                var bpeVocab = Path.Combine(dir, "bpe.vocab");
                File.WriteAllLines(hotwordsFile, lines);
                HotwordBuilder.WriteBpeVocab(cfg.ModelConfig.Tokens, bpeVocab);
                cfg.ModelConfig.ModelingUnit = "bpe";
                cfg.ModelConfig.BpeVocab = bpeVocab;
                cfg.DecodingMethod = "modified_beam_search";
                cfg.MaxActivePaths = 4;
                cfg.HotwordsFile = hotwordsFile;
                HotwordCount = lines.Count;
            }
        }

        var recognizer = new OfflineRecognizer(cfg);
        lock (_gate) { _recognizer = recognizer; _loading = null; }
    }

    public async Task<string> TranscribeAsync(float[] samples)
    {
        while (true)
        {
            await Prepare().ConfigureAwait(false);
            lock (_gate)
            {
                if (_recognizer is null) continue; // the idle timer unloaded it between the two steps: load it again
                var text = Decode(_recognizer, samples);
                _idleTimer.Change(_idleUnload, Timeout.InfiniteTimeSpan);
                return text;
            }
        }
    }

    /// <summary>
    /// Quick transcript of audio so far for live display. Returns null if the model is busy or not loaded yet,
    /// so a preview never delays the real transcription for long.
    /// </summary>
    public string? TryPreview(float[] samples)
    {
        if (!Monitor.TryEnter(_gate)) return null;
        try
        {
            if (_recognizer is null) return null;
            return Decode(_recognizer, samples);
        }
        finally { Monitor.Exit(_gate); }
    }

    /// <summary>
    /// Every clip gets silence around it (the model drops the last word otherwise), and long audio is decoded in pieces cut at
    /// pauses, which keeps both accuracy and memory steady however long you talk.
    /// </summary>
    private static string Decode(OfflineRecognizer recognizer, float[] samples)
    {
        var parts = new List<string>();
        foreach (var piece in AudioFraming.SplitAtPauses(samples))
        {
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(AudioFraming.SampleRate, AudioFraming.Pad(piece));
            recognizer.Decode(stream);
            var text = stream.Result.Text.Trim();
            if (text.Length > 0) parts.Add(text);
        }
        return string.Join(' ', parts);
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
