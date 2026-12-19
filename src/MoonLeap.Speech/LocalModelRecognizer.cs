using MoonLeap.Core.Models;

namespace MoonLeap.Speech;

/// <summary>
/// The on-device engine: hands each utterance to the Parakeet or the Whisper recognizer, whichever kind the chosen model folder
/// holds. The folder is looked at on every press, so choosing or installing a different model in Settings applies without a restart;
/// the recognizer not in use unloads itself on its idle timer.
/// </summary>
public sealed class LocalModelRecognizer(Func<string?> modelDir, ParakeetRecognizer parakeet, WhisperRecognizer whisper) : ISpeechRecognizer, IDisposable
{
    private ISpeechRecognizer Current()
    {
        string? dir;
        try { dir = modelDir(); }
        catch (Exception) { dir = null; } // no model: Parakeet reports the missing model when it tries to load
        return dir is not null && ModelLocations.KindOf(dir) == SpeechModelKind.Whisper ? whisper : parakeet;
    }

    public Task Prepare() => Current().Prepare();

    public Task<string> TranscribeAsync(float[] samples) => Current().TranscribeAsync(samples);

    public string? TryPreview(float[] samples) => Current().TryPreview(samples);

    public void Dispose()
    {
        parakeet.Dispose();
        whisper.Dispose();
    }
}
