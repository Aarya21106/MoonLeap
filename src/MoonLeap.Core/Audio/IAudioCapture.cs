namespace MoonLeap.Core.Audio;

/// <summary>Microphone source producing 16 kHz mono float samples in [-1, 1].</summary>
public interface IAudioCapture : IDisposable
{
    const int SampleRate = 16000;

    /// <summary>Raised on a capture thread for each buffer. Must be handled quickly.</summary>
    event Action<float[]>? SamplesAvailable;

    /// <summary>Opens the microphone; a no-op while it is already recording. Throws if there is none to open.</summary>
    void Start();

    /// <summary>Closes the microphone; a no-op while it is not recording.</summary>
    void Stop();
}
