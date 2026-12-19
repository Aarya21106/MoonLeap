using System.Diagnostics;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Safety;

namespace MoonLeap.Core.Agent;

/// <summary>A screen actor that can run an action the user already confirmed (the gate's Confirm goes ahead; Deny is still refused).</summary>
public interface IConfirmingScreenActor : IScreenActor
{
    Task<ActResult> ExecuteConfirmedAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct);
}

/// <summary>The caps on one agent run, and how it acts (DryRun only points; Drive moves the real mouse; Background uses UI Automation).</summary>
/// <param name="MaxSteps">Commands carried out (and, separately, brain turns) before the run gives up.</param>
/// <param name="MaxTokens">Input plus output tokens over the whole run.</param>
/// <param name="WallTime">The whole run, brain time included.</param>
/// <param name="StepTimeout">One brain reply.</param>
public sealed record AgentLimits(int MaxSteps, int MaxTokens, TimeSpan WallTime, TimeSpan StepTimeout, ActMode Mode = ActMode.Background)
{
    /// <summary>Teach mode: how long to wait for the user to do the step shown before the lesson ends.</summary>
    public TimeSpan TeachStepWait { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>Teach mode: how often the screen is read while waiting for the user.</summary>
    public TimeSpan TeachPoll { get; init; } = TimeSpan.FromMilliseconds(700);

    public static AgentLimits Default { get; } = new(15, 40_000, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(30));
}

/// <summary>Speed options for one run (all off by default, which is the plain non-streaming loop).</summary>
public sealed class AgentRunOptions
{
    /// <summary>A streaming brain; null uses the one-shot ask. A NotSupportedException before the first piece falls back to ask.</summary>
    public Func<BrainRequest, CancellationToken, IAsyncEnumerable<string>>? Stream { get; init; }
    /// <summary>Read the screen after each action for its outcome line ("screen changed", "no visible change"); a new window ends the batch.</summary>
    public bool ProbeOutcome { get; init; }
    /// <summary>Wait before the outcome read, so the app can respond.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMilliseconds(150);
    /// <summary>The local tier: the table is filtered by the goal's words (focused, dialog and top items always kept).</summary>
    public bool LocalTier { get; init; }
    /// <summary>Gets one timing record per action (no screen content).</summary>
    public Action<ActionTiming>? Timings { get; init; }
}

public enum AgentStepKind
{
    /// <summary>The screen was read (Text names the window).</summary>
    Perceived,
    /// <summary>Waiting for the brain.</summary>
    Thinking,
    /// <summary>About to carry out <see cref="AgentStep.Command"/> (Text is the narration, Target the element if it has one).</summary>
    Acting,
    /// <summary><see cref="AgentStep.Command"/> ran; <see cref="AgentStep.Result"/> says how it went.</summary>
    Acted,
    /// <summary>The brain points at <see cref="AgentStep.Target"/> (guide mode); Text is the label.</summary>
    Pointing,
    /// <summary>The brain tells the user something (Text).</summary>
    Saying,
    /// <summary>Teach mode: the step is shown; waiting for the user to do it (Text is the step).</summary>
    WaitingForUser,
    /// <summary>Something worth a console line: an ignored line, a refused command, a re-read.</summary>
    Note,
}

/// <summary>One event of a run, for the notch, the companion and the console.</summary>
public sealed record AgentStep(int Turn, AgentStepKind Kind, string Text, AgentCommand? Command = null, ActResult? Result = null, UiElement? Target = null);

/// <summary>How a run ended. Steps counts commands carried out; Tokens is input plus output over every brain turn.</summary>
public sealed record AgentRunResult(bool Success, string Summary, int Steps, int Tokens, TimeSpan Elapsed, BrainTier? Tier, int Turns = 0, bool Cancelled = false);

/// <summary>
/// The agent: read the screen, ask the brain for up to six command lines, carry them out, read the screen again, until the brain says
/// done or fail or a cap is hit. Pure: the screen, the brain and the user's yes/no come in as delegates, so every path is tested with
/// fakes. Fails closed: a reply with no usable command counts against the run, and two of them end it; a target that changed stops the
/// batch and the screen is read again; a "no" from the user ends the run. In guide mode (the goal asks where something is, or how to do
/// it) only point, say, wait, done and fail run; anything that would act is refused.
/// </summary>
public static class AgentLoop
{
    /// <summary>Replies with no usable command before the run gives up.</summary>
    public const int MaxBadReplies = 2;

    /// <summary>The longest wait a brain may ask for.</summary>
    public const int MaxWaitMs = 5000;

    /// <summary>Change-only turns before the full table is sent again (keeps the conversation short).</summary>
    public const int MaxFollowUps = 4;

    public static async Task<AgentRunResult> RunAsync(
        string goal,
        IScreenActor actor,
        Func<BrainRequest, CancellationToken, Task<BrainReply>> ask,
        Func<AgentCommand, ActResult, Task<bool>> confirm,
        IProgress<AgentStep>? progress,
        AgentLimits limits,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(confirm);
        limits ??= AgentLimits.Default;
        var run = new Run(goal ?? "", actor, ask, confirm, progress, limits);
        return await run.ExecuteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The same run with speed options: a streaming brain (each command runs as soon as its line arrives), an outcome probe after
    /// each action, a goal-filtered table for the local tier, and a per-action latency sink.
    /// </summary>
    public static async Task<AgentRunResult> RunAsync(
        string goal,
        IScreenActor actor,
        Func<BrainRequest, CancellationToken, Task<BrainReply>> ask,
        Func<AgentCommand, ActResult, Task<bool>> confirm,
        IProgress<AgentStep>? progress,
        AgentLimits limits,
        AgentRunOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(confirm);
        limits ??= AgentLimits.Default;
        var run = new Run(goal ?? "", actor, ask, confirm, progress, limits) { Options = options ?? new() };
        return await run.ExecuteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The narration for a command: "Clicking “Send”", "Typing…", "Pressing ctrl+s".</summary>
    public static string Describe(AgentCommand command, UiSnapshot? snapshot)
    {
        string Named(int reference) => snapshot?.Find(reference) is { } e && !string.IsNullOrWhiteSpace(e.Name)
            ? $"“{AgentPrompt.OneLine(e.Name, 30)}”" : $"#{reference}";
        return command switch
        {
            ClickCommand c => (c.Double ? "Double-clicking " : c.Right ? "Right-clicking " : "Clicking ") + Named(c.Ref),
            TypeCommand t => t.Ref is { } r ? $"Typing into {Named(r)}" : "Typing…",
            PressCommand p => $"Pressing {p.Keys}",
            ScrollCommand s => $"Scrolling {s.Direction}",
            WaitCommand => "Waiting",
            OpenCommand o => $"Opening {AgentPrompt.OneLine(o.Target, 30)}",
            PointCommand p => $"Pointing at {Named(p.Ref)}",
            SayCommand s => AgentPrompt.OneLine(s.Text, 60),
            DoneCommand d => AgentPrompt.OneLine(d.Summary, 60),
            FailCommand f => AgentPrompt.OneLine(f.Reason, 60),
            _ => command.GetType().Name,
        };
    }

    /// <summary>The command lines in a reply: blank lines, code fences and list markers are dropped; each remaining line is one try.</summary>
    public static IReadOnlyList<string> ReplyLines(string? reply)
    {
        var lines = new List<string>();
        foreach (var raw in (reply ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal)) continue;
            line = StripMarker(line);
            if (line.Length > 0) lines.Add(line);
        }
        return lines;
    }

    static string StripMarker(string line)
    {
        if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)) return line[2..].Trim();
        int i = 0;
        while (i < line.Length && i < 3 && char.IsAsciiDigit(line[i])) i++;
        if (i > 0 && i + 1 < line.Length && (line[i] == '.' || line[i] == ')') && line[i + 1] == ' ') return line[(i + 2)..].Trim();
        return line;
    }

    /// <summary>The result a done claims after "=" when the latest screen does not show it; null when it does or none is claimed.</summary>
    public static string? UnsupportedResult(string? summary, UiSnapshot snapshot) => Run.UnsupportedResult(summary, snapshot);

    /// <summary>Allowed in guide mode: nothing that changes the app.</summary>
    public static bool AllowedInGuide(AgentCommand c) => c is PointCommand or SayCommand or WaitCommand or DoneCommand or FailCommand;

    static int? TargetOf(AgentCommand c) => c switch
    {
        ClickCommand x => x.Ref,
        TypeCommand x => x.Ref,
        ScrollCommand x => x.Ref,
        PointCommand x => x.Ref,
        _ => null,
    };

    sealed class Run(string goal, IScreenActor actor, Func<BrainRequest, CancellationToken, Task<BrainReply>> ask,
        Func<AgentCommand, ActResult, Task<bool>> confirm, IProgress<AgentStep>? progress, AgentLimits limits)
    {
        readonly bool guide = AgentPrompt.IsGuideGoal(goal);
        readonly bool teach = AgentPrompt.IsTeachGoal(goal);
        int taught;
        string? lastSaid;
        readonly List<string> history = [];
        readonly Stopwatch clock = Stopwatch.StartNew();
        int steps, tokens, turns, badReplies;
        bool actedThisTurn;
        string? pointedAt, lastReply, lastScreen, runApp;
        bool openedApp;
        BrainTier? tier;

        void Report(AgentStepKind kind, string text, AgentCommand? command = null, ActResult? result = null, UiElement? target = null)
            => progress?.Report(new AgentStep(turns, kind, text, command, result, target));

        AgentRunResult End(bool success, string summary, bool cancelled = false)
            => new(success, summary, steps, tokens, clock.Elapsed, tier, turns, cancelled);

        public async Task<AgentRunResult> ExecuteAsync(CancellationToken ct)
        {
            using var wall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wall.CancelAfter(limits.WallTime);
            var token = wall.Token;
            try
            {
                UiSnapshot? previous = null;
                List<BrainMessage>? conversation = null; // the turns since the last full table, sent again byte for byte (cached)
                int followUps = 0, reported = 0;
                while (true)
                {
                    if (turns >= limits.MaxSteps) return End(false, $"Stopped after {turns} brain turns without finishing.");
                    if (tokens >= limits.MaxTokens) return End(false, $"Stopped at the token limit ({tokens} tokens).");

                    probed = null;
                    var obsClock = Stopwatch.StartNew();
                    var snapshot = await actor.PerceiveAsync(token).ConfigureAwait(false);
                    obsMs = obsClock.Elapsed.TotalMilliseconds;
                    if (snapshot is null) return End(false, "Could not read the window in front.");
                    // The run belongs to the app it started on. Another app in front (the user switched, or a notification took the focus)
                    // means the table is not the user's task any more: stop rather than act there. Only the agent's own "open" may move it.
                    // A lesson follows the user: opening Settings or another app is often the step they were shown.
                    if (runApp is null || openedApp || teach) { runApp = snapshot.App; openedApp = false; }
                    else if (!string.Equals(runApp, snapshot.App, StringComparison.OrdinalIgnoreCase))
                        return End(false, $"Stopped: {snapshot.App} came to the front instead of {runApp}.");
                    Report(AgentStepKind.Perceived, $"{snapshot.App} — {AgentPrompt.OneLine(snapshot.Title, 60)} ({snapshot.Elements.Count} elements)");

                    var results = history.Skip(reported).ToList();
                    reported = history.Count;
                    var diff = conversation is not null && previous is not null && followUps < MaxFollowUps ? UsableDiff(previous, snapshot) : null;
                    if (diff is not null)
                    {
                        conversation!.Add(AgentPrompt.FollowUp(results, diff));
                        followUps++;
                    }
                    else
                    {
                        var table = Options.LocalTier ? TableFilter.Render(snapshot, goal) : TreeText.Render(snapshot);
                        conversation = [.. AgentPrompt.BuildTurn(goal, table, history, guide, teach, snapshot.App).Messages];
                        followUps = 0;
                    }
                    var request = new BrainRequest([.. conversation], MaxTokens: AgentPrompt.MaxReplyTokens, Temperature: 0, Think: false);
                    previous = snapshot;
                    Report(AgentStepKind.Thinking, "Thinking");
                    if (Options.Stream is not null && !streamOff)
                    {
                        actedThisTurn = false;
                        pointedAt = null;
                        lastSaid = null;
                        var streamed = await StreamTurnAsync(request, conversation, snapshot, token).ConfigureAwait(false);
                        if (streamed.Final is { } sf) return sf;
                        if (streamed.Restart) { conversation = null; previous = null; continue; }
                        if (streamed.Retry) continue;
                        goto AfterBatch;
                    }
                    BrainReply reply;
                    using (var step = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        step.CancelAfter(limits.StepTimeout);
                        try { reply = await ask(request, step.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            return End(false, $"The brain did not answer within {limits.StepTimeout.TotalSeconds:0} s.");
                        }
                        catch (BrainException ex) { return End(false, $"The brain failed: {ex.Message}"); }
                    }
                    turns++;
                    conversation.Add(new BrainMessage("assistant", reply.Text ?? ""));
                    tokens += Math.Max(0, reply.InputTokens) + Math.Max(0, reply.OutputTokens);
                    tier ??= BrainCatalog.TierOf(reply.Provider);

                    // The same reply to the same screen would only do the same thing again: the brain is stuck.
                    var screenKey = TreeText.Render(snapshot);
                    bool repeated = reply.Text == lastReply && screenKey == lastScreen;
                    lastReply = reply.Text;
                    lastScreen = screenKey;
                    if (repeated)
                    {
                        badReplies++;
                        Report(AgentStepKind.Note, "same reply to the same screen");
                        if (badReplies >= MaxBadReplies) return End(false, "Stuck: the brain kept giving the same answer and the screen did not change.");
                        history.Add("(you sent the same reply and nothing changed: do something different, or fail)");
                        continue;
                    }

                    var commands = new List<AgentCommand>();
                    foreach (var line in ReplyLines(reply.Text))
                    {
                        if (commands.Count >= AgentPrompt.MaxCommandsPerTurn) { Report(AgentStepKind.Note, "more than 6 commands: the rest ignored"); break; }
                        if (CommandGrammar.Parse(line) is { } command) commands.Add(command);
                        else
                        {
                            var shown = AgentPrompt.OneLine(line, 60);
                            Report(AgentStepKind.Note, $"ignored line: {shown}");
                            history.Add($"(ignored, not a command: {shown})");
                        }
                    }
                    if (commands.Count == 0)
                    {
                        badReplies++;
                        if (badReplies >= MaxBadReplies) return End(false, "The brain's replies were not commands, so nothing more was done.");
                        history.Add("(your last reply had no valid command; reply with commands only)");
                        continue;
                    }

                    actedThisTurn = false;
                    pointedAt = null;
                    lastSaid = null;
                    var inferMs = reply.Elapsed.TotalMilliseconds;
                    var lineReady = Stopwatch.GetTimestamp();
                    foreach (var command in commands)
                    {
                        var outcome = await DispatchAsync(command, snapshot, token, lineReady, 0, inferMs, false).ConfigureAwait(false);
                        if (outcome.Final is { } final) return final;
                        if (!outcome.KeepGoing) break; // the screen changed under us or something failed: read it again
                    }
                AfterBatch:
                    if (teach && (pointedAt ?? lastSaid) is { } shownStep)
                    {
                        // A lesson: the step is shown; the user does it. Wait for the screen to change, then explain the next step.
                        taught++;
                        Report(AgentStepKind.WaitingForUser, shownStep);
                        var changed = await WaitForUserAsync(snapshot, token).ConfigureAwait(false);
                        if (changed is null)
                            return End(taught > 1, $"Showed {taught} step{(taught == 1 ? "" : "s")}; the screen did not change within {limits.TeachStepWait.TotalSeconds:0} s. Last: {shownStep}");
                        history.Add($"(step {taught} shown: \"{AgentPrompt.OneLine(shownStep, 80)}\"; the user acted and the screen changed)");
                        conversation = null; // a new screen: send the full table again
                        previous = null;
                        wall.CancelAfter(limits.WallTime); // the time limit counts from the user's last step, not from the start of the lesson
                        continue;
                    }
                    // Guide mode never changes the screen, so another turn would only point again: showing the place is the answer.
                    if (guide && pointedAt is not null) return End(true, pointedAt.Length > 0 ? pointedAt : "Shown.");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return End(false, "Stopped.", cancelled: true);
            }
            catch (OperationCanceledException)
            {
                return End(false, $"Stopped at the time limit ({limits.WallTime.TotalSeconds:0} s).");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return End(false, $"Stopped: {AgentPrompt.OneLine(ex.Message, 120)}"); // fail closed: nothing more runs after a fault
            }
        }

        readonly record struct Outcome(bool KeepGoing, AgentRunResult? Final = null);

        /// <summary>The result a done claims after "=" (e.g. "84" in "12*7=84") when no name or value on the latest screen shows it; else null.</summary>
        internal static string? UnsupportedResult(string? summary, UiSnapshot snapshot)
        {
            var m = System.Text.RegularExpressions.Regex.Match(summary ?? "", @"=\s*(-?[\d][\d,\.]*)");
            if (!m.Success) return null;
            var number = m.Groups[1].Value.TrimEnd('.', ',');
            static string Digits(string s) => new(s.Where(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
            var want = Digits(number);
            foreach (var e in snapshot.Elements)
                if (Digits(e.Name).Contains(want, StringComparison.Ordinal) || Digits(e.Value ?? "").Contains(want, StringComparison.Ordinal)) return null;
            return number;
        }

        public AgentRunOptions Options { get; init; } = new();
        bool streamOff;
        double obsMs;
        string? lastFirstLine;

        readonly record struct StreamTurn(AgentRunResult? Final = null, bool Retry = false, bool Restart = false);

        /// <summary>
        /// One streamed turn: the brain's pieces are pumped into a channel on a background task (so a confirmation or a wait never
        /// stalls the HTTP read), and each complete line is parsed and carried out at once. The stream is cancelled when the batch must
        /// stop (stale target, a new window, six commands, a final command). The assistant message is exactly the text consumed.
        /// </summary>
        async Task<StreamTurn> StreamTurnAsync(BrainRequest request, List<BrainMessage> conversation, UiSnapshot snapshot, CancellationToken token)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var pieces = System.Threading.Channels.Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true });
            var sent = Stopwatch.GetTimestamp();
            var pump = Task.Run(async () =>
            {
                try
                {
                    await foreach (var piece in Options.Stream!(request, stop.Token).WithCancellation(stop.Token).ConfigureAwait(false))
                        pieces.Writer.TryWrite(piece);
                    pieces.Writer.TryComplete();
                }
                catch (Exception ex) { pieces.Writer.TryComplete(ex); }
            }, CancellationToken.None);

            var assembler = new LineAssembler();
            var screenKey = TreeText.Render(snapshot);
            bool sameScreen = screenKey == lastScreen;
            lastScreen = screenKey;
            int commands = 0;
            bool gotAny = false, stopped = false;
            double net = 0;
            AgentRunResult? final = null;
            string? firstLine = null;
            Exception? failure = null;
            bool idleTimeout = false;

            async Task<bool> HandleAsync(string raw) // false: stop the stream
            {
                var cleaned = ReplyLines(raw);
                if (cleaned.Count == 0) return true;
                var line = cleaned[0];
                if (commands >= AgentPrompt.MaxCommandsPerTurn) { Report(AgentStepKind.Note, "more than 6 commands: the rest ignored"); return false; }
                if (CommandGrammar.Parse(line) is not { } command)
                {
                    var shown = AgentPrompt.OneLine(line, 60);
                    Report(AgentStepKind.Note, $"ignored line: {shown}");
                    history.Add($"(ignored, not a command: {shown})");
                    return true;
                }
                if (commands == 0)
                {
                    firstLine = line;
                    if (sameScreen && line == lastFirstLine) return false; // the same reply to the same screen: stuck
                }
                commands++;
                var inf = Stopwatch.GetElapsedTime(sent).TotalMilliseconds - net;
                var outcome = await DispatchAsync(command, snapshot, token, Stopwatch.GetTimestamp(), net, inf, true).ConfigureAwait(false);
                if (outcome.Final is { } f) { final = f; return false; }
                return outcome.KeepGoing;
            }

            try
            {
                while (!stopped)
                {
                    string piece;
                    using (var idle = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        idle.CancelAfter(limits.StepTimeout);
                        try
                        {
                            if (!await pieces.Reader.WaitToReadAsync(idle.Token).ConfigureAwait(false)) break;
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested) { idleTimeout = true; break; }
                        if (!pieces.Reader.TryRead(out piece!)) continue;
                    }
                    if (!gotAny) { gotAny = true; net = Stopwatch.GetElapsedTime(sent).TotalMilliseconds; }
                    foreach (var line in assembler.Push(piece))
                        if (!await HandleAsync(line).ConfigureAwait(false)) { stopped = true; break; }
                }
                if (!stopped && !idleTimeout && assembler.Flush() is { } tail && !await HandleAsync(tail).ConfigureAwait(false)) stopped = true;
            }
            catch (System.Threading.Channels.ChannelClosedException ex) { failure = ex.InnerException ?? ex; }
            catch (BrainException ex) { failure = ex; }
            catch (NotSupportedException ex) { failure = ex; }
            finally
            {
                await stop.CancelAsync().ConfigureAwait(false);
                try { await pump.ConfigureAwait(false); } catch (Exception) { }
            }
            // The pump completes the channel with its exception; WaitToReadAsync rethrows it.
            if (failure is null && pieces.Reader.Completion.IsFaulted) failure = pieces.Reader.Completion.Exception?.InnerException;
            if (failure is OperationCanceledException) failure = null;

            turns++;
            var consumed = assembler.Consumed;
            tokens += request.Messages.Sum(m => TreeText.EstimateTokens(m.Content)) + TreeText.EstimateTokens(consumed);

            if (failure is NotSupportedException && !gotAny) { streamOff = true; turns--; return new(Retry: true); }
            if (failure is not null && !gotAny) return new(End(false, $"The brain failed: {failure.Message}"));
            if (idleTimeout && !gotAny) return new(End(false, $"The brain did not answer within {limits.StepTimeout.TotalSeconds:0} s."));
            if (final is not null) return new(final);
            if (consumed.Length > 0) conversation.Add(new BrainMessage("assistant", consumed));
            bool restart = consumed.Length == 0;
            if (failure is not null) return new(End(false, $"The brain failed: {failure.Message}"));

            if (commands == 0 && firstLine is not null && sameScreen && firstLine == lastFirstLine)
            {
                badReplies++;
                Report(AgentStepKind.Note, "same reply to the same screen");
                if (badReplies >= MaxBadReplies) return new(End(false, "Stuck: the brain kept giving the same answer and the screen did not change."));
                history.Add("(you sent the same reply and nothing changed: do something different, or fail)");
                return new(Retry: !restart, Restart: restart);
            }
            lastFirstLine = firstLine;
            if (commands == 0)
            {
                badReplies++;
                if (badReplies >= MaxBadReplies) return new(End(false, "The brain's replies were not commands, so nothing more was done."));
                history.Add("(your last reply had no valid command; reply with commands only)");
                return new(Retry: !restart, Restart: restart);
            }
            return new();
        }

        /// <summary>Carries out one command, then (when asked) reads the screen for its outcome line and records the timings.</summary>
        async Task<Outcome> DispatchAsync(AgentCommand command, UiSnapshot snapshot, CancellationToken token, long lineReady, double net, double inf, bool streamed)
        {
            var start = Stopwatch.GetTimestamp();
            var lineMs = Stopwatch.GetElapsedTime(lineReady, start).TotalMilliseconds;
            int before = history.Count;
            var outcome = await CarryOutAsync(command, snapshot, token).ConfigureAwait(false);
            var dispMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            double appMs = 0;
            var change = ScreenChange.Unknown;
            bool acted = history.Count > before && history[^1].Contains("-> Done", StringComparison.Ordinal)
                && command is ClickCommand or TypeCommand or PressCommand or ScrollCommand or OpenCommand;
            if (acted && outcome.Final is null && Options.ProbeOutcome && limits.Mode != ActMode.DryRun)
            {
                var appClock = Stopwatch.StartNew();
                var current = probed ?? snapshot;
                for (int read = 0; read < 2; read++)
                {
                    if (Options.Settle > TimeSpan.Zero) await Task.Delay(Options.Settle, token).ConfigureAwait(false);
                    var after = await actor.PerceiveAsync(token).ConfigureAwait(false);
                    if (after is null) break;
                    change = ActionOutcome.Classify(current, after);
                    var vsTurn = ActionOutcome.Classify(snapshot, after);
                    if (ActionOutcome.EndsBatch(vsTurn)) change = vsTurn;
                    probed = after;
                    if (change != ScreenChange.NoChange) break;
                }
                appMs = appClock.Elapsed.TotalMilliseconds;
                if (change != ScreenChange.Unknown) history[^1] += "; " + ActionOutcome.Line(change);
                if (ActionOutcome.EndsBatch(change))
                {
                    Report(AgentStepKind.Note, ActionOutcome.Line(change) + ": the batch ends");
                    outcome = new(false);
                }
            }
            Options.Timings?.Invoke(new ActionTiming(turns + (streamed ? 1 : 0), ActionTiming.KindOf(command),
                history.Count > before ? StatusOf(history[^1]) : "none", obsMs, net, inf, lineMs, dispMs, appMs, streamed, change.ToString()));
            return outcome;
        }

        UiSnapshot? probed;

        static string StatusOf(string line)
        {
            var at = line.IndexOf("-> ", StringComparison.Ordinal);
            if (at < 0) return "ok";
            var rest = line[(at + 3)..];
            var end = rest.IndexOf(':');
            return (end < 0 ? rest : rest[..end]).Split(' ')[0];
        }

        /// <summary>
        /// Teach mode: reads the screen until it differs from <paramref name="before"/> (another window, or an element added, removed or
        /// renamed; values such as a clock are ignored), or until <see cref="AgentLimits.TeachStepWait"/> passes (null).
        /// </summary>
        async Task<UiSnapshot?> WaitForUserAsync(UiSnapshot before, CancellationToken token)
        {
            var key = ShapeKey(before);
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < limits.TeachStepWait)
            {
                await Task.Delay(limits.TeachPoll, token).ConfigureAwait(false);
                var now = await actor.PerceiveAsync(token).ConfigureAwait(false);
                if (now is not null && ShapeKey(now) != key) return now;
            }
            return null;
        }

        static string ShapeKey(UiSnapshot s)
        {
            var sb = new System.Text.StringBuilder(s.App).Append('|').Append(s.WindowHandle).Append('|').Append(s.Title);
            foreach (var e in s.Elements) sb.Append('\n').Append(e.Role).Append(' ').Append(e.Name).Append(e.Focused ? " *" : "");
            return sb.ToString();
        }

        async Task<Outcome> CarryOutAsync(AgentCommand command, UiSnapshot snapshot, CancellationToken token)
        {
            var line = CommandGrammar.Format(command);
            switch (command)
            {
                case DoneCommand when actedThisTurn && limits.Mode != ActMode.DryRun:
                    // Done right after acting is a guess: the brain has not seen what the actions did. Read the screen and let it check.
                    history.Add($"{line} -> not yet: check the new screen, then reply done again if the goal is reached");
                    Report(AgentStepKind.Note, "done deferred until the new screen is checked", command);
                    return new(false);
                case DoneCommand when limits.Mode == ActMode.DryRun:
                    history.Add(line);
                    return new(false, End(false, "Dry run: nothing was done. " + AgentPrompt.OneLine(((DoneCommand)command).Summary, 180)));
                case DoneCommand claimed when UnsupportedResult(claimed.Summary, snapshot) is { } missing:
                    // "done 12*7=84" while the screen shows no 84: the brain is guessing. Not accepted; repeated guesses end the run.
                    history.Add($"{line} -> not accepted: the screen does not show {missing}; check the screen and finish the task");
                    Report(AgentStepKind.Note, $"done not accepted: {missing} is not on screen", command);
                    if (++badReplies >= MaxBadReplies) return new(false, End(false, $"Not confirmed: the screen never showed {missing}."));
                    return new(false);
                case DoneCommand done:
                    history.Add(line);
                    return new(false, End(true, string.IsNullOrWhiteSpace(done.Summary) ? "Done." : AgentPrompt.OneLine(done.Summary, 200)));
                case FailCommand fail:
                    history.Add(line);
                    return new(false, End(false, string.IsNullOrWhiteSpace(fail.Reason) ? "The agent gave up." : AgentPrompt.OneLine(fail.Reason, 200)));
                case SayCommand say:
                    history.Add(line);
                    lastSaid = AgentPrompt.OneLine(say.Text, 200);
                    Report(AgentStepKind.Saying, AgentPrompt.OneLine(say.Text, 200), command);
                    return new(true);
            }

            if (guide && !AllowedInGuide(command))
            {
                history.Add($"{line} -> Refused: guide mode only points and explains");
                Report(AgentStepKind.Note, $"refused in guide mode: {AgentPrompt.OneLine(line, 60)}", command, new(ActStatus.Refused, "guide mode"));
                return new(true);
            }

            UiElement? target = null;
            if (TargetOf(command) is { } reference)
            {
                target = snapshot.Find(reference);
                if (target is null)
                {
                    var missing = new ActResult(ActStatus.NotFound, $"#{reference} is not in the latest table");
                    history.Add($"{line} -> NotFound: {missing.Detail}");
                    Report(AgentStepKind.Acted, missing.Detail, command, missing);
                    return new(false);
                }
                if (target.IsPassword && command is TypeCommand)
                {
                    var refused = new ActResult(ActStatus.Refused, "never types into a password field");
                    history.Add($"{line} -> Refused: {refused.Detail}");
                    Report(AgentStepKind.Acted, refused.Detail, command, refused, target);
                    return new(false);
                }
            }

            if (steps >= limits.MaxSteps) return new(false, End(false, $"Stopped after {steps} steps without finishing."));
            steps++;

            if (command is PointCommand point)
            {
                history.Add($"{line} -> Done");
                Report(AgentStepKind.Pointing, AgentPrompt.OneLine(point.Label, 40), command, new(ActStatus.Done, "pointed"), target);
                pointedAt = AgentPrompt.OneLine(point.Label, 200);
                return new(true);
            }
            if (command is WaitCommand wait)
            {
                Report(AgentStepKind.Acting, "Waiting", command);
                await Task.Delay(Math.Clamp(wait.Milliseconds, 0, MaxWaitMs), token).ConfigureAwait(false);
                history.Add($"{line} -> Done");
                return new(true);
            }

            actedThisTurn = true;
            if (command is OpenCommand) openedApp = true;
            Report(AgentStepKind.Acting, Describe(command, snapshot), command, target: target);
            var result = await actor.ExecuteAsync(command, snapshot, ActionOrigin.Agent, limits.Mode, token).ConfigureAwait(false);
            if (result.Status == ActStatus.NeedsConfirmation)
            {
                if (!await confirm(command, result).ConfigureAwait(false))
                {
                    history.Add($"{line} -> the user said no");
                    Report(AgentStepKind.Acted, "You said no", command, new(ActStatus.Refused, "the user said no"), target);
                    return new(false, End(false, "Stopped: you said no."));
                }
                // The user approved this one action. An actor that knows about confirmation runs it as confirmed (Deny still refuses);
                // any other cannot carry the yes, and the action is never re-run as the user's own words (Reflex): it is refused.
                result = actor is IConfirmingScreenActor confirming
                    ? await confirming.ExecuteConfirmedAsync(command, snapshot, ActionOrigin.Agent, limits.Mode, token).ConfigureAwait(false)
                    : new ActResult(ActStatus.Refused, "this screen actor cannot run a confirmed action");
                if (result.Status == ActStatus.NeedsConfirmation) result = new(ActStatus.Refused, "still needs confirmation");
            }
            history.Add($"{line} -> {result.Status}: {AgentPrompt.OneLine(result.Detail, 120)}");
            Report(AgentStepKind.Acted, result.Detail, command, result, target);
            return result.Status switch
            {
                ActStatus.Done => new(true),
                ActStatus.Cancelled => new(false, End(false, "Stopped.", cancelled: true)),
                _ => new(false), // StaleTarget, NotFound, Failed, Refused: stop this batch and read the screen again
            };
        }

        /// <summary>
        /// The changes since <paramref name="before"/>, when sending only them is safe and smaller: the same window, every element that
        /// is still there kept its #N (TreeDiff matches by selector, and the brain still holds the old numbers), and the change list is
        /// shorter than the full table. Null means send the full table and start a new conversation.
        /// </summary>
        internal static string? UsableDiff(UiSnapshot before, UiSnapshot after)
        {
            if (before.WindowHandle != after.WindowHandle || before.App != after.App) return null;
            var refs = new Dictionary<(string, int), int>();
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in before.Elements.OrderBy(e => e.Ref))
            {
                var n = seen[e.Selector] = seen.GetValueOrDefault(e.Selector) + 1;
                refs[(e.Selector, n)] = e.Ref;
            }
            seen.Clear();
            foreach (var e in after.Elements.OrderBy(e => e.Ref))
            {
                var n = seen[e.Selector] = seen.GetValueOrDefault(e.Selector) + 1;
                if (refs.TryGetValue((e.Selector, n), out var was) && was != e.Ref) return null; // renumbered: old #Ns would be wrong
            }
            var diff = TreeDiff.Diff(before, after);
            return diff.Length < TreeText.Render(after).Length ? diff : null;
        }
    }
}
