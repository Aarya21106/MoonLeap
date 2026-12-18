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
    public static AgentLimits Default { get; } = new(15, 40_000, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(30));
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

                    var snapshot = await actor.PerceiveAsync(token).ConfigureAwait(false);
                    if (snapshot is null) return End(false, "Could not read the window in front.");
                    // The run belongs to the app it started on. Another app in front (the user switched, or a notification took the focus)
                    // means the table is not the user's task any more: stop rather than act there. Only the agent's own "open" may move it.
                    if (runApp is null || openedApp) { runApp = snapshot.App; openedApp = false; }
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
                        conversation = [.. AgentPrompt.BuildTurn(goal, TreeText.Render(snapshot), history, guide).Messages];
                        followUps = 0;
                    }
                    var request = new BrainRequest([.. conversation], MaxTokens: AgentPrompt.MaxReplyTokens, Temperature: 0, Think: false);
                    previous = snapshot;
                    Report(AgentStepKind.Thinking, "Thinking");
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
                    foreach (var command in commands)
                    {
                        var outcome = await CarryOutAsync(command, snapshot, token).ConfigureAwait(false);
                        if (outcome.Final is { } final) return final;
                        if (!outcome.KeepGoing) break; // the screen changed under us or something failed: read it again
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
                case DoneCommand done:
                    history.Add(line);
                    return new(false, End(true, string.IsNullOrWhiteSpace(done.Summary) ? "Done." : AgentPrompt.OneLine(done.Summary, 200)));
                case FailCommand fail:
                    history.Add(line);
                    return new(false, End(false, string.IsNullOrWhiteSpace(fail.Reason) ? "The agent gave up." : AgentPrompt.OneLine(fail.Reason, 200)));
                case SayCommand say:
                    history.Add(line);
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
                // The user approved this one action out loud. An actor that knows about confirmation runs it as confirmed (Deny still
                // refuses); any other runs it as the user's own words, which the gate judges like a spoken command.
                result = actor is IConfirmingScreenActor confirming
                    ? await confirming.ExecuteConfirmedAsync(command, snapshot, ActionOrigin.Agent, limits.Mode, token).ConfigureAwait(false)
                    : await actor.ExecuteAsync(command, snapshot, ActionOrigin.Reflex, limits.Mode, token).ConfigureAwait(false);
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
