namespace MoonLeap.Speech;

/// <summary>Turns recorded audio (16 kHz mono floats) into text. Implemented by the on-device model and by the cloud engine.</summary>
public interface ISpeechRecognizer
{
    /// <summary>Starts getting ready in the background (loading a model); called when the hotkey goes down so it overlaps with speaking.</summary>
    Task Prepare();

    Task<string> TranscribeAsync(float[] samples);

    /// <summary>Quick transcript of audio so far for live display, or null when this engine cannot do that cheaply.</summary>
    string? TryPreview(float[] samples);
}
