using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using MoonLeap.Core.Brain;

namespace MoonLeap.Settings.Models;

/// <summary>
/// Installs the built-in brain in <see cref="LocalBrainLocations.DefaultRoot"/>: the llama.cpp runtime the first time (a 31 MB zip,
/// checked against its pinned SHA-256, unpacked into a work folder and moved into place in one step), then the chosen model (one GGUF
/// file, streamed to a partial file, checked against its pinned SHA-256 and moved into place). Nothing half-installed ever appears
/// under its real name. A download that breaks off (network, sleep) is resumed from where it stopped next time; Cancel deletes it.
/// </summary>
public static class BrainInstaller
{
    private const string PartSuffix = ".part";
    private static readonly TimeSpan KeepPartialFor = TimeSpan.FromDays(3);

    // GitHub release assets and Hugging Face files are served from CDNs behind a redirect, so redirects must be followed here (unlike
    // the brain clients). That is safe: these requests carry no key or other secret header, only the user agent.
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        // Models are gigabytes, so only the connection setup is time-limited; cancellation covers the rest.
        var client = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20), AllowAutoRedirect = true, MaxAutomaticRedirections = 5 })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MoonLeap-Settings");
        return client;
    }

    /// <summary>Whether the runtime and this model are both installed.</summary>
    public static bool IsInstalled(LocalBrainModel model) => LocalBrainLocations.IsInstalled(model);

    /// <summary>
    /// Installs the runtime if it is missing (reported as <see cref="InstallPhase.RuntimeDownloading"/> and
    /// <see cref="InstallPhase.RuntimeExtracting"/>), then the model (<see cref="InstallPhase.Downloading"/>, then
    /// <see cref="InstallPhase.Verifying"/> while a resumed part is re-read).
    /// </summary>
    /// <exception cref="ModelInstallException">A failure the user can act on; the message is shown as it is.</exception>
    public static Task InstallAsync(LocalBrainModel model, IProgress<InstallProgress> progress, CancellationToken ct) =>
        InstallAsync(model, model.Url, LocalBrainCatalog.Runtime, LocalBrainLocations.DefaultRoot, progress, ct);

    /// <summary>The install, with where to download from and where to install to given (tests use a temp folder and a local server).</summary>
    internal static async Task InstallAsync(LocalBrainModel model, Uri modelUrl, LocalBrainRuntime runtime, string root, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(progress);
        try
        {
            Directory.CreateDirectory(LocalBrainLocations.ModelsRoot(root));
            CleanLeftovers(root);
            var needRuntime = !LocalBrainLocations.IsRuntimeInstalled(root);
            var part = PartPath(model, root);
            RequireFreeSpace(root, model, runtime, needRuntime, File.Exists(part) ? new FileInfo(part).Length : 0);

            if (needRuntime) await InstallRuntimeAsync(runtime, root, progress, ct).ConfigureAwait(false);
            if (!LocalBrainLocations.IsModelInstalled(model, root)) await InstallModelAsync(model, modelUrl, root, progress, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryDeleteDir(Path.GetDirectoryName(PartPath(model, root))!); // Cancel means "I don't want it": leave nothing behind
            throw;
        }
        catch (ModelInstallException) { throw; }
        catch (HttpRequestException ex) { throw new ModelInstallException("The download stopped. Check your internet connection and press Install again: it continues where it stopped.", ex); }
        catch (IOException ex) { throw new ModelInstallException("Could not write the brain to disk: " + ex.Message, ex); }
        catch (UnauthorizedAccessException ex) { throw new ModelInstallException("Windows would not let MoonLeap write to " + root + ".", ex); }
    }

    private static async Task InstallRuntimeAsync(LocalBrainRuntime runtime, string root, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var target = LocalBrainLocations.RuntimeDir(root);
        var parent = Path.GetDirectoryName(target)!;
        var work = Path.Combine(parent, ".work-" + runtime.Version);
        try
        {
            TryDeleteDir(work);
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, "runtime.zip");
            await DownloadAsync(runtime.Url, zip, runtime.Bytes, runtime.Sha256, InstallPhase.RuntimeDownloading, progress, resume: false, ct).ConfigureAwait(false);

            progress.Report(new InstallProgress(InstallPhase.RuntimeExtracting, 0, 0));
            var extracted = Path.Combine(work, "x");
            await Task.Run(() => ExtractZip(zip, extracted, ct), ct).ConfigureAwait(false);
            var source = FindServerFolder(extracted)
                ?? throw new ModelInstallException("The brain engine download did not contain " + LocalBrainRuntime.ServerExe + ". Nothing was installed.");

            if (Directory.Exists(target)) MoveAside(target);
            Directory.Move(source, target);
        }
        finally { TryDeleteDir(work); }
    }

    /// <summary>
    /// Downloads the model's vision add-on (about 1 GB, pinned by size and SHA-256) into the installed model's folder, so the built-in
    /// brain can read screenshots. The model must be installed first; reinstalling or removing the model removes the add-on too.
    /// </summary>
    public static Task InstallVisionAsync(LocalBrainModel model, IProgress<InstallProgress> progress, CancellationToken ct) =>
        InstallVisionAsync(model, LocalBrainLocations.DefaultRoot, progress, ct);

    internal static async Task InstallVisionAsync(LocalBrainModel model, string root, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        if (model.Vision is not { } vision) throw new ModelInstallException($"{model.Title} has no vision add-on.");
        if (!LocalBrainLocations.IsModelInstalled(model, root)) throw new ModelInstallException($"Install {model.Title} first.");
        if (LocalBrainLocations.IsVisionInstalled(model, root)) return;
        var part = Path.Combine(LocalBrainLocations.ModelsRoot(root), ".download-" + model.Id + "-vision", vision.File + PartSuffix);
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        await DownloadAsync(vision.UrlFor(model), part, vision.Bytes, vision.Sha256, InstallPhase.Downloading, progress, resume: true, ct).ConfigureAwait(false);
        File.Move(part, LocalBrainLocations.VisionFile(model, root)!, overwrite: true);
        TryDeleteDir(Path.GetDirectoryName(part)!);
    }

    private static async Task InstallModelAsync(LocalBrainModel model, Uri url, string root, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var part = PartPath(model, root);
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        await DownloadAsync(url, part, model.Bytes, model.Sha256, InstallPhase.Downloading, progress, resume: true, ct).ConfigureAwait(false);

        var dir = LocalBrainLocations.ModelDir(model, root);
        if (Directory.Exists(dir)) MoveAside(dir);
        // Assemble the final folder next to it under a dot name, then rename it: the model appears complete or not at all.
        var staging = Path.Combine(LocalBrainLocations.ModelsRoot(root), ".staging-" + model.Id);
        TryDeleteDir(staging);
        Directory.CreateDirectory(staging);
        File.Move(part, Path.Combine(staging, model.File));
        Directory.Move(staging, dir);
        TryDeleteDir(Path.GetDirectoryName(part)!);
    }

    /// <summary>
    /// Streams <paramref name="uri"/> into <paramref name="path"/>, hashing as it goes, and throws unless the size and SHA-256 match the
    /// pinned values (the file is then deleted). With <paramref name="resume"/>, an existing partial file is re-hashed and the rest is
    /// asked for with a Range request; a server that ignores the range sends the whole file and it starts over.
    /// </summary>
    private static async Task DownloadAsync(Uri uri, string path, long expectedBytes, string sha256, InstallPhase phase,
        IProgress<InstallProgress> progress, bool resume, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        long done = 0;
        if (resume && File.Exists(path))
        {
            done = new FileInfo(path).Length;
            if (done > expectedBytes) { File.Delete(path); done = 0; }
            else if (done > 0) done = await HashExistingAsync(path, hash, buffer, expectedBytes, progress, ct).ConfigureAwait(false);
        }
        else if (File.Exists(path)) File.Delete(path);

        if (done < expectedBytes)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (done > 0) request.Headers.Range = new RangeHeaderValue(done, null);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (done > 0 && response.StatusCode != HttpStatusCode.PartialContent)
            {
                // The server sent the whole file (or refused the range): start again from the first byte.
                done = 0;
                hash.GetHashAndReset();
            }
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var file = new FileStream(path, done > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            long lastReport = 0;
            int read;
            while ((read = await ReadNetworkAsync(source, buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (done + read > expectedBytes) throw Mismatch(path);
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                done += read;
                if (done - lastReport >= 1 << 20) { lastReport = done; progress.Report(new InstallProgress(phase, done, expectedBytes)); }
            }
            progress.Report(new InstallProgress(phase, done, expectedBytes));
        }

        if (done != expectedBytes)
            throw new HttpRequestException("The download ended early."); // kept for resume, reported as a broken connection
        if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw Mismatch(path);
    }

    // A connection that drops mid-download throws IOException from the response stream; report it as a network failure (resumable),
    // not as a disk problem.
    private static async ValueTask<int> ReadNetworkAsync(Stream source, byte[] buffer, CancellationToken ct)
    {
        try { return await source.ReadAsync(buffer, ct).ConfigureAwait(false); }
        catch (IOException ex) { throw new HttpRequestException("The connection was closed.", ex); }
    }

    private static async Task<long> HashExistingAsync(string path, IncrementalHash hash, byte[] buffer, long total, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        long done = 0, lastReport = 0;
        progress.Report(new InstallProgress(InstallPhase.Verifying, 0, total));
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        int read;
        while ((read = await file.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            done += read;
            if (done - lastReport >= 32 << 20) { lastReport = done; progress.Report(new InstallProgress(InstallPhase.Verifying, done, total)); }
        }
        return done;
    }

    private static ModelInstallException Mismatch(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return new ModelInstallException("The downloaded file does not match the expected checksum, so it was discarded. Nothing was installed.");
    }

    /// <summary>Unpacks the runtime zip. Any entry that would land outside the folder ("..\", an absolute path) stops the install.</summary>
    internal static void ExtractZip(string zipPath, string destination, CancellationToken ct)
    {
        const long MaxUnpacked = 1L << 30; // the real runtime is about 80 MB; anything near this is not it
        Directory.CreateDirectory(destination);
        using var zip = ZipFile.OpenRead(zipPath);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = LocalBrainLocations.SafeEntryPath(destination, entry.FullName)
                ?? throw new ModelInstallException("The brain engine download contains a file outside its folder, so it was refused. Nothing was installed.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            total += entry.Length;
            if (total > MaxUnpacked) throw new ModelInstallException("The brain engine download is far larger than expected, so it was refused.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: false);
        }
    }

    /// <summary>The folder that holds llama-server.exe: the top of the zip, or one folder down.</summary>
    private static string? FindServerFolder(string extracted)
    {
        if (File.Exists(Path.Combine(extracted, LocalBrainRuntime.ServerExe))) return extracted;
        return Directory.EnumerateDirectories(extracted).FirstOrDefault(d => File.Exists(Path.Combine(d, LocalBrainRuntime.ServerExe)));
    }

    /// <summary>
    /// Deletes an installed model. When no model is left, the runtime goes too (it is only 80 MB, but nothing would use it).
    /// Returns false if nothing was installed under that id.
    /// </summary>
    /// <exception cref="ModelInstallException">The model is in use by the running MoonLeap.</exception>
    public static bool UninstallModel(string id) => UninstallModel(id, LocalBrainLocations.DefaultRoot);

    internal static bool UninstallModel(string id, string root)
    {
        if (LocalBrainCatalog.Find(id) is not { } model) return false;
        var dir = LocalBrainLocations.ModelDir(model, root);
        TryDeleteDir(Path.GetDirectoryName(PartPath(model, root))!);
        if (!Directory.Exists(dir)) return false;
        MoveAside(dir);
        if (!LocalBrainCatalog.All.Any(m => Directory.Exists(LocalBrainLocations.ModelDir(m, root))))
        {
            try { if (Directory.Exists(LocalBrainLocations.RuntimeDir(root))) MoveAside(LocalBrainLocations.RuntimeDir(root)); }
            catch (ModelInstallException) { } // the engine is still running in MoonLeap: it goes next time
        }
        return true;
    }

    /// <summary>Sweeps work, staging and removal folders, and partial downloads not touched for a few days.</summary>
    public static void CleanLeftovers() => CleanLeftovers(LocalBrainLocations.DefaultRoot);

    internal static void CleanLeftovers(string root)
    {
        foreach (var folder in new[] { LocalBrainLocations.ModelsRoot(root), Path.GetDirectoryName(LocalBrainLocations.RuntimeDir(root))! })
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var dir in Directory.EnumerateDirectories(folder, ".*"))
                {
                    var keep = Path.GetFileName(dir).StartsWith(".download-", StringComparison.Ordinal)
                        && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < KeepPartialFor;
                    if (!keep) TryDeleteDir(dir);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string PartPath(LocalBrainModel model, string root) =>
        Path.Combine(LocalBrainLocations.ModelsRoot(root), ".download-" + model.Id, model.File + PartSuffix);

    private static void RequireFreeSpace(string root, LocalBrainModel model, LocalBrainRuntime runtime, bool needRuntime, long alreadyDownloaded)
    {
        // The model plus 10% headroom; the runtime zip and its unpacked copy exist together for a moment.
        var needed = (long)((model.Bytes - alreadyDownloaded) * 1.1);
        if (needRuntime) needed += runtime.Bytes + runtime.UnpackedBytes;
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;
            if (free < needed)
                throw new ModelInstallException($"Not enough free disk space: about {needed / 1e9:0.0} GB are needed and {free / 1e9:0.0} GB are free.");
        }
        catch (ArgumentException) { }
        catch (IOException) { }
    }

    // Renaming a folder fails while any file in it is open, so a model or engine MoonLeap is using is never half-deleted.
    private static void MoveAside(string dir)
    {
        var aside = Path.Combine(Path.GetDirectoryName(dir)!, ".removing-" + Path.GetFileName(dir) + "-" + Guid.NewGuid().ToString("N")[..8]);
        try { Directory.Move(dir, aside); }
        catch (IOException ex) { throw new ModelInstallException("MoonLeap is using the brain right now. Pause MoonLeap from the tray icon or quit it, then try again.", ex); }
        catch (UnauthorizedAccessException ex) { throw new ModelInstallException("Windows would not let MoonLeap change " + dir + ".", ex); }
        TryDeleteDir(aside);
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
