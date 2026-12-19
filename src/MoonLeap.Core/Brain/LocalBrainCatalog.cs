namespace MoonLeap.Core.Brain;

/// <summary>
/// The llama.cpp server build the built-in brain runs (MIT licence). One zip with llama-server.exe and its ggml DLLs; the Vulkan
/// build uses Intel, AMD and NVIDIA GPUs and falls back to the CPU.
/// </summary>
/// <param name="Sha256">Lower-case SHA-256 of the zip, pinned so a download is only used if it matches.</param>
/// <param name="UnpackedBytes">About how much the unpacked runtime takes on disk (for the free-space check).</param>
public sealed record LocalBrainRuntime(string Version, Uri Url, long Bytes, long UnpackedBytes, string Sha256)
{
    /// <summary>The program inside the zip that serves the model.</summary>
    public const string ServerExe = "llama-server.exe";
}

/// <summary>A model the built-in brain can run: one GGUF file from Hugging Face, pinned to a commit and a SHA-256.</summary>
/// <param name="Summary">One line for the card: what it is good at.</param>
/// <param name="Benefits">The honest trade-off, shown under the summary.</param>
/// <param name="Repo">Hugging Face repository, e.g. "unsloth/gemma-4-E2B-it-GGUF".</param>
/// <param name="Commit">The full commit hash the file is taken from, so the download can never change under us.</param>
/// <param name="File">The .gguf file name in the repository.</param>
/// <param name="RamMb">About how much memory it needs while loaded.</param>
public sealed record LocalBrainModel(
    string Id,
    string Title,
    string Summary,
    string Benefits,
    string Repo,
    string Commit,
    string File,
    long Bytes,
    int RamMb,
    string Sha256)
{
    public Uri Url => new($"https://huggingface.co/{Repo}/resolve/{Commit}/{File}");

    /// <summary>The optional vision add-on (a multimodal projector) that lets this model see screenshots; null if it has none.</summary>
    public LocalBrainVision? Vision { get; init; }
}

/// <summary>
/// A model's vision add-on: the mmproj GGUF from the same repository and commit, pinned by size and SHA-256. Installed next to the
/// model file; llama-server gets it with --mmproj. Reinstalling or removing the model removes it too.
/// </summary>
public sealed record LocalBrainVision(string File, long Bytes, string Sha256)
{
    public Uri UrlFor(LocalBrainModel model) => new($"https://huggingface.co/{model.Repo}/resolve/{model.Commit}/{File}");
}

/// <summary>
/// What the built-in brain can install: the llama.cpp runtime and the models offered in Settings > Brains. Order is display order;
/// the first model is the recommended one. Models are Apache-2.0. Sizes and hashes are those GitHub and Hugging Face report.
/// </summary>
public static class LocalBrainCatalog
{
    public static LocalBrainRuntime Runtime { get; } = new(
        "b13418",
        new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13418/llama-b13418-bin-win-vulkan-x64.zip"),
        30_913_214,
        80_300_829,
        "a11727d76da7202156f9f06b46a06b043d09c6071465c590301c45f25cb8ea0a");

    public static IReadOnlyList<LocalBrainModel> All { get; } =
    [
        new("gemma-4-e2b", "Gemma 4 E2B (recommended)",
            "Fast: about a second per command on a laptop GPU.",
            "Best with Indian English and Tanglish. Needs about 4 GB of memory.",
            "unsloth/gemma-4-E2B-it-GGUF", "0314792d7f1f7e229411f620751375812bb9faf2", "gemma-4-E2B-it-Q4_K_M.gguf",
            3_106_738_272, 4096, "740185b21d22ceb83a11c3aa62ad5842ef32c70f6096d756bbee85a1e4ec34b8")
        {
            Vision = new("mmproj-F16.gguf", 985_654_080, "140be8d7849741f88c50757d529b84373ee8e27052cc2236855b537f4a8215fa"),
        },
        new("qwen3-4b", "Qwen3 4B Instruct",
            "The smallest download. Strong at plain English and reasoning.",
            "Weaker with mixed Indian languages. Needs about 4 GB of memory.",
            "unsloth/Qwen3-4B-Instruct-2507-GGUF", "a06e946bb6b655725eafa393f4a9745d460374c9", "Qwen3-4B-Instruct-2507-Q4_K_M.gguf",
            2_497_281_120, 4096, "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597"),
        new("gemma-4-e4b", "Gemma 4 E4B (smartest)",
            "Understands the hardest sentences.",
            "Slower than E2B and needs about 8 GB of memory.",
            "unsloth/gemma-4-E4B-it-GGUF", "bfc15c382204943c3a8fff0c750b94ae2364d7a3", "gemma-4-E4B-it-Q4_K_M.gguf",
            4_977_171_584, 8192, "85a896a047553e842f25297ee5b031d64ff30147d9c4af17b1e4b394cd1fab87")
        {
            Vision = new("mmproj-F16.gguf", 990_372_672, "ddf46c21d7078e95338cfc22306b19b276a29a5ad089023449dd54d4b6170a51"),
        },
    ];

    public static LocalBrainModel? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : All.FirstOrDefault(m => string.Equals(m.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Where the built-in brain lives: <c>%LOCALAPPDATA%\MoonLeap\brain\runtime\&lt;version&gt;\llama-server.exe</c> and
/// <c>...\brain\models\&lt;id&gt;\&lt;file&gt;.gguf</c>. Folders that start with a dot are downloads or removals in progress.
/// Every method takes an optional root so tests never touch the real folder.
/// </summary>
public static class LocalBrainLocations
{
    public static string DefaultRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "brain");

    public static string RuntimeDir(string? root = null) => Path.Combine(root ?? DefaultRoot, "runtime", LocalBrainCatalog.Runtime.Version);
    public static string ServerExe(string? root = null) => Path.Combine(RuntimeDir(root), LocalBrainRuntime.ServerExe);
    public static string ModelsRoot(string? root = null) => Path.Combine(root ?? DefaultRoot, "models");
    public static string ModelDir(LocalBrainModel model, string? root = null) => Path.Combine(ModelsRoot(root), model.Id);
    public static string ModelFile(LocalBrainModel model, string? root = null) => Path.Combine(ModelDir(model, root), model.File);

    public static bool IsRuntimeInstalled(string? root = null) => System.IO.File.Exists(ServerExe(root));

    /// <summary>The model file is there and has the size the catalog pins (a half-copied file never counts).</summary>
    public static bool IsModelInstalled(LocalBrainModel model, string? root = null)
    {
        var file = new FileInfo(ModelFile(model, root));
        return file.Exists && file.Length == model.Bytes;
    }

    /// <summary>Where the model's vision add-on goes (beside the model), or null if the model has none.</summary>
    public static string? VisionFile(LocalBrainModel model, string? root = null) =>
        model.Vision is { } v ? Path.Combine(ModelDir(model, root), v.File) : null;

    /// <summary>The vision add-on is there with the pinned size.</summary>
    public static bool IsVisionInstalled(LocalBrainModel model, string? root = null)
    {
        if (model.Vision is not { } v || VisionFile(model, root) is not { } path) return false;
        var file = new FileInfo(path);
        return file.Exists && file.Length == v.Bytes;
    }

    /// <summary>Installed means the runtime and the model are both there.</summary>
    public static bool IsInstalled(LocalBrainModel model, string? root = null) => IsRuntimeInstalled(root) && IsModelInstalled(model, root);

    /// <summary>
    /// Where a zip entry may be written inside <paramref name="destination"/>, or null when the entry would land outside it
    /// ("..\..\evil.dll", an absolute path, a drive letter) or names no file. Used to refuse a zip that tries to escape.
    /// </summary>
    public static string? SafeEntryPath(string destination, string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName)) return null;
        if (entryName.Contains(':') || entryName.StartsWith('/') || entryName.StartsWith('\\')) return null;
        var root = Path.GetFullPath(destination);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, entryName));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length ? full : null;
    }
}

/// <summary>How the built-in brain's llama-server is started. Pure, so the exact command line is tested.</summary>
public static class LocalBrainLaunch
{
    /// <summary>Tokens of context: room for the command prompt, the screen summary and a short reply.</summary>
    public const int ContextTokens = 4096;

    /// <summary>With the vision add-on: a screenshot takes a few hundred tokens more, on top of the element table.</summary>
    public const int VisionContextTokens = 8192;

    /// <summary>
    /// The arguments for llama-server. Listens on 127.0.0.1 only; no web chat page. On the GPU every layer is offloaded (-ngl 99);
    /// the CPU fallback offloads nothing and uses no GPU device at all, so a broken Vulkan driver is not touched again.
    /// The API key is not here: it is passed in the LLAMA_API_KEY environment variable, so it never shows in a process list.
    /// </summary>
    /// <param name="mmprojPath">The vision add-on, when installed: the model can then read screenshots.</param>
    public static IReadOnlyList<string> Arguments(string modelPath, int port, string alias, bool gpu, string? mmprojPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        List<string> args =
        [
            "-m", modelPath,
            "--host", "127.0.0.1",
            "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-c", (mmprojPath is null ? ContextTokens : VisionContextTokens).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-a", alias,
            "--no-webui",
            "--jinja",
            // MoonLeap asks for one short line; a thinking model would spend the whole reply budget on hidden thinking.
            "--reasoning", "off",
        ];
        if (mmprojPath is not null) args.AddRange(["--mmproj", mmprojPath]);
        if (gpu) args.AddRange(["-ngl", "99"]);
        else args.AddRange(["-ngl", "0", "--device", "none"]);
        return args;
    }
}
