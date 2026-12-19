using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using MoonLeap.Core.Brain;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;

namespace MoonLeap.Platform.Windows.Brains;

/// <summary>Where a running built-in brain can be reached. Read the three together: a restart changes the port and the key.</summary>
/// <param name="BaseUrl">The OpenAI-compatible root, "http://127.0.0.1:{port}/v1".</param>
/// <param name="ApiKey">Send as "Authorization: Bearer"; the server refuses requests without it.</param>
/// <param name="Model">The model name to put in requests (the catalog id, served as an alias).</param>
public sealed record LocalBrainEndpoint(string BaseUrl, string ApiKey, string Model, bool OnGpu);

/// <summary>Why the built-in brain could not start; the message is written for the user.</summary>
public sealed class LocalBrainServerException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Runs the built-in brain: MoonLeap's own copy of llama-server, started on demand with one installed model, listening on 127.0.0.1 at a
/// free port, with a fresh random API key each launch so other programs on the PC cannot use it. The process is in a Windows job object
/// that kills it when MoonLeap exits, even on a crash. It is stopped after <c>idleAfter</c> without use, freeing its memory, and restarted
/// when another model is asked for. If loading on the GPU (Vulkan) fails, it tries once on the CPU and stays on the CPU from then on.
/// Thread-safe: starts and stops are serialised.
/// </summary>
public sealed class LocalBrainServer : IDisposable
{
    /// <summary>The first load of a 3–5 GB model from a cold disk can be slow.</summary>
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private const int StderrLines = 40;

    // Only loopback is ever called, so no proxy (a system proxy would otherwise see the key) and no redirects.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
    {
        Timeout = TimeSpan.FromSeconds(3),
    };

    private readonly Func<TimeSpan> _idleAfter;
    private readonly string? _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Timer _idleTimer;
    private readonly Queue<string> _stderr = new();
    private SafeFileHandle? _job;
    private Process? _process;
    private LocalBrainEndpoint? _endpoint;
    private string? _modelId;
    private bool _cpuOnly;
    private long _lastUseTicks = Environment.TickCount64;
    private volatile bool _disposed;

    /// <param name="idleAfter">How long the server may sit unused before it is stopped; read each time it is checked, so a settings
    /// change applies at once. Zero or less means never.</param>
    /// <param name="root">The brain folder; null for <see cref="LocalBrainLocations.DefaultRoot"/>. Tests pass their own.</param>
    public LocalBrainServer(Func<TimeSpan> idleAfter, string? root = null)
    {
        ArgumentNullException.ThrowIfNull(idleAfter);
        _idleAfter = idleAfter;
        _root = root;
        _idleTimer = new Timer(_ => OnIdleTick(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    /// <summary>Whether the runtime and this model are both installed in the default brain folder.</summary>
    public static bool IsInstalled(LocalBrainModel m) => LocalBrainLocations.IsInstalled(m);

    /// <summary>The key of the running server, or null when it is not running.</summary>
    public string? ApiKey => Volatile.Read(ref _endpoint)?.ApiKey;

    /// <summary>The address of the running server, or null when it is not running.</summary>
    public string? BaseUrl => Volatile.Read(ref _endpoint)?.BaseUrl;

    /// <summary>The running server's endpoint, or null.</summary>
    public LocalBrainEndpoint? Endpoint => IsRunning ? Volatile.Read(ref _endpoint) : null;

    public bool IsRunning => _process is { } p && !HasExited(p) && _endpoint is not null;

    /// <summary>True once a GPU load failed and the CPU worked: later starts go straight to the CPU.</summary>
    public bool CpuOnly => _cpuOnly;

    /// <summary>Starts the server with <paramref name="model"/> (or restarts it with another model) and waits until it answers /health.
    /// Returns the base URL; read <see cref="ApiKey"/> afterwards, or use <see cref="EnsureEndpointAsync"/> to get both at once.</summary>
    public async Task<string> EnsureRunningAsync(LocalBrainModel model, CancellationToken ct) =>
        (await EnsureEndpointAsync(model, ct).ConfigureAwait(false)).BaseUrl;

    /// <summary>Like <see cref="EnsureRunningAsync"/>, but returns the address, key and model name together.</summary>
    /// <exception cref="LocalBrainServerException">Not installed, or the server did not start (the message has its last error lines).</exception>
    public async Task<LocalBrainEndpoint> EnsureEndpointAsync(LocalBrainModel model, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(model);
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            TouchIdle();
            if (IsRunning && _modelId == model.Id && _endpoint is { } running) return running;
            StopLocked();

            var exe = LocalBrainLocations.ServerExe(_root);
            var modelPath = LocalBrainLocations.ModelFile(model, _root);
            if (!File.Exists(exe)) throw new LocalBrainServerException("The built-in brain is not set up yet. Install a model in Settings > Brains.");
            if (!LocalBrainLocations.IsModelInstalled(model, _root))
                throw new LocalBrainServerException($"{model.Title} is not installed. Install it in Settings > Brains.");

            var gpu = !_cpuOnly;
            // The vision add-on, when installed, lets the model read screenshots ("what's on my screen").
            var mmproj = LocalBrainLocations.IsVisionInstalled(model, _root) ? LocalBrainLocations.VisionFile(model, _root) : null;
            for (var attempt = 0; ; attempt++)
            {
                var result = await StartOnceAsync(exe, modelPath, model.Id, gpu, linked.Token, mmproj).ConfigureAwait(false);
                if (result.Endpoint is { } endpoint)
                {
                    if (!gpu) _cpuOnly = true;
                    _modelId = model.Id;
                    Volatile.Write(ref _endpoint, endpoint);
                    TouchIdle();
                    return endpoint;
                }
                if (attempt >= 3) throw Failed(result.Error);
                if (result.PortTaken) continue; // another program took the port between picking and binding: pick again
                if (gpu && result.Exited) { gpu = false; continue; } // the GPU (Vulkan) load failed: once more, on the CPU only
                throw Failed(result.Error);
            }
        }
        finally { _gate.Release(); }
    }

    /// <summary>Marks the server as used now, so the idle timer starts over. Call before and after each request.</summary>
    public void TouchIdle() => Interlocked.Exchange(ref _lastUseTicks, Environment.TickCount64);

    /// <summary>Stops the server if it runs. Waits for a start in progress to finish first.</summary>
    public async Task StopAsync()
    {
        if (_disposed) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { StopLocked(); }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _idleTimer.Dispose();
        _lifetime.Cancel(); // a start in progress gives up at once
        var entered = _gate.Wait(TimeSpan.FromSeconds(10));
        try { StopLocked(); }
        finally { if (entered) _gate.Release(); }
        _job?.Dispose(); // closing the job kills anything still in it
        _job = null;
        _lifetime.Dispose();
    }

    private readonly record struct StartResult(LocalBrainEndpoint? Endpoint, string Error, bool Exited, bool PortTaken);

    private async Task<StartResult> StartOnceAsync(string exe, string modelPath, string alias, bool gpu, CancellationToken ct, string? mmprojPath = null)
    {
        var port = FreeLoopbackPort();
        var key = NewKey();
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var arg in LocalBrainLaunch.Arguments(modelPath, port, alias, gpu, mmprojPath)) start.ArgumentList.Add(arg);
        // llama.cpp reads LLAMA_ARG_* settings from the environment; none of the user's may change how MoonLeap's copy runs.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(name);
        start.Environment["LLAMA_API_KEY"] = key; // not on the command line, where any process list would show it

        lock (_stderr) _stderr.Clear();
        Process process;
        try { process = Process.Start(start) ?? throw new LocalBrainServerException("Could not start the built-in brain."); }
        catch (System.ComponentModel.Win32Exception ex) { throw new LocalBrainServerException("Could not start the built-in brain: " + ex.Message, ex); }
        _process = process;
        AddToJob(process);
        process.ErrorDataReceived += (_, e) => Remember(e.Data);
        process.OutputDataReceived += (_, e) => Remember(e.Data);
        process.BeginErrorReadLine();
        process.BeginOutputReadLine(); // both pipes are drained, or a full pipe would stall the server mid-load

        var baseUrl = $"http://127.0.0.1:{port}";
        var deadline = Stopwatch.StartNew();
        try
        {
            while (deadline.Elapsed < StartTimeout)
            {
                if (HasExited(process))
                {
                    process.WaitForExit(); // let the last stderr lines arrive
                    var tail = Tail();
                    StopLocked();
                    var portTaken = tail.Contains("bind", StringComparison.OrdinalIgnoreCase) || tail.Contains("address already in use", StringComparison.OrdinalIgnoreCase);
                    return new(null, tail, Exited: true, PortTaken: portTaken);
                }
                // The key goes only to our own child: another program that grabbed the port first would otherwise receive it.
                var owner = MoonLeap.Platform.Windows.Security.NativeTrust.ListeningOwner(port);
                if (owner is { } pid && pid != process.Id)
                {
                    StopLocked();
                    return new(null, $"Another program (process {pid}) took port {port}.", Exited: true, PortTaken: true);
                }
                if (owner is not null && await IsHealthyAsync(baseUrl, key, ct).ConfigureAwait(false))
                    return new(new LocalBrainEndpoint(baseUrl + "/v1", key, alias, gpu), "", Exited: false, PortTaken: false);
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            StopLocked(); // cancelled: leave nothing running
            throw;
        }
        var lines = Tail();
        StopLocked();
        return new(null, $"It did not become ready within {StartTimeout.TotalSeconds:0} seconds." + (lines.Length > 0 ? "\n" + lines : ""), Exited: false, PortTaken: false);
    }

    /// <summary>200 means the model is loaded; 503 means it is still loading; nothing listening yet is a failed connect.</summary>
    private static async Task<bool> IsHealthyAsync(string baseUrl, string key, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/health");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; } // one slow answer while loading
    }

    private void StopLocked()
    {
        Volatile.Write(ref _endpoint, null);
        _modelId = null;
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!HasExited(process))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        finally { process.Dispose(); }
    }

    private void OnIdleTick()
    {
        if (_disposed || _process is null) return;
        var limit = _idleAfter();
        if (limit <= TimeSpan.Zero) return;
        if (Environment.TickCount64 - Interlocked.Read(ref _lastUseTicks) < (long)limit.TotalMilliseconds) return;
        if (!_gate.Wait(0)) return; // busy starting: not idle
        try
        {
            if (!_disposed && Environment.TickCount64 - Interlocked.Read(ref _lastUseTicks) >= (long)limit.TotalMilliseconds) StopLocked();
        }
        finally { _gate.Release(); }
    }

    private static LocalBrainServerException Failed(string detail)
    {
        var text = "The built-in brain did not start.";
        if (detail.Length > 0) text += "\n" + detail;
        return new LocalBrainServerException(text);
    }

    private void Remember(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (_stderr)
        {
            _stderr.Enqueue(line.Length > 400 ? line[..400] : line);
            while (_stderr.Count > StderrLines) _stderr.Dequeue();
        }
    }

    /// <summary>The last lines the server printed that look like problems (else simply the last lines), for the error message.</summary>
    private string Tail()
    {
        string[] lines;
        lock (_stderr) lines = [.. _stderr];
        var problems = lines.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("fail", StringComparison.OrdinalIgnoreCase)
            || l.Contains("unable", StringComparison.OrdinalIgnoreCase) || l.Contains("bind", StringComparison.OrdinalIgnoreCase)).ToArray();
        return string.Join("\n", (problems.Length > 0 ? problems : lines).TakeLast(6));
    }

    private static bool HasExited(Process p)
    {
        try { return p.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Puts the server in a job that kills it when the job's last handle closes, which Windows does when MoonLeap exits for any reason.
    /// There is a short moment between the start and this call; only a crash of MoonLeap exactly then could leave the server running.
    /// </summary>
    private unsafe void AddToJob(Process process)
    {
        try
        {
            if (_job is null)
            {
                var job = PInvoke.CreateJobObject(null, null);
                if (job.IsInvalid) { job.Dispose(); return; }
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                if (!PInvoke.SetInformationJobObject((HANDLE)job.DangerousGetHandle(), JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, &info, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)))
                {
                    job.Dispose();
                    return;
                }
                _job = job;
            }
            PInvoke.AssignProcessToJobObject(_job, process.SafeHandle);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException) { }
    }
}
