using SherpaOnnx;

namespace MoonLeap.Speech;

/// <summary>Streaming transcription of one push-to-talk utterance at a time (not thread-safe across sessions).</summary>
public sealed class SherpaStreamingRecognizer : IDisposable
{
    private const int SampleRate = 16000;
    private readonly OnlineRecognizer _recognizer;
    private readonly object _gate = new();
    private OnlineStream? _stream;

    public SherpaStreamingRecognizer(string modelDir, int threads = 2)
    {
        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner-epoch-99-avg-1-chunk-16-left-128.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        config.EnableEndpoint = 0; // push-to-talk: the hotkey release ends the utterance
        _recognizer = new OnlineRecognizer(config);
    }

    public void Begin()
    {
        lock (_gate)
        {
            _stream?.Dispose();
            _stream = _recognizer.CreateStream();
        }
    }

    /// <summary>Feeds audio and returns the current partial transcript.</summary>
    public string Feed(float[] samples)
    {
        lock (_gate)
        {
            if (_stream is null) return string.Empty;
            _stream.AcceptWaveform(SampleRate, samples);
            while (_recognizer.IsReady(_stream)) _recognizer.Decode(_stream);
            return _recognizer.GetResult(_stream).Text;
        }
    }

    /// <summary>Flushes the model with trailing silence and returns the final transcript.</summary>
    public string Finish()
    {
        lock (_gate)
        {
            if (_stream is null) return string.Empty;
            _stream.AcceptWaveform(SampleRate, new float[(int)(SampleRate * 0.4)]);
            _stream.InputFinished();
            while (_recognizer.IsReady(_stream)) _recognizer.Decode(_stream);
            var text = _recognizer.GetResult(_stream).Text;
            _stream.Dispose();
            _stream = null;
            return text;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _stream?.Dispose(); _stream = null; }
        _recognizer.Dispose();
    }
}
