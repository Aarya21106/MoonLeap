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

    /// <summary>The understand fallback: guide questions go straight to the agent; otherwise a one-line rewrite first, then the agent.</summary>
    async Task<bool> TryBrainRewriteAsync(string transcript)
    {
        if (AgentPrompt.IsGuideGoal(transcript) && AgentReady(transcript)) return await RunAgentAsync(transcript) is not null;
        if (await TryOneLineRewriteAsync(transcript)) return true;
        return AgentReady(transcript) && await RunAgentAsync(transcript) is not null;
    }

    /// <summary>The user's own words (not a brain's), agent mode on, a sentence of a few words that is not a "don't", and a brain to ask.</summary>
    bool AgentReady(string transcript)
    {
        var cfg = Cfg();
        var said = transcript.Trim();
        return origin == ActionOrigin.Reflex && agentRun is null && cfg.Agent.Enabled && cfg.Brains.Enabled
            && said.Length is >= 6 and <= 500 && said.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2
            && CommandRewriter.WorthAsking(said)
            && BrainDesk.CanRoute(cfg.Brains, BrainTask.Agent, KeyboardInjector.ForegroundProcessName());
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
        WireEscape(hook);
        var app = KeyboardInjector.ForegroundProcessName();
        BrainTier? tier = null;
        var shown = AgentPrompt.OneLine(goal, 80);
        Console.WriteLine($"  agent ({mode}, {(AgentPrompt.IsGuideGoal(goal) ? "guide, " : "")}max {limits.MaxSteps} steps): \"{shown}\"  Esc twice stops");
        notch.Show(NotchKind.Working, "Working on it", NotchPolicy.TailForDisplay(goal, 40));

        async Task<BrainReply> Ask(BrainRequest request, CancellationToken ct)
        {
            if (Environment.GetEnvironmentVariable("MOONLEAP_AGENT_TRACE") == "1")
                Console.WriteLine($"    ---- sent ({request.Messages.Count} messages), last:\n{request.Messages[^1].Content}\n    ----");
            var outcome = await BrainDesk.AskAsync(brains, BrainTask.Agent, request, app, ct);
            if (outcome.Reply is not { } reply)
                throw new BrainException(BrainFailure.NotConfigured, outcome.Notes.Length > 0 ? outcome.Notes : "no brain is available (Settings > Brains)");
            tier = outcome.Tier;
            Console.WriteLine($"    brain {reply.Model} ({outcome.Tier.ToString().ToLowerInvariant()}) {reply.Elapsed.TotalMilliseconds:0} ms, {reply.InputTokens}+{reply.OutputTokens} tokens");
            foreach (var line in reply.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                Console.WriteLine($"    | {AgentPrompt.OneLine(line, 100)}");
            return reply;
        }

        Task<bool> Confirm(AgentCommand command, ActResult result) => AskAsync(ConfirmQuestion(command, result, lastSnapshot));

        var previousOrigin = origin;
        origin = ActionOrigin.Agent;
        AgentRunResult result;
        try
        {
            var actor = new HostActor(this, CreateScreenActor());
            result = await AgentLoop.RunAsync(goal, actor, Ask, Confirm, new Narrator(this), limits, run.Token);
        }
        finally
        {
            origin = previousOrigin;
            Interlocked.CompareExchange(ref agentRun, null, run);
            try { companion?.Rest(); } catch (Exception) { }
        }
        result = result with { Tier = tier ?? result.Tier };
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
            => command is OpenCommand open ? OpenAsync(open, mode) : inner.ExecuteAsync(command, snapshot, origin, mode, ct);

        public Task<ActResult> ExecuteConfirmedAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct)
            => inner is WindowsScreenActor windows ? windows.ExecuteConfirmedAsync(command, snapshot, origin, mode, ct)
                : inner.ExecuteAsync(command, snapshot, ActionOrigin.Reflex, mode, ct);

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
            return new ActResult(ActStatus.Done, $"asked MoonLeap to {line}; the window in front is now {KeyboardInjector.ForegroundProcessName() ?? "unknown"}");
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

    /// <summary>
    /// --agent "goal": one agent task on the window in front, then exit. --dry only points, --drive / --background pick the mode;
    /// --local / --cloud force where the brain runs; --app notepad brings that running app to the front first and refuses to start if
    /// something else is in front.
    /// </summary>
    public async Task<int> RunAgentCliAsync(string[] args)
    {
        var goal = typed ?? "";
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

        var appIndex = Array.IndexOf(args, "--app");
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
        else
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
            return result is { Success: true } ? 0 : 1;
        }
        finally
        {
            keys.Dispose();
            BrainDesk.Shutdown();
        }
    }
}
