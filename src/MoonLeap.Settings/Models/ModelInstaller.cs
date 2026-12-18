using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using MoonLeap.Core.Models;

namespace MoonLeap.Settings.Models;

/// <summary>What an install is doing. The Runtime phases and Verifying are only used by <see cref="BrainInstaller"/>: the built-in brain's
/// engine, set up before its first model, and the re-reading of a partly downloaded model before it is resumed.</summary>
public enum InstallPhase { Downloading, Extracting, RuntimeDownloading, RuntimeExtracting, Verifying }

public readonly record struct InstallProgress(InstallPhase Phase, long BytesDone, long BytesTotal);

/// <summary>A failure the user can act on; the message is shown as it is.</summary>
public sealed class ModelInstallException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Downloads a model from the sherpa-onnx release, checks it against the pinned SHA-256, unpacks it and moves it into
/// <see cref="ModelLocations.UserRoot"/> in one step, so a half-installed model never appears. Removing a model renames
/// its folder first, which fails while MoonLeap has the files open, so a model in use is left whole.
/// </summary>
public static class ModelInstaller
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        // A model is hundreds of MB, so only the connection setup is time-limited; cancellation covers the rest.
        var client = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MoonLeap-Settings");
        return client;
    }

    /// <param name="findRoot">Finds the model's folder in the unpacked archive; speech models by default, see <see cref="ModelLocations.FindModelRoot"/>.</param>
    public static async Task InstallAsync(ModelInfo model, IProgress<InstallProgress> progress, CancellationToken ct, Func<string, string?>? findRoot = null)
    {
        var root = ModelLocations.UserRoot;
        var work = Path.Combine(root, ".work-" + model.Id);
        try
        {
            Directory.CreateDirectory(root);
            CleanLeftovers(root);
            RequireFreeSpace(root, model);
            Directory.CreateDirectory(work);

            var archive = Path.Combine(work, "model.tar.bz2");
            await DownloadAsync(model, archive, progress, ct).ConfigureAwait(false);

            progress.Report(new InstallProgress(InstallPhase.Extracting, 0, 0));
            var extracted = Path.Combine(work, "x");
            Directory.CreateDirectory(extracted);
            await ExtractAsync(archive, extracted, ct).ConfigureAwait(false);

            var source = (findRoot ?? ModelLocations.FindModelRoot)(extracted)
                ?? throw new ModelInstallException("The download did not contain a complete model. Nothing was installed.");

            var target = Path.Combine(root, model.Id);
            if (Directory.Exists(target)) MoveAside(target);
            Directory.Move(source, target);
        }
        catch (OperationCanceledException) { throw; }
        catch (ModelInstallException) { throw; }
        catch (HttpRequestException ex) { throw new ModelInstallException("Could not download the model. Check your internet connection and try again.", ex); }
        catch (IOException ex) { throw new ModelInstallException("Could not write the model to disk: " + ex.Message, ex); }
        catch (UnauthorizedAccessException ex) { throw new ModelInstallException("Windows would not let MoonLeap write to " + root + ".", ex); }
        finally { TryDelete(work); }
    }

    private static async Task DownloadAsync(ModelInfo model, string path, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? model.DownloadBytes;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long done = 0, lastReport = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                done += read;
                if (done - lastReport >= 256 * 1024) { lastReport = done; progress.Report(new InstallProgress(InstallPhase.Downloading, done, total)); }
            }
            progress.Report(new InstallProgress(InstallPhase.Downloading, done, total));
        }

        var actual = Convert.ToHexString(hash.GetHashAndReset());
        if (!actual.Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ModelInstallException("The downloaded file does not match the expected checksum, so it was discarded. Nothing was installed.");
    }

    // Windows 10 (1803+) ships bsdtar as tar.exe, which reads .tar.bz2. It is taken from the system folder, not PATH.
    private static async Task ExtractAsync(string archive, string destination, CancellationToken ct)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar)) throw new ModelInstallException("Windows' tar.exe was not found, so the model cannot be unpacked.");

        var start = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, WorkingDirectory = destination };
        start.ArgumentList.Add("-xjf"); start.ArgumentList.Add(archive);
        start.ArgumentList.Add("-C"); start.ArgumentList.Add(destination);

        using var process = Process.Start(start) ?? throw new ModelInstallException("Could not start tar.exe to unpack the model.");
        var errors = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        if (process.ExitCode != 0)
            throw new ModelInstallException("Could not unpack the model: " + (await errors.ConfigureAwait(false)).Trim());
    }

    /// <summary>Deletes the model folder. Returns false if nothing was installed under that id.</summary>
    public static bool Uninstall(string id)
    {
        var removed = false;
        foreach (var root in ModelLocations.Roots(AppContext.BaseDirectory))
        {
            var dir = Path.Combine(root, id);
            if (!ModelLocations.IsValidId(id) || !Directory.Exists(dir)) continue;
            MoveAside(dir);
            removed = true;
        }
        return removed;
    }

    // Renaming a folder fails while any file in it is open, so a model MoonLeap is using is never half-deleted.
    private static void MoveAside(string dir)
    {
        var aside = Path.Combine(Path.GetDirectoryName(dir)!, ".removing-" + Path.GetFileName(dir) + "-" + Guid.NewGuid().ToString("N")[..8]);
        try { Directory.Move(dir, aside); }
        catch (IOException ex) { throw new ModelInstallException("MoonLeap is using this model right now. Pause MoonLeap from the tray icon or quit it, then try again.", ex); }
        catch (UnauthorizedAccessException ex) { throw new ModelInstallException("Windows would not let MoonLeap change " + dir + ".", ex); }
        TryDelete(aside);
    }

    // Folders that start with a dot are download or removal leftovers; the next install or startup sweeps them.
    public static void CleanLeftovers(string root)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root, ".*")) TryDelete(dir);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RequireFreeSpace(string root, ModelInfo model)
    {
        // The archive and its unpacked copy exist together for a moment.
        var needed = model.DownloadBytes + model.DiskMb * 1024L * 1024L + (200L << 20);
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace;
            if (free < needed)
                throw new ModelInstallException($"Not enough free disk space: about {needed >> 20} MB are needed while installing and {free >> 20} MB are free.");
        }
        catch (ArgumentException) { }
        catch (IOException) { }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
