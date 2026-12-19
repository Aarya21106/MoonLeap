using MoonLeap.Core.Audio;

namespace MoonLeap.Platform.Windows.Audio;

/// <summary>
/// Opt-in double-snap trigger (Settings > Rules > "Snap to trigger"): its own microphone handle feeds <see cref="SnapDetector"/>.
/// Audio is looked at in memory only; nothing is recorded or sent. <see cref="Busy"/> suppresses it while MoonLeap is hearing speech.
/// </summary>
public sealed class SnapListener : IDisposable
{
    private readonly WaveInCapture _mic = new();
    private readonly SnapDetector _detector = new();
    private readonly Func<bool> _busy;
    private bool _listening;

    public SnapListener(Func<bool> busy)
    {
        _busy = busy;
        _mic.SamplesAvailable += OnSamples;
        _detector.DoubleSnap += () => { if (!_busy()) DoubleSnap?.Invoke(); };
    }

    /// <summary>Raised on the capture thread; handle quickly.</summary>
    public event Action? DoubleSnap;

    public bool IsListening => _listening;

    public void Start()
    {
        if (_listening) return;
        _detector.Reset();
        _mic.Start();
        _listening = true;
    }

    public void Stop()
    {
        if (!_listening) return;
        _listening = false;
        _mic.Stop();
    }

    private void OnSamples(float[] samples)
    {
        if (_busy()) { _detector.Reset(); return; }
        _detector.Process(samples);
    }

    public void Dispose()
    {
        Stop();
        _mic.Dispose();
    }
}
