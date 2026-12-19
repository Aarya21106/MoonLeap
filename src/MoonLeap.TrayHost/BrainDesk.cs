using System.Collections.Concurrent;
using System.Diagnostics;
using MoonLeap.Brain;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;
using MoonLeap.Platform.Windows.Brains;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.TrayHost;

/// <summary>
/// Asks the brain the router picks, trying the next one if it is unreachable or refuses. Cloud tokens are counted per day so the daily
/// limit holds across restarts. Keys come from <see cref="BrainKeyVault"/> and go only to their own provider.
/// </summary>
internal static class BrainDesk
{
    // No redirects: a redirect would carry headers such as x-api-key to another address. Each call has its own timeout.
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    static readonly string LedgerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "brain-usage.json");
    static readonly Lock LedgerLock = new();
    static readonly ConcurrentDictionary<string, string> PickedModels = new(); // local server -> the model picked when none was chosen

    static int idleMinutes = 10;
    /// <summary>The built-in brain's llama.cpp server: started on first use, stopped after the idle time, killed with MoonLeap.</summary>
    static readonly Lazy<LocalBrainServer> BuiltIn = new(() => new LocalBrainServer(() => TimeSpan.FromMinutes(Volatile.Read(ref idleMinutes))));

    /// <summary>Stops the built-in brain if it is running (on exit; the job object also ends it if MoonLeap is killed).</summary>
    public static void Shutdown()
    {
        if (BuiltIn.IsValueCreated) BuiltIn.Value.Dispose();
    }

    public sealed record Outcome(BrainReply? Reply, BrainTier Tier, string Notes);

    static BrainSettings? current;

    static bool Usable(BrainProvider p) => p == BrainProvider.BuiltIn
        ? current is not null && LocalBrainCatalog.Find(current.BuiltInModel) is { } m && LocalBrainServer.IsInstalled(m)
        : !BrainCatalog.NeedsKey(p) || BrainKeyVault.Exists(p);

    public static int CloudTokensToday()
    {
        lock (LedgerLock) return Ledger().UsedOn(DateOnly.FromDateTime(DateTime.Now));
    }

    static TokenLedger Ledger()
    {
        try { return TokenLedger.FromJson(File.Exists(LedgerPath) ? File.ReadAllText(LedgerPath) : null); }
        catch (IOException) { return TokenLedger.FromJson(null); }
    }

    static void AddCloudTokens(int tokens)
    {
        lock (LedgerLock)
        {
            try
            {
                var ledger = Ledger();
                ledger.Add(DateOnly.FromDateTime(DateTime.Now), tokens);
                Directory.CreateDirectory(Path.GetDirectoryName(LedgerPath)!);
                File.WriteAllText(LedgerPath + ".tmp", ledger.ToJson());
                File.Move(LedgerPath + ".tmp", LedgerPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The tier of the brain the router would try first for <paramref name="task"/>; null when none could be used.</summary>
    public static BrainTier? PreferredTier(BrainSettings settings, BrainTask task, string? foregroundApp)
    {
        current = settings;
        var route = BrainRouter.Route(settings, task, foregroundApp, CloudTokensToday(), Usable);
        return route.Candidates.Count == 0 ? null : route.Candidates[0].Tier;
    }

    /// <summary>Whether any brain could take <paramref name="task"/> now (configured, allowed, within the daily cloud budget), without asking it.</summary>
    public static bool CanRoute(BrainSettings settings, BrainTask task, string? foregroundApp)
    {
        current = settings;
        return BrainRouter.Route(settings, task, foregroundApp, CloudTokensToday(), Usable).Candidates.Count > 0;
    }

    public static async Task<Outcome> AskAsync(BrainSettings settings, BrainTask task, BrainRequest request, string? foregroundApp, CancellationToken ct)
    {
        current = settings;
        Volatile.Write(ref idleMinutes, settings.BuiltInIdleMinutes);
        var route = BrainRouter.Route(settings, task, foregroundApp, CloudTokensToday(), Usable);
        if (route.Candidates.Count == 0) return new(null, BrainTier.Local, route.Reason);
        var notes = new List<string>();
        foreach (var candidate in route.Candidates)
        {
            var name = BrainCatalog.DisplayName(candidate.Provider);
            if (candidate.Provider == BrainProvider.BuiltIn)
            {
                if (await AskBuiltInAsync(settings, request, ct) is { } built) return new(built, BrainTier.Local, string.Join("; ", notes));
                notes.Add(lastBuiltInNote);
                continue;
            }
            if (BrainCatalog.Resolve(settings, candidate.Provider) is not { } where || string.IsNullOrEmpty(where.BaseUrl))
            {
                notes.Add($"{name}: the address is not allowed (https, or a server on this PC)");
                continue;
            }
            var key = BrainCatalog.NeedsKey(candidate.Provider) || candidate.Provider == BrainProvider.Custom ? BrainKeyVault.Load(candidate.Provider) : null;
            // Ollama installed but not running: start it the way the user would, then try once more.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var model = where.Model.Length > 0 ? where.Model : await PickModelAsync(candidate.Provider, where.BaseUrl, key, ct);
                    if (model is null) { notes.Add($"{name}: no model chosen (Settings > Brains)"); break; }
                    var brain = BrainFactory.Create(candidate.Provider, candidate.Tier, where.BaseUrl, model, key, Http, TimeSpan.FromSeconds(settings.TimeoutSeconds));
                    var reply = await brain.CompleteAsync(request, ct);
                    if (candidate.Tier == BrainTier.Cloud) AddCloudTokens(reply.InputTokens + reply.OutputTokens);
                    return new(reply, candidate.Tier, string.Join("; ", notes));
                }
                catch (BrainException ex) when (attempt == 0 && ex.Failure == BrainFailure.Unreachable && candidate.Provider == BrainProvider.Ollama
                    && candidate.Tier == BrainTier.Local)
                {
                    if (await OllamaStarter.TryStartAsync(where.BaseUrl, ct)) continue; // started: try once more
                    notes.Add($"{name}: {ex.Message}");
                    break;
                }
                catch (BrainException ex) { notes.Add($"{name}: {ex.Message}"); break; }
            }
        }
        return new(null, BrainTier.Local, string.Join("; ", notes));
    }

    /// <summary>
    /// The streaming route for the agent: the same router and privacy routing as <see cref="AskAsync"/>, the reply piece by piece.
    /// The first candidate that gives a piece wins; a failure before the first piece moves on to the next one. When nothing can stream
    /// (no candidate, a server that is down, a brain with no streaming) it throws <see cref="NotSupportedException"/> so the agent
    /// falls back to the one-shot call (which also starts Ollama and reports why a brain was skipped).
    /// </summary>
    public static async IAsyncEnumerable<string> StreamAsync(BrainSettings settings, BrainTask task, BrainRequest request, string? foregroundApp,
        Action<BrainTier>? onTier, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        current = settings;
        Volatile.Write(ref idleMinutes, settings.BuiltInIdleMinutes);
        var route = BrainRouter.Route(settings, task, foregroundApp, CloudTokensToday(), Usable);
        if (route.Candidates.Count == 0) throw new NotSupportedException("no brain to stream from");
        BrainException? last = null;
        foreach (var candidate in route.Candidates)
        {
            IBrain? brain;
            try { brain = await CreateForStreamAsync(settings, candidate, ct); }
            catch (BrainException ex) { last = ex; continue; }
            catch (LocalBrainServerException ex) { last = new BrainException(BrainFailure.Unreachable, ex.Message); continue; }
            if (brain is null) continue;
            var pieces = brain.StreamAsync(request, ct).GetAsyncEnumerator(ct);
            bool got = false, failed = false;
            int chars = 0;
            try
            {
                while (true)
                {
                    string? piece = null;
                    try { if (await pieces.MoveNextAsync()) piece = pieces.Current; }
                    catch (BrainException ex) when (!got) { last = ex; failed = true; }
                    catch (NotSupportedException) when (!got) { failed = true; }
                    if (failed || piece is null) break;
                    if (!got) { got = true; onTier?.Invoke(candidate.Tier); }
                    chars += piece.Length;
                    yield return piece;
                }
            }
            finally
            {
                await pieces.DisposeAsync();
                if (got && candidate.Tier == BrainTier.Cloud)
                    AddCloudTokens((request.Messages.Sum(m => m.Content.Length) + chars) / 4); // a stream reports no usage: an estimate
                if (got && candidate.Provider == BrainProvider.BuiltIn && BuiltIn.IsValueCreated) BuiltIn.Value.TouchIdle();
            }
            if (got) yield break;
        }
        if (last is { Failure: not BrainFailure.Unreachable and not BrainFailure.NotConfigured }) throw last;
        throw new NotSupportedException("no brain could stream");
    }

    static async Task<IBrain?> CreateForStreamAsync(BrainSettings settings, BrainCandidate candidate, CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        if (candidate.Provider == BrainProvider.BuiltIn)
        {
            if (LocalBrainCatalog.Find(settings.BuiltInModel) is not { } model || !LocalBrainServer.IsInstalled(model)) return null;
            var server = BuiltIn.Value;
            server.TouchIdle();
            var ep = await server.EnsureEndpointAsync(model, CancellationToken.None).WaitAsync(ct);
            return BrainFactory.Create(BrainProvider.BuiltIn, BrainTier.Local, ep.BaseUrl, ep.Model, ep.ApiKey, Http, timeout);
        }
        if (BrainCatalog.Resolve(settings, candidate.Provider) is not { } where || string.IsNullOrEmpty(where.BaseUrl)) return null;
        var key = BrainCatalog.NeedsKey(candidate.Provider) || candidate.Provider == BrainProvider.Custom ? BrainKeyVault.Load(candidate.Provider) : null;
        var name = where.Model.Length > 0 ? where.Model : await PickModelAsync(candidate.Provider, where.BaseUrl, key, ct);
        return name is null ? null : BrainFactory.Create(candidate.Provider, candidate.Tier, where.BaseUrl, name, key, Http, timeout);
    }

    static string lastBuiltInNote = "";

    static async Task<BrainReply?> AskBuiltInAsync(BrainSettings settings, BrainRequest request, CancellationToken ct)
    {
        if (LocalBrainCatalog.Find(settings.BuiltInModel) is not { } model || !LocalBrainServer.IsInstalled(model))
        {
            lastBuiltInNote = "Built-in: no model installed (Settings > Brains)";
            return null;
        }
        var server = BuiltIn.Value;
        try
        {
            server.TouchIdle();
            // The first call loads the model (seconds, longer on the CPU). The load is not tied to this command's time limit, so a slow
            // first load finishes in the background and the next command finds the brain ready instead of starting the load again.
            var ep = await server.EnsureEndpointAsync(model, CancellationToken.None).WaitAsync(ct);
            var brain = BrainFactory.Create(BrainProvider.BuiltIn, BrainTier.Local, ep.BaseUrl, ep.Model, ep.ApiKey, Http, TimeSpan.FromSeconds(settings.TimeoutSeconds));
            var reply = await brain.CompleteAsync(request, ct);
            server.TouchIdle();
            return reply;
        }
        catch (LocalBrainServerException ex) { lastBuiltInNote = $"Built-in: {ex.Message}"; }
        catch (BrainException ex) { lastBuiltInNote = $"Built-in: {ex.Message}"; }
        return null;
    }

    /// <summary>No model chosen for a local server: use what it has, preferring Gemma (small and good at short rewrites).</summary>
    static async Task<string?> PickModelAsync(BrainProvider provider, string baseUrl, string? key, CancellationToken ct)
    {
        if (BrainCatalog.TierOf(provider, baseUrl) != BrainTier.Local) return null;
        if (PickedModels.TryGetValue(baseUrl, out var known)) return known;
        var models = await BrainFactory.ListModelsAsync(provider, baseUrl, key, Http, ct);
        var pick = models.Where(m => m.Contains("gemma", StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Length).FirstOrDefault() ?? models.FirstOrDefault();
        if (pick is not null) PickedModels[baseUrl] = pick;
        return pick;
    }

    /// <summary>
    /// Starts Ollama when it is installed but not running, so choosing Ollama as the local brain just works. Prefers the user's
    /// "ollama app.exe" (the tray app, as if the user started it), else runs "ollama serve" hidden. One start at a time; callers that
    /// arrive meanwhile wait for the same start. A failed start is not tried again for a minute. Only the official install folders are
    /// used (never PATH, where any program could plant an "ollama.exe"), and only a file with a valid Ollama Authenticode signature runs.
    /// </summary>
    static class OllamaStarter
    {
        static readonly Lock Gate = new();
        static Task<bool>? starting;
        static DateTime lastFailedUtc = DateTime.MinValue;

        public static async Task<bool> TryStartAsync(string baseUrl, CancellationToken ct)
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || !uri.IsLoopback) return false;
            var versionUrl = new Uri(uri, "/api/version");
            Task<bool> task;
            lock (Gate)
            {
                if (starting is null || starting.IsCompleted)
                {
                    if (DateTime.UtcNow - lastFailedUtc < TimeSpan.FromMinutes(1)) return false;
                    starting = StartAndWaitAsync(versionUrl);
                }
                task = starting;
            }
            // The start is not tied to this command: if the command gives up, Ollama still comes up for the next one.
            bool ok = await task.WaitAsync(ct);
            return ok;
        }

        static async Task<bool> StartAndWaitAsync(Uri versionUrl)
        {
            bool ok = false;
            try
            {
                if (await AnswersAsync(versionUrl)) return ok = true; // it came up in the meantime
                if (Launch() is not { } how) return false;
                Console.WriteLine($"  Started Ollama ({how})");
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
                while (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(500);
                    if (await AnswersAsync(versionUrl)) return ok = true;
                }
                Console.WriteLine("  Ollama did not answer within 15 s");
                return false;
            }
            finally
            {
                if (!ok) lock (Gate) lastFailedUtc = DateTime.UtcNow;
            }
        }

        static async Task<bool> AnswersAsync(Uri versionUrl)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                using var response = await Http.GetAsync(versionUrl, cts.Token);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
        }

        /// <summary>Starts Ollama; returns how ("ollama app.exe" or "ollama serve"), or null when it is not installed or will not start.</summary>
        static string? Launch()
        {
            var exe = FindOllama();
            var dir = exe is null ? DefaultDir() : Path.GetDirectoryName(exe)!;
            var app = Path.Combine(dir, "ollama app.exe");
            try
            {
                if (File.Exists(app) && !Signed(app)) { Console.WriteLine($"  Not starting {app}: it has no valid Ollama signature"); return null; }
                if (File.Exists(app))
                {
                    using var p = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir });
                    return p is null ? null : "ollama app.exe";
                }
                if (exe is null) return null;
                var serve = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir, WindowStyle = ProcessWindowStyle.Hidden };
                serve.ArgumentList.Add("serve");
                using var s = Process.Start(serve);
                return s is null ? null : "ollama serve";
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                Console.WriteLine($"  Could not start Ollama: {ex.Message}");
                return null;
            }
        }

        static string DefaultDir() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama");

        static bool Signed(string path) => MoonLeap.Platform.Windows.Security.NativeTrust.IsValidlySigned(path, "Ollama");

        /// <summary>ollama.exe in the per-user or the machine-wide install folder, with a valid Ollama signature; never from PATH.</summary>
        static string? FindOllama()
        {
            foreach (var dir in new[] { DefaultDir(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama") })
            {
                var candidate = Path.Combine(dir, "ollama.exe");
                if (!File.Exists(candidate)) continue;
                if (Signed(candidate)) return candidate;
                Console.WriteLine($"  Not starting {candidate}: it has no valid Ollama signature");
            }
            return null;
        }
    }

    /// <summary>--ask "…": one question to the brain the router picks; prints the brain, tier, time and tokens. --local / --cloud force a mode.</summary>
    public static async Task<int> RunCliAsync(string? question, IReadOnlyCollection<string> args)
    {
        if (string.IsNullOrWhiteSpace(question)) { Console.WriteLine("Usage: MoonLeap.TrayHost --ask \"say hi in 3 words\" [--local|--cloud]"); return 2; }
        var settings = SettingsStore.LoadFromDisk().Brains;
        settings.Enabled = true;
        if (args.Contains("--local")) settings.Mode = BrainMode.LocalOnly;
        if (args.Contains("--cloud")) settings.Mode = BrainMode.CloudOnly;
        var request = new BrainRequest([new("system", "You are MoonLeap, a helpful Windows assistant. Answer briefly."), new("user", question)], MaxTokens: 200, Temperature: 0.3);
        var timer = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds + 5));
        var outcome = await AskAsync(settings, BrainTask.Answer, request, null, cts.Token);
        Shutdown(); // --ask is one question: do not leave the built-in brain running
        if (outcome.Reply is not { } reply)
        {
            Console.WriteLine($"No brain answered: {outcome.Notes}");
            return 1;
        }
        if (outcome.Notes.Length > 0) Console.WriteLine($"  (skipped: {outcome.Notes})");
        Console.WriteLine($"brain: {BrainCatalog.DisplayName(reply.Provider)} · {reply.Model} · {outcome.Tier.ToString().ToLowerInvariant()} · {reply.Elapsed.TotalMilliseconds:0} ms (total {timer.ElapsedMilliseconds} ms) · {reply.InputTokens} in + {reply.OutputTokens} out tokens");
        Console.WriteLine(reply.Text.Trim());
        return 0;
    }
}
