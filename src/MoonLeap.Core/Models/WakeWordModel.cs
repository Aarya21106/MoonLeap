namespace MoonLeap.Core.Models;

/// <summary>
/// The "Hey Moon" listener's model: sherpa-onnx's English keyword-spotting zipformer (3.3M parameters, trained on GigaSpeech, Apache-2.0),
/// from the "kws-models" release. GitHub reports no digest for this asset, so the hash is the one in that release's checksum.txt, whose own
/// digest GitHub does report (sha256:284637b2…6c18); the archive was downloaded and checked against it.
/// </summary>
public static class WakeWordModel
{
    public const string Id = "kws-gigaspeech-3.3m";

    public static ModelInfo Info { get; } = new(Id, "Hey Moon listener (English)",
        "A tiny model that only listens for the wake phrase.",
        "sherpa-onnx-kws-zipformer-gigaspeech-3.3M-2024-01-01", 17_626_723, 20, 30,
        "f170013b4716e41b62b9bfd809687c207cef798ef9bc6534d524e17af9b6561a", Release: "kws-models");

    /// <summary>The int8 encoder, decoder and joiner (about 5 MB together), the token list, and the SentencePiece model that spells the phrase.</summary>
    public static (string Encoder, string Decoder, string Joiner, string Tokens, string Bpe)? Files(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        string? Pick(string part) => Directory.EnumerateFiles(dir, part + "*.int8.onnx").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault()
            ?? Directory.EnumerateFiles(dir, part + "*.onnx").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
        var tokens = Path.Combine(dir, "tokens.txt");
        var bpe = Path.Combine(dir, "bpe.model");
        return Pick("encoder") is { } e && Pick("decoder") is { } d && Pick("joiner") is { } j && File.Exists(tokens) && File.Exists(bpe) ? (e, d, j, tokens, bpe) : null;
    }

    public static bool IsComplete(string dir) => Files(dir) is not null;

    /// <summary>The installed model's folder, or null.</summary>
    public static string? Find(string baseDir, string? userRoot = null) =>
        ModelLocations.Find(Id, baseDir, userRoot) is { } dir && IsComplete(dir) ? dir : null;

    /// <summary>After extracting the archive: the folder with the model files (the archive wraps them in one folder).</summary>
    public static string? FindModelRoot(string extracted)
    {
        if (IsComplete(extracted)) return extracted;
        foreach (var child in Directory.EnumerateDirectories(extracted))
            if (IsComplete(child)) return child;
        return null;
    }
}
