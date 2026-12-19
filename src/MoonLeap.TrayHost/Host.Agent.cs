using System.Diagnostics;
using MoonLeap.Core.Agent;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Automation;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// Agent mode (Phase 7): when neither the rules nor a one-line rewrite can do what was said, a brain reads the window in front (its UI
// Automation table) and acts on it step by step. Every step goes through the screen actor, which re-checks its target and passes the
// SafetyGate as an agent's action; what the gate wants confirmed is asked out loud. Esc twice within a second stops the run.
internal sealed partial class MoonLeapHost
{
    CancellationTokenSource? agentRun;
    bool escapeWired;
    LowLevelHotkeyHook? stopKeys;                // the keyboard hook that carries Esc-twice (and the takeover key watch)
    List<ActionTiming>? benchTimings;            // --agent-bench: the run's per-action timings, printed at the end
    static readonly string LatencyLog = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "logs", "agent-latency.jsonl");

    /// <summary>The understand fallback: guide questions go straight to the agent; otherwise a one-line rewrite first, then the agent.</summary>
    async Task<bool> TryBrainRewriteAsync(string transcript)
    {
        if (AgentPrompt.IsGuideGoal(transcript) && AgentReady(transcript))
            return !await ConfirmWindowAsync(transcript) || await RunAgentAsync(transcript) is not null;
        // Only an order goes to a brain: a statement ("i opened chrome yesterday") or small talk must never become an action.
        var verdict = TaskIntentClassifier.Classify(transcript);
        if (!verdict.MayRewrite)
        {
            Console.WriteLine($"  -> not a command ({verdict.Kind}): {verdict.Reply}");
            notch.Show(NotchKind.Warning, verdict.Reply, NotchPolicy.TailForDisplay(transcript.Trim(), 40));
            return true;
        }
        if (await TryOneLineRewriteAsync(transcript)) return true;
        if (!verdict.MayStartAgent || !AgentReady(transcript))
        {
            if (!verdict.MayStartAgent) { notch.Show(NotchKind.Warning, TaskIntentClassifier.NotACommandReply, NotchPolicy.TailForDisplay(transcript.Trim(), 40)); return true; }
            return false;
        }
        return !await ConfirmWindowAsync(transcript) || await RunAgentAsync(transcript) is not null;
    }

    /// <summary>"Do it in Chrome?" before the agent acts on a window the user did not name or point at. False when the user said no.</summary>
    async Task<bool> ConfirmWindowAsync(string transcript)
    {
        var app = KeyboardInjector.ForegroundAppName();
        if (!TaskIntentClassifier.NeedsWindowConfirm(transcript, app)) return true;
        var question = $"Do it in {(string.IsNullOrEmpty(app) ? "the window in front" : app)}?";
        if (dry) { Console.WriteLine($"  (dry run) would ask: {question}"); return true; }
        if (await AskAsync(question, keyOnly: true)) return true;
        Console.WriteLine("  Not done: you said no.");
        notch.Show(NotchKind.Warning, "Not done", "Name the app, or say \"this\"");
        return false;
    }

    /// <summary>The user's own words (not a brain's), agent mode on, a sentence of a few words that is not a "don't", and a brain to ask.</summary>
    bool AgentReady(string transcript)
    {
        var cfg = Cfg();
        var said = transcript.Trim();
        return !SafetyGate.IsUntrusted(origin) && agentRun is null && cfg.Agent.Enabled && cfg.Brains.Enabled
            && said.Length is >= 6 and <= 500 && said.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2
            && CommandRewriter.WorthAsking(said)
            && BrainDesk.CanRoute(cfg.Brains, BrainTask.Agent, KeyboardInjector.ForegroundAppName());
    }

    static ActMode ModeOf(ActModeSetting setting) => setting switch
    {
        ActModeSetting.DryRun => ActMode.DryRun,
        ActModeSetting.Drive => ActMode.Drive,
        _ => ActMode.Background,
    };

    /// <summary>Runs one agent task on the window in front. Null when it could not start (another run is going).</summary>
    async Task<AgentRunResult?> RunAgentAsync(string goal, ActMode? forcedMode = null, BrainSettings? brains = null)
    {
        var cfg = Cfg();
        brains ??= cfg.Brains;
        var mode = dry ? ActMode.DryRun : forcedMode ?? ModeOf(cfg.Agent.Mode);
        var limits = new AgentLimits(cfg.Agent.MaxSteps, MaxTokens: 40_000,
            WallTime: TimeSpan.FromSeconds(Math.Clamp(cfg.Agent.StepTimeoutSeconds * cfg.Agent.MaxSteps, 60, 600)),
            StepTimeout: TimeSpan.FromSeconds(Math.Max(cfg.Agent.StepTimeoutSeconds, brains.TimeoutSeconds + 5)), Mode: mode); // never cut off a brain mid-reply
        using var run = new CancellationTokenSource();
        if (Interlocked.CompareExchange(ref agentRun, run, null) is not null) return null;
        // One acting agent at a time across processes: a second MoonLeap (or a model that started one) is refused. Released on exit or crash.
        using var agentLock = AgentLock.TryAcquire();
        if (agentLock is null)
        {
            Interlocked.CompareExchange(ref agentRun, null, run);
            Console.WriteLine($"  agent refused: {AgentLock.RefusedMessage}");
            notch.Show(NotchKind.Warning, "Agent already running", "Stop it first (Esc twice)");
            return null;
        }
        WireEscape(hook);
        // No push-to-talk hook (e.g. --say): a keyboard hook just for this run, so Esc twice still stops it.
        LowLevelHotkeyHook? runKeys = null;
        if (hook is null && !escapeWired)
        {
            runKeys = new LowLevelHotkeyHook();
            try { runKeys.Start(); WireEscapeTo(runKeys); }
            catch (InvalidOperationException ex) { Console.WriteLine($"  (no Esc-twice stop: {ex.Message})"); runKeys.Dispose(); runKeys = null; }
        }
        var app = KeyboardInjector.ForegroundAppName();
        BrainTier? tier = null;

        // The user wins: in Drive mode (the real mouse and keys), a real mouse move, click, wheel turn or key press ends the run.
        // MoonLeap's own input carries a tag the detector ignores. Not in guide or teach mode, where nothing acts on the user's screen.
        var takeover = new TakeoverDetector();
        int tookOver = 0;
        LowLevelMouseHook? mouseWatch = null;
        LowLevelHotkeyHook? keyWatch = null;
        void TookOver()
        {
            if (Interlocked.Exchange(ref tookOver, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Console.WriteLine("  (you took over: stopping the agent)");
                notch.Show(NotchKind.Warning, "You took over", "MoonLeap stopped");
                try { run.Cancel(); } catch (ObjectDisposedException) { }
            });
        }
        var shown = AgentPrompt.OneLine(goal, 80);
        Console.WriteLine($"  agent ({mode}, {(AgentPrompt.IsGuideGoal(goal) ? "guide, " : "")}max {limits.MaxSteps} steps): \"{shown}\"  Esc twice stops");
        notch.Show(NotchKind.Working, "Working on it", NotchPolicy.TailForDisplay(goal, 40));

        async Task<BrainReply> Ask(BrainRequest request, CancellationToken ct)
        {
            if (Environment.GetEnvironmentVariable("MOONLEAP_AGENT_TRACE") == "1")
                Console.WriteLine($"    ---- sent ({request.Messages.Count} messages), last:\n{request.Messages[^1].Content}\n    ----");
            // Routed on the screen this turn reads, not the app the run started on: a privacy app (or a password manager's popup) that
            // came to the front keeps this turn off the cloud.
            var outcome = await BrainDesk.AskAsync(brains, BrainTask.Agent, request, PrivacyScreen.RouteApp(lastSnapshot, app), ct);
            if (outcome.Reply is not { } reply)
                throw new BrainException(BrainFailure.NotConfigured, outcome.Notes.Length > 0 ? outcome.Notes : "no brain is available (Settings > Brains)");
            tier = outcome.Tier;
            Console.WriteLine($"    brain {reply.Model} ({outcome.Tier.ToString().ToLowerInvariant()}) {reply.Elapsed.TotalMilliseconds:0} ms, {reply.InputTokens}+{reply.OutputTokens} tokens");
            foreach (var line in reply.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                Console.WriteLine($"    | {AgentPrompt.OneLine(line, 100)}");
            return reply;
        }

        // Keys and opens are answered with a deliberate Y only: a spoken "yes" could come from the room or from audio on the screen.
        // A countdown with Cancel / Now: running out is NO for anything that sends, pays, deletes, signs in or the gate calls risky.
        async Task<bool> Confirm(AgentCommand command, ActResult result)
        {
            var question = ConfirmQuestion(command, result, lastSnapshot);
            bool keyOnly = command is PressCommand or OpenCommand or TypeCommand;
            bool critical = CountdownConfirm.IsCritical(question) || SafetyGate.IsRisky(result.Detail) || command is ClickCommand;
            takeover.Suspend(true); // the user's answer (a key, a click on the countdown) is not a takeover
            try
            {
                return await AskAsync(question, keyOnly: keyOnly, countdown: new CountdownConfirm(TimeSpan.FromSeconds(Math.Max(5, cfg.Commands.AnswerTimeoutSeconds)), critical, keyOnly));
            }
            finally { takeover.Suspend(false); }
        }

        void RecordTiming(ActionTiming t)
        {
            Console.WriteLine($"    time: turn {t.Turn} {t.Kind} {t.Status}  obs {t.Obs:0} net {t.Net:0} inf {t.Inf:0} line {t.Line:0} disp {t.Disp:0} app {t.App:0} ms{(t.Streamed ? " (streamed)" : "")} {t.Change}");
            benchTimings?.Add(t);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LatencyLog)!);
                File.AppendAllText(LatencyLog, t.ToJson() + "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the log is a convenience */ }
        }

        var previousOrigin = origin;
        origin = ActionOrigin.Agent;
        AgentRunResult result;
        try
        {
            // The brain risk check only when the user turned it on (it costs tokens); otherwise the offline heuristic alone decides.
            IScreenActor inner = cfg.Agent.BrainRiskCheck
                ? new WindowsScreenActor { RiskDecider = new BrainRiskDecider(async (request, ct) =>
                    (await BrainDesk.AskAsync(brains, BrainTask.Agent, request, PrivacyScreen.RouteApp(lastSnapshot, app), ct)).Reply
                    ?? throw new BrainException(BrainFailure.NotConfigured, "no brain for the risk check")) }
                : CreateScreenActor();
            var actor = new HostActor(this, inner);
            var options = new AgentRunOptions
            {
                // The same router and privacy routing as Ask; a brain that cannot stream falls back to Ask inside the loop.
                Stream = Environment.GetEnvironmentVariable("MOONLEAP_AGENT_STREAM") == "0" ? null
                    : (request, ct) => BrainDesk.StreamAsync(brains, BrainTask.Agent, request, PrivacyScreen.RouteApp(lastSnapshot, app),
                        t => { tier = t; Console.WriteLine($"    brain streaming ({t.ToString().ToLowerInvariant()})"); }, ct),
                ProbeOutcome = mode != ActMode.DryRun,
                LocalTier = BrainDesk.PreferredTier(brains, BrainTask.Agent, PrivacyScreen.RouteApp(lastSnapshot, app)) == BrainTier.Local,
                Timings = RecordTiming,
            };
            if (mode == ActMode.Drive && !AgentPrompt.IsGuideGoal(goal) && !AgentPrompt.IsTeachGoal(goal))
            {
                try
                {
                    mouseWatch = new LowLevelMouseHook
                    {
                        Moved = (x, y, extra) => { if (takeover.OnMouseMove(x, y, extra)) TookOver(); },
                        Pressed = extra => { if (takeover.OnMouseButton(extra)) TookOver(); },
                    };
                    mouseWatch.Start();
                }
                catch (InvalidOperationException ex) { Console.WriteLine($"  (no mouse takeover stop: {ex.Message})"); mouseWatch?.Dispose(); mouseWatch = null; }
                if (stopKeys is { } keys)
                {
                    keyWatch = keys;
                    keys.KeyObserver = (vk, down) => { if (takeover.OnKey(vk, down, 0)) TookOver(); };
                }
                takeover.Arm();
            }
            result = await AgentLoop.RunAsync(goal, actor, Ask, Confirm, new Narrator(this), limits, options, run.Token);
        }
        finally
        {
            takeover.Disarm();
            mouseWatch?.Dispose();
            if (keyWatch is not null) keyWatch.KeyObserver = null;
            if (ReferenceEquals(stopKeys, runKeys)) stopKeys = null;
            origin = previousOrigin;
            Interlocked.CompareExchange(ref agentRun, null, run);
            runKeys?.Dispose();
            try { companion?.Rest(); } catch (Exception) { }
        }
        result = result with { Tier = tier ?? result.Tier };
        if (Volatile.Read(ref tookOver) != 0) result = result with { Summary = "You took over, so MoonLeap stopped." };
        var line = FinishLine(result);
        Console.WriteLine($"  -> {(result.Success ? "Done" : result.Cancelled ? "Stopped" : "Not done")}: {result.Summary}  ({line}, {result.Steps} steps, {result.Turns} turns)");
        if (result.Success) notch.Show(NotchKind.Success, "Done · " + line, NotchPolicy.TailForDisplay(result.Summary, 44));
        else notch.Show(NotchKind.Warning, (result.Cancelled ? "Stopped · " : "Not done · ") + line, NotchPolicy.TailForDisplay(result.Summary, 44));
        return result;
    }

    UiSnapshot? lastSnapshot;

    /// <summary>"local · 1.2k tokens · 3.1 s"</summary>
    static string FinishLine(AgentRunResult r)
    {
        var tier = r.Tier?.ToString().ToLowerInvariant() ?? "no brain";
        var tokens = r.Tokens >= 1000 ? $"{r.Tokens / 1000.0:0.0}k" : r.Tokens.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{tier} · {tokens} tokens · {r.Elapsed.TotalSeconds:0.0} s";
    }

    /// <summary>"Click 'Send'?" with the gate's reason.</summary>
    static string ConfirmQuestion(AgentCommand command, ActResult result, UiSnapshot? snapshot)
    {
        string Named(int r) => snapshot?.Find(r) is { Name.Length: > 0 } e ? $"'{AgentPrompt.OneLine(e.Name, 30)}'" : $"#{r}";
        var what = command switch
        {
            ClickCommand c => $"Click {Named(c.Ref)}",
            TypeCommand t => $"Type \"{AgentPrompt.OneLine(t.Text, 30)}\"",
            PressCommand p => $"Press {p.Keys}",
            OpenCommand o => $"Open {AgentPrompt.OneLine(o.Target, 30)}",
            _ => AgentLoop.Describe(command, snapshot),
        };
        var why = AgentPrompt.OneLine(result.Detail, 60);
        return why.Length > 0 ? $"{what}? {why}" : $"{what}?";
    }

    /// <summary>Esc twice within a second stops the running agent (the keyboard hook exists in push-to-talk and --agent modes).</summary>
    void WireEscape(LowLevelHotkeyHook? keys)
    {
        if (keys is null || escapeWired) return;
        escapeWired = true;
        WireEscapeTo(keys);
    }

    void WireEscapeTo(LowLevelHotkeyHook keys)
    {
        stopKeys = keys;
        keys.EscapeTwice += () =>
        {
            if (Volatile.Read(ref agentRun) is not { } running) return;
            Console.WriteLine("  (Esc twice: stopping the agent)");
            try { running.Cancel(); } catch (ObjectDisposedException) { }
        };
    }

    IScreenActor CreateScreenActor() => new WindowsScreenActor();

    /// <summary>
    /// Wraps the Windows actor: remembers the latest screen (so a confirmation can name the element), passes confirmed actions to its
    /// confirmed path, and runs "open X" through the normal reflex path (only a plain "open" the rules understand; as an agent's plan).
    /// </summary>
    sealed class HostActor(MoonLeapHost host, IScreenActor inner) : IConfirmingScreenActor
    {
        public async Task<UiSnapshot?> PerceiveAsync(CancellationToken ct)
        {
            var s = await inner.PerceiveAsync(ct);
            host.lastSnapshot = s;
            return s;
        }

        public Task<ActResult> ExecuteAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct)
            => Audited(command is OpenCommand open ? OpenAsync(open, mode) : inner.ExecuteAsync(command, snapshot, origin, mode, ct), command, snapshot, origin, "");

        // The local audit log: time, origin, verdict, app and the command's verb; never typed text or screen text.
        static async Task<ActResult> Audited(Task<ActResult> work, AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, string suffix)
        {
            var result = await work;
            var verb = command switch
            {
                ClickCommand c => c.Double ? "double click" : c.Right ? "right click" : "click",
                TypeCommand => "type",
                PressCommand p => "press " + p.Keys,
                ScrollCommand => "scroll",
                OpenCommand => "open",
                _ => command.GetType().Name.Replace("Command", "", StringComparison.Ordinal).ToLowerInvariant(),
            };
            ActionAudit.Default.Record(origin, result.Status + suffix, snapshot?.App, verb);
            return result;
        }

        // Never re-run an agent's action as the user's own (Reflex): an actor that cannot run it as confirmed refuses it.
        public Task<ActResult> ExecuteConfirmedAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct)
            => inner is IConfirmingScreenActor confirming ? Audited(confirming.ExecuteConfirmedAsync(command, snapshot, origin, mode, ct), command, snapshot, origin, " (confirmed)")
                : Task.FromResult(new ActResult(ActStatus.Refused, "this action needs a confirmation the screen actor cannot carry"));

        async Task<ActResult> OpenAsync(OpenCommand open, ActMode mode)
        {
            var line = $"open {AgentPrompt.OneLine(open.Target, 80)}";
            bool opens = IntentParser.Parse(line) switch
            {
                AppIntent { Command: { Verb: CommandVerb.Open, Then: null, All: false } } => true,
                SystemSettingsIntent { Close: false } => true,
                _ => false,
            };
            if (!opens || !IsPlainCommand(line))
                return new ActResult(ActStatus.Refused, $"\"{line}\" is not an app or place MoonLeap can open");
            if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, $"would {line}");
            await host.HandleAsync(line);
            await Task.Delay(800); // let the window come to the front before the screen is read again
            return new ActResult(ActStatus.Done, $"asked MoonLeap to {line}; the window in front is now {KeyboardInjector.ForegroundAppName() ?? "unknown"}");
        }
    }

    /// <summary>Each step on the console, the notch ("Clicking “Send”") and the companion (flies to the element, points with a label).</summary>
    sealed class Narrator(MoonLeapHost host) : IProgress<AgentStep>
    {
        public void Report(AgentStep step)
        {
            try { Show(step); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* narration is decoration: never break the run */ }
        }

        void Show(AgentStep step)
        {
            switch (step.Kind)
            {
                case AgentStepKind.Perceived:
                    Console.WriteLine($"  [{step.Turn + 1}] screen: {step.Text}");
                    break;
                case AgentStepKind.Thinking:
                    host.notch.Show(NotchKind.Working, "Thinking", "");
                    break;
                case AgentStepKind.Acting:
                    Console.WriteLine($"    > {(step.Command is { } c ? CommandGrammar.Format(c) : step.Text)}");
                    host.notch.Show(NotchKind.Working, NotchPolicy.TailForDisplay(step.Text, 40), "");
                    if (step.Target is { } t) host.companion?.FlyTo(t.X + t.Width / 2, t.Y + t.Height / 2, CompanionDirector.Shorten(t.Name));
                    break;
                case AgentStepKind.Pointing:
                    Console.WriteLine($"    > point at #{step.Target?.Ref}: {step.Text}");
                    host.notch.Show(NotchKind.Success, "Here", NotchPolicy.TailForDisplay(step.Text, 40));
                    if (step.Target is { } p) host.companion?.FlyTo(p.X + p.Width / 2, p.Y + p.Height / 2, CompanionDirector.Shorten(step.Text));
                    break;
                case AgentStepKind.Saying:
                    Console.WriteLine($"    say: {step.Text}");
                    host.notch.Show(NotchKind.Success, NotchPolicy.TailForDisplay(step.Text, 40), "");
                    break;
                case AgentStepKind.Acted:
                    Console.WriteLine($"      = {step.Result?.Status}: {step.Text}");
                    break;
                case AgentStepKind.Note:
                    Console.WriteLine($"    ({step.Text})");
                    break;
            }
        }
    }

    /// <summary>--agent-bench: the run's per-action timings as a table, with totals (the same lines go to agent-latency.jsonl).</summary>
    void PrintBench(AgentRunResult result)
    {
        var rows = benchTimings ?? [];
        Console.WriteLine();
        Console.WriteLine($"agent bench: {(result.Success ? "done" : "not done")} in {result.Elapsed.TotalMilliseconds:0} ms, {result.Steps} steps, {result.Turns} turns, {result.Tokens} tokens, {rows.Count} timed actions");
        Console.WriteLine("turn kind    status      obs    net    inf   line   disp    app  streamed change");
        foreach (var t in rows)
            Console.WriteLine($"{t.Turn,4} {t.Kind,-7} {t.Status,-8} {t.Obs,6:0} {t.Net,6:0} {t.Inf,6:0} {t.Line,6:0} {t.Disp,6:0} {t.App,6:0}  {(t.Streamed ? "yes" : "no"),-8} {t.Change}");
        if (rows.Count > 0)
            Console.WriteLine($"sum  {"",-16} {rows.Sum(t => t.Obs),6:0} {rows.Max(t => t.Net),6:0} {rows.Sum(t => t.Inf),6:0} {rows.Sum(t => t.Line),6:0} {rows.Sum(t => t.Disp),6:0} {rows.Sum(t => t.App),6:0}  (net is the largest; ms)");
        Console.WriteLine($"log: {LatencyLog}");
    }

    /// <summary>
    /// --agent "goal": one agent task on the window in front, then exit. --dry only points, --drive / --background pick the mode;
    /// --local / --cloud force where the brain runs; --app notepad brings that running app to the front first and refuses to start if
    /// something else is in front.
    /// </summary>
    public async Task<int> RunAgentCliAsync(string[] args, bool bench = false)
    {
        var goal = typed ?? "";
        if (bench) { if (string.IsNullOrWhiteSpace(goal) || goal.StartsWith("--", StringComparison.Ordinal)) goal = "calculate 12 times 7"; benchTimings = []; }
        if (string.IsNullOrWhiteSpace(goal))
        {
            Console.WriteLine("Usage: MoonLeap.TrayHost --agent \"calculate 12 times 7\" [--dry|--drive|--background] [--local|--cloud] [--model name] [--app calculator]");
            return 2;
        }
        var brains = MoonLeapSettings.Parse(Cfg().ToJson()).Brains; // a copy: the flags below never change the saved settings
        brains.Enabled = true;
        brains.TimeoutSeconds = Math.Max(brains.TimeoutSeconds, 90); // a one-off run often meets a cold model that is still loading
        if (args.Contains("--local")) brains.Mode = BrainMode.LocalOnly;
        if (args.Contains("--cloud")) brains.Mode = BrainMode.CloudOnly;
        var modelIndex = Array.IndexOf(args, "--model"); // try another model of the local server, e.g. --model gemma4:latest
        if (modelIndex >= 0 && modelIndex + 1 < args.Length)
            foreach (var p in brains.Providers.Where(p => p.Provider == brains.LocalProvider)) p.Model = args[modelIndex + 1];
        ActMode? mode = args.Contains("--drive") ? ActMode.Drive : args.Contains("--background") ? ActMode.Background : null;

        var hwndIndex = Array.IndexOf(args, "--hwnd"); // act on this window (a minimized one is restored first)
        bool pinnedWindow = hwndIndex >= 0 && hwndIndex + 1 < args.Length;
        if (pinnedWindow)
        {
            if (!long.TryParse(args[hwndIndex + 1], out var handle) || handle == 0)
            {
                Console.WriteLine($"--hwnd needs a window handle number, not \"{args[hwndIndex + 1]}\"; nothing was done.");
                return 2;
            }
            bool wasMinimized = MoonLeap.Platform.Windows.Automation.UiaSnapshotReader.IsMinimized((nint)handle);
            if (!WindowFocuser.FocusHandle((nint)handle))
            {
                Console.WriteLine($"Could not bring window {handle} to the front; nothing was done.");
                return 1;
            }
            if (wasMinimized) { Console.WriteLine("  (the window was minimized: restored)"); await Task.Delay(250); }
            var pinned = UiaSnapshotReader.CaptureForeground();
            Console.WriteLine($"In front: {pinned?.App ?? "nothing"} \"{pinned?.Title}\"");
        }
        var appIndex = pinnedWindow ? -1 : Array.IndexOf(args, "--app");
        if (appIndex >= 0 && appIndex + 1 < args.Length)
        {
            var wanted = args[appIndex + 1];
            var running = RunningAll();
            var entry = running.FirstOrDefault(a => a.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                ?? running.FirstOrDefault(a => a.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (entry is null || WindowFocuser.Focus(entry) != FocusResult.Done)
            {
                Console.WriteLine($"Could not bring {wanted} to the front; nothing was done.");
                return 1;
            }
            await Task.Delay(300);
            var front = UiaSnapshotReader.CaptureForeground();
            if (front is null || !(front.App.Contains(wanted.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase)
                || front.Title.Equals(entry.DisplayName, StringComparison.OrdinalIgnoreCase)
                || front.Title.EndsWith(" - " + entry.DisplayName, StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine($"In front: {front?.App ?? "nothing"} \"{front?.Title}\", not {wanted}; nothing was done.");
                return 1;
            }
        }
        else if (!pinnedWindow)
        {
            var front = UiaSnapshotReader.CaptureForeground();
            Console.WriteLine($"In front: {front?.App ?? "nothing"} \"{front?.Title}\"");
        }

        // The Esc-twice stop key needs the keyboard hook; nothing else of push-to-talk is started.
        var keys = new LowLevelHotkeyHook();
        try { keys.Start(); WireEscape(keys); }
        catch (InvalidOperationException ex) { Console.WriteLine($"  (no Esc-twice stop: {ex.Message})"); }
        try
        {
            Console.WriteLine($"> agent \"{goal}\"");
            var result = await RunAgentAsync(goal, mode, brains);
            if (bench && result is not null) PrintBench(result);
            return result is { Success: true } ? 0 : 1;
        }
        finally
        {
            keys.Dispose();
            BrainDesk.Shutdown();
        }
    }
}
