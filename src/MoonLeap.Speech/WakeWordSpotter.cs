using System.Text;
using MoonLeap.Core.Models;
using MoonLeap.Core.Speech;
using SherpaOnnx;

namespace MoonLeap.Speech;

/// <summary>A wake phrase found in the audio: which one, and where (samples since this spotter started listening).</summary>
public readonly record struct WakeDetection(string Keyword, long AtSample)
{
    public double AtSeconds => AtSample / (double)WakeWordSpotter.SampleRate;
}

/// <summary>
/// sherpa-onnx's keyword spotter: a 3.3M-parameter streaming zipformer that only checks whether the audio contains the given phrases. Runs
/// on one thread, entirely on this PC. Not thread-safe: one caller feeds it.
/// </summary>
public sealed class WakeWordSpotter : IDisposable
{
    public const int SampleRate = 16000;

    private readonly KeywordSpotter _spotter;
    private readonly OnlineStream _stream;
    private long _fed;

    /// <summary>The keyword lines in use (for logs and tests).</summary>
    public string Keywords { get; }

    /// <exception cref="InvalidOperationException">The model is incomplete, or the phrase cannot be spelled with the model's pieces.</exception>
    public WakeWordSpotter(string modelDir, string phrase, double sensitivity)
    {
        var files = WakeWordModel.Files(modelDir) ?? throw new InvalidOperationException($"The wake word model in {modelDir} is incomplete.");
        var tokens = WakeKeywords.ReadTokens(File.ReadLines(files.Tokens, Encoding.UTF8));
        var pieces = WakeKeywords.ReadSentencePieceModel(File.ReadAllBytes(files.Bpe));
        // Only lines whose every piece is in tokens.txt are built: sherpa-onnx ends the whole process on a keyword it cannot read.
        Keywords = WakeKeywords.BuildKeywords(phrase, pieces, tokens, sensitivity);
        if (Keywords.Length == 0) throw new InvalidOperationException($"\"{phrase}\" cannot be used as a wake phrase with this model.");

        var config = new KeywordSpotterConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = files.Encoder;
        config.ModelConfig.Transducer.Decoder = files.Decoder;
        config.ModelConfig.Transducer.Joiner = files.Joiner;
        config.ModelConfig.Tokens = files.Tokens;
        config.ModelConfig.NumThreads = 1;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.MaxActivePaths = 4;
        config.NumTrailingBlanks = 1;
        config.KeywordsScore = (float)WakeKeywords.BoostScore(sensitivity);
        config.KeywordsThreshold = (float)WakeKeywords.Threshold(sensitivity);
        // The keywords go through a UTF-8 file: the C# binding hands KeywordsBuf to the native side as ANSI, which turns "▁" into "?".
        var file = Path.Combine(Path.GetTempPath(), $"moonleap-wake-{Environment.ProcessId}-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, Keywords + "\n", new UTF8Encoding(false));
        try
        {
            config.KeywordsFile = file;
            _spotter = new KeywordSpotter(config);
            _stream = _spotter.CreateStream();
        }
        finally { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>Feeds 16 kHz audio and decodes what is ready. Returns the phrases found in it (usually none).</summary>
    public List<WakeDetection>? Feed(float[] samples)
    {
        _stream.AcceptWaveform(SampleRate, samples);
        _fed += samples.Length;
        List<WakeDetection>? found = null;
        while (_spotter.IsReady(_stream))
        {
            _spotter.Decode(_stream);
            var keyword = _spotter.GetResult(_stream).Keyword;
            if (string.IsNullOrEmpty(keyword)) continue;
            _spotter.Reset(_stream); // start looking afresh, so one phrase is reported once
            (found ??= []).Add(new WakeDetection(keyword.Replace('_', ' '), _fed));
        }
        return found;
    }

    /// <summary>Forgets the audio heard so far (after a pause in listening), so half a phrase from before cannot complete with what comes next.</summary>
    public void Reset() => _spotter.Reset(_stream);

    /// <summary>Samples fed since the start.</summary>
    public long Fed => _fed;

    public void Dispose()
    {
        _stream.Dispose();
        _spotter.Dispose();
    }
}
