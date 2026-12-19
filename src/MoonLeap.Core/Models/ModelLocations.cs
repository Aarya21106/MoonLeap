namespace MoonLeap.Core.Models;

/// <summary>
/// Where speech models live. Models installed from Settings go to <see cref="UserRoot"/>, which a normal user can write
/// to wherever MoonLeap itself is unpacked. A <c>models</c> folder next to the program or in any parent folder (a source
/// checkout, or a model copied in by hand) is found too.
/// </summary>
public static class ModelLocations
{
    private static readonly string[] TransducerFiles = ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"];

    public static string UserRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "models");

    /// <summary>Folders that may hold models, nearest first, then the per-user folder. Only existing folders are returned.</summary>
    public static IEnumerable<string> Roots(string baseDir, string? userRoot = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var dir = new DirectoryInfo(baseDir); dir is not null; dir = dir.Parent)
        {
            var models = Path.Combine(dir.FullName, "models");
            if (Directory.Exists(models) && seen.Add(Path.GetFullPath(models))) yield return models;
        }
        var user = Path.GetFullPath(userRoot ?? UserRoot);
        if (Directory.Exists(user) && seen.Add(user)) yield return user;
    }

    /// <summary>True when the folder holds every file a Parakeet transducer or a Whisper model needs.</summary>
    public static bool IsComplete(string dir) => KindOf(dir) is not null;

    /// <summary>What kind of model the folder holds, or null when it is not a complete model.</summary>
    public static SpeechModelKind? KindOf(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        if (TransducerFiles.All(f => File.Exists(Path.Combine(dir, f)))) return SpeechModelKind.Transducer;
        return WhisperPrefix(dir) is null ? null : SpeechModelKind.Whisper;
    }

    /// <summary>
    /// The file prefix of a Whisper model exported by sherpa-onnx ("turbo" for turbo-encoder.int8.onnx, turbo-decoder.int8.onnx and
    /// turbo-tokens.txt), or null when the folder does not hold all three. Only the int8 files are used.
    /// </summary>
    public static string? WhisperPrefix(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        const string encoderSuffix = "-encoder.int8.onnx";
        foreach (var encoder in Directory.EnumerateFiles(dir, "*" + encoderSuffix).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(encoder);
            var prefix = name[..^encoderSuffix.Length];
            if (prefix.Length > 0 && File.Exists(Path.Combine(dir, prefix + "-decoder.int8.onnx")) && File.Exists(Path.Combine(dir, prefix + "-tokens.txt")))
                return prefix;
        }
        return null;
    }

    /// <summary>The folder of model <paramref name="id"/>, or null. Dot-folders (downloads in progress) are never models.</summary>
    public static string? Find(string id, string baseDir, string? userRoot = null)
    {
        if (!IsValidId(id)) return null;
        foreach (var root in Roots(baseDir, userRoot))
        {
            var candidate = Path.Combine(root, id);
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Every folder that holds a complete speech model, as (id, path). The nearest one wins when an id appears twice.</summary>
    public static IReadOnlyList<(string Id, string Path)> Installed(string baseDir, string? userRoot = null)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Roots(baseDir, userRoot))
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var id = Path.GetFileName(dir);
                if (IsValidId(id) && IsComplete(dir)) found.TryAdd(id, dir);
            }
        return found.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ids come from settings.json and the catalog, so they must stay a single plain folder name.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && !id.StartsWith('.') && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id is not ("." or "..");

    /// <summary>
    /// After extracting an archive: the folder that holds the model files. Archives wrap them in one folder, but a flat
    /// archive is accepted too. Looks two levels down at most.
    /// </summary>
    public static string? FindModelRoot(string extracted)
    {
        if (IsComplete(extracted)) return extracted;
        foreach (var child in Directory.EnumerateDirectories(extracted))
        {
            if (IsComplete(child)) return child;
            foreach (var grandchild in Directory.EnumerateDirectories(child))
                if (IsComplete(grandchild)) return grandchild;
        }
        return null;
    }
}
