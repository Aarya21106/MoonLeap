using MoonLeap.Core.Brain;
using MoonLeap.Core.Models;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Setup;

/// <summary>
/// Whether MoonLeap has what it needs to work: something to turn speech into text, and a brain for the harder sentences. Read by
/// Settings > Get started (its checklist) and the tray (the "Get started…" item and the one-time first-run opening).
/// Only reads files; never writes settings.
/// </summary>
public static class SetupState
{
    /// <summary>Written once the first-run Get started page was opened, so it opens by itself only once.</summary>
    public static string FirstRunMarker { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "get-started-shown");

    /// <summary>A local speech model is installed, or cloud speech is chosen and its key is saved.</summary>
    public static bool SpeechReady(MoonLeapSettings settings, string baseDir, bool cloudKeySaved) =>
        settings.Speech.Engine == SpeechEngine.Cloud ? cloudKeySaved : ModelLocations.Installed(baseDir).Count > 0;

    /// <summary>
    /// The local brain MoonLeap will ask is there: the built-in model is installed, or Ollama is installed and has a model to use.
    /// Brains switched off, Cloud only, and the other local programs (LM Studio, llama.cpp) are the user's own choice and count as set up.
    /// </summary>
    public static bool BrainReady(BrainSettings brains)
    {
        if (!brains.Enabled || brains.Mode == BrainMode.CloudOnly) return true;
        return brains.LocalProvider switch
        {
            BrainProvider.BuiltIn => LocalBrainCatalog.Find(brains.BuiltInModel) is { } m && LocalBrainLocations.IsInstalled(m),
            BrainProvider.Ollama => OllamaLocator.IsInstalled()
                && (brains.Providers.FirstOrDefault(p => p.Provider == BrainProvider.Ollama)?.Model is { Length: > 0 } || OllamaLocator.ModelsOnDisk().Count > 0),
            _ => true,
        };
    }

    public static bool IsComplete(MoonLeapSettings settings, string baseDir, bool cloudKeySaved) =>
        SpeechReady(settings, baseDir, cloudKeySaved) && BrainReady(settings.Brains);

    /// <summary>First run: no way to hear yet, and the Get started page has not been opened by itself before.</summary>
    public static bool ShouldOpenOnFirstRun(MoonLeapSettings settings, string baseDir, bool cloudKeySaved) =>
        !File.Exists(FirstRunMarker) && !SpeechReady(settings, baseDir, cloudKeySaved);

    /// <summary>Remembers that the first-run page was shown. A failure only means it may open once more.</summary>
    public static void MarkFirstRunShown()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FirstRunMarker)!);
            File.WriteAllText(FirstRunMarker, DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
