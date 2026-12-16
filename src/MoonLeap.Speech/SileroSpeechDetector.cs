using MoonLeap.Core.Audio;
using SherpaOnnx;

namespace MoonLeap.Speech;

/// <summary>
/// Silero VAD (a small neural voice-activity model, MIT licence, about 640 KB, shipped next to the app) through sherpa-onnx. It hears speech that a loudness
/// threshold misses (a soft first consonant, a trailing breath-y word) and ignores noise that merely is loud. The threshold is set low on purpose: for a
/// voice command, keeping a little noise costs nothing and cutting a word costs the command. If the model file is missing or fails to load, this
/// reports "cannot tell" and the plain loudness trim is used alone.
/// </summary>
public sealed class SileroSpeechDetector : ISpeechSpanDetector, IDisposable
{
    public const string ModelFile = "silero_vad.onnx";
    private const int Rate = AudioFraming.SampleRate;
    private const float BufferSeconds = 60;

    /// <summary>One shared instance for the app: the model loads on first use.</summary>
    public static SileroSpeechDetector Shared { get; } = new(Path.Combine(AppContext.BaseDirectory, ModelFile));

    private readonly string _modelPath;
    private readonly object _gate = new();
    private VoiceActivityDetector? _vad;
    private bool _failed;

    public SileroSpeechDetector(string modelPath) => _modelPath = modelPath;

    public bool IsAvailable => File.Exists(_modelPath) && !_failed;

    public (int Start, int End)? Find(float[] samples)
    {
        if (samples.Length < Rate / 10 || samples.Length > (BufferSeconds - 2) * Rate) return null; // too short to judge, or longer than its buffer
        lock (_gate)
        {
            var vad = Load();
            if (vad is null) return null;
            try
            {
                vad.Reset();
                vad.AcceptWaveform(samples);
                vad.Flush();
                long first = long.MaxValue, last = -1;
                while (!vad.IsEmpty())
                {
                    var seg = vad.Front();
                    first = Math.Min(first, seg.Start);
                    last = Math.Max(last, seg.Start + seg.Samples.Length);
                    vad.Pop();
                }
                return last < 0 ? null : ((int)Math.Max(0, first), (int)Math.Min(samples.Length, last));
            }
            catch (Exception) { _failed = true; _vad = null; return null; }
        }
    }

    private VoiceActivityDetector? Load()
    {
        if (_vad is not null) return _vad;
        if (!IsAvailable) return null;
        try
        {
            var cfg = new VadModelConfig { SampleRate = Rate, NumThreads = 1, Debug = 0 };
            cfg.SileroVad.Model = _modelPath;
            cfg.SileroVad.Threshold = 0.35f;          // default 0.5: lower keeps soft speech
            cfg.SileroVad.MinSilenceDuration = 0.25f; // pauses shorter than this stay inside the same stretch of speech
            cfg.SileroVad.MinSpeechDuration = 0.08f;  // a one-syllable word still counts
            cfg.SileroVad.WindowSize = 512;
            cfg.SileroVad.MaxSpeechDuration = 30f;
            return _vad = new VoiceActivityDetector(cfg, BufferSeconds);
        }
        catch (Exception) { _failed = true; return null; }
    }

    public void Dispose() { lock (_gate) { _vad?.Dispose(); _vad = null; } }
}
