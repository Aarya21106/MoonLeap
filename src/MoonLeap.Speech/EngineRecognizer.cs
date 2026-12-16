namespace MoonLeap.Speech;

/// <summary>
/// Chooses between the on-device and the cloud engine for each utterance, so switching in Settings applies at once without a restart.
/// If the cloud engine fails (no network, bad key, rate limit) and a local model is installed, that utterance is heard locally instead.
/// </summary>
public sealed class EngineRecognizer(ISpeechRecognizer local, ISpeechRecognizer cloud, Func<bool> useCloud, Func<bool> localAvailable, Action<string>? onFallback = null) : ISpeechRecognizer
{
    public Task Prepare() => useCloud() ? cloud.Prepare() : local.Prepare();

    public string? TryPreview(float[] samples) => useCloud() ? cloud.TryPreview(samples) : local.TryPreview(samples);

    public async Task<string> TranscribeAsync(float[] samples)
    {
        if (!useCloud()) return await local.TranscribeAsync(samples).ConfigureAwait(false);
        try { return await cloud.TranscribeAsync(samples).ConfigureAwait(false); }
        catch (CloudSpeechException ex) when (localAvailable())
        {
            onFallback?.Invoke(ex.Message);
            return await local.TranscribeAsync(samples).ConfigureAwait(false);
        }
    }
}
