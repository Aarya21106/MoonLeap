namespace MoonLeap.Core.Brain;

/// <summary>
/// Finds an installed Ollama and the Gemma models it has pulled, without starting it: the program in its usual folder or on PATH,
/// and the model manifests under <c>%USERPROFILE%\.ollama\models\manifests</c> (or <c>OLLAMA_MODELS</c>). Used by Settings >
/// Get started to reuse a Gemma the user already has instead of downloading the built-in one.
/// </summary>
public static class OllamaLocator
{
    public static string DefaultDir() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama");

    /// <summary>ollama.exe, or null when Ollama is not installed.</summary>
    public static string? FindExe()
    {
        var installed = Path.Combine(DefaultDir(), "ollama.exe");
        if (File.Exists(installed)) return installed;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim('"'), "ollama.exe");
                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public static bool IsInstalled() => FindExe() is not null;

    /// <summary>The folder that holds Ollama's models: OLLAMA_MODELS when it is set, else ~/.ollama/models.</summary>
    public static string ModelsRoot() =>
        Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");

    /// <summary>
    /// Every model name Ollama has on disk, as Ollama spells it ("gemma4:e2b", "user/model:tag", "hf.co/user/repo:tag").
    /// Manifests live at manifests/&lt;host&gt;/&lt;namespace&gt;/&lt;model&gt;/&lt;tag&gt;.
    /// </summary>
    public static IReadOnlyList<string> ModelsOnDisk(string? modelsRoot = null)
    {
        var manifests = Path.Combine(modelsRoot ?? ModelsRoot(), "manifests");
        var names = new List<string>();
        try
        {
            if (!Directory.Exists(manifests)) return names;
            foreach (var host in Directory.EnumerateDirectories(manifests))
                foreach (var ns in Directory.EnumerateDirectories(host))
                    foreach (var model in Directory.EnumerateDirectories(ns))
                        foreach (var tag in Directory.EnumerateFiles(model))
                        {
                            var h = Path.GetFileName(host);
                            var n = Path.GetFileName(ns);
                            var m = Path.GetFileName(model);
                            var prefix = h == "registry.ollama.ai" ? (n == "library" ? m : $"{n}/{m}") : $"{h}/{n}/{m}";
                            names.Add($"{prefix}:{Path.GetFileName(tag)}");
                        }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return names;
    }

    /// <summary>
    /// The Gemma chat model to use from a list of Ollama model names, or null: the newest generation first (Gemma 4, then 3n, then 3),
    /// a small fast size before a large one, and never an embedding model.
    /// </summary>
    public static string? PickGemma(IEnumerable<string> models) =>
        models.Where(m => m.Contains("gemma", StringComparison.OrdinalIgnoreCase) && !m.Contains("embed", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Generation).ThenBy(SizeRank).ThenBy(m => m.Length).ThenBy(m => m, StringComparer.Ordinal)
            .FirstOrDefault();

    private static int Generation(string m) =>
        m.Contains("gemma4", StringComparison.OrdinalIgnoreCase) ? 4
        : m.Contains("gemma3n", StringComparison.OrdinalIgnoreCase) ? 3
        : m.Contains("gemma3", StringComparison.OrdinalIgnoreCase) ? 2
        : 1;

    // e2b / 4b first (fast and good enough for commands), then "latest", then other sizes; 1b models are too weak to prefer.
    private static int SizeRank(string m)
    {
        var tag = m.Contains(':') ? m[(m.LastIndexOf(':') + 1)..].ToLowerInvariant() : "latest";
        return tag.StartsWith("e2b", StringComparison.Ordinal) || tag.StartsWith("4b", StringComparison.Ordinal) ? 0
            : tag.StartsWith("e4b", StringComparison.Ordinal) ? 1
            : tag == "latest" ? 2
            : tag.StartsWith("1b", StringComparison.Ordinal) || tag.StartsWith("270m", StringComparison.Ordinal) ? 4
            : 3;
    }
}
