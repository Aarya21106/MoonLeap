namespace Daxon.Core.Audio;

/// <summary>Microphone source producing 16 kHz mono float samples in [-1, 1].</summary>
public interface IAudioCapture : IDisposable
{
    const int SampleRate = 16000;

    /// <summary>Raised on a capture thread for each buffer. Must be handled quickly.</summary>
    event Action<float[]>? SamplesAvailable;

    void Start();
    void Stop();
}
