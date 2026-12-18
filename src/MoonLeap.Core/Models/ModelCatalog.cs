namespace MoonLeap.Core.Models;

/// <summary>A speech model MoonLeap knows how to download. The folder name under <c>models/</c> is <see cref="Id"/>.</summary>
/// <param name="Archive">File name on the sherpa-onnx "asr-models" release, without <c>.tar.bz2</c>.</param>
/// <param name="Sha256">Lower-case SHA-256 of the archive, pinned here so a download is only used if it matches.</param>
/// <param name="Release">The sherpa-onnx release tag the archive is attached to ("asr-models", or "kws-models" for the wake word).</param>
public sealed record ModelInfo(
    string Id,
    string Title,
    string Summary,
    string Archive,
    long DownloadBytes,
    int DiskMb,
    int RamMb,
    string Sha256,
    string Release = "asr-models")
{
    public const string ReleaseBase = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/";

    public Uri Url => new($"https://github.com/k2-fsa/sherpa-onnx/releases/download/{Release}/{Archive}.tar.bz2");
}

/// <summary>
/// The models offered in Settings. Order is display order. All are NVIDIA Parakeet transducers (int8) exported by the
/// sherpa-onnx project; the hashes are the digests GitHub reports for the release assets.
/// </summary>
public static class ModelCatalog
{
    public static IReadOnlyList<ModelInfo> All { get; } =
    [
        new("parakeet-unified", "Parakeet Unified 0.6B (English)",
            "Most accurate, especially for quiet or distant speech. The default when installed.",
            "sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming", 501_350_460, 633, 700,
            "99f63605b3a85a54c250c0869670a687b7d6598a47bf2421515e1f839a76e150"),
        new("parakeet-v2", "Parakeet TDT 0.6B v2 (English)",
            "Very accurate for English. A few wrong words on hard audio.",
            "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8", 482_440_461, 631, 700,
            "6fc4426b54aa549a0019b8a75b8dea59164e71790a37ac56a045ad57f915f714"),
        new("parakeet-v3", "Parakeet TDT 0.6B v3 (25 languages)",
            "Multilingual. Slightly less accurate than v2 in English.",
            "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8", 487_211_443, 640, 700,
            "1495e91b59d7fc53ddca91f3431758ec99f8fa253fdb0e1e851be0f72b14b0f9"),
        new("parakeet-110m", "Parakeet TDT 110M (English, light)",
            "Small and fast: about a quarter of the memory. Best with a close microphone.",
            "sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8", 108_035_095, 131, 190,
            "f628312e9fdf8686374cb01a69425c41732529d540860311f16f37cbc32cfe9b"),
    ];

    public static ModelInfo? Find(string id) => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
}
