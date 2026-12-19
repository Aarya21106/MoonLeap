using System.Diagnostics;
using MoonLeap.Core.Agent;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Speech;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// "Hey Moon" conversations: after the wake phrase MoonLeap stays awake. Each follow-up is heard without the phrase and routed like
// push-to-talk; commands run as ActionOrigin.Wake (the stricter rules for an open microphone), anything else gets a short spoken reply.
// A goodbye, a cancel, or StayAwakeSeconds of quiet puts it back to sleep. The microphone is muted while MoonLeap speaks.
internal sealed partial class MoonLeapHost
{
    readonly ConversationSession converse = new(TimeSpan.FromSeconds(20));
    volatile bool followUpOpen; // a follow-up recording is open (for the level display)

    static TimeSpan Now() => Stopwatch.GetElapsedTime(0);

    /// <summary>Marks a recording heard inside a conversation (a WakeTag, so the wake phrase is still cleaned off).</summary>
    sealed class ConverseTag : WakeTag;

    /// <summary>
    /// Whether words said in a conversation are a command for the usual route. Statements and questions that are not are answered by
    /// voice only: never handed to the rewrite or the agent.
    /// </summary>
    internal static bool IsConversationCommand(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (ChatDictation.IsSendCommand(text) || ScreenQuestion.IsScreenQuestion(text) || AgentPrompt.IsTeachGoal(text)) return true;
        if (CommandSequence.Split(text) is { Count: > 1 } steps) return steps.Any(IsConversationCommand);
        return IntentParser.Parse(text) switch
        {
            null => false,
            AppIntent => CommandParser.Parse(text) is not null, // a guessed verb on a sentence is not a command
            _ => true,
        };
    }

    /// <summary>
    /// One utterance in a conversation, called from HearAsync after pending questions had their chance. True when handled here (nothing
    /// said, a goodbye, small talk, a spoken answer); false for a command, which then takes the push-to-talk path.
    /// </summary>
    async Task<bool> ConverseTurnAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { Console.WriteLine("  (conversation: nothing heard, still listening)"); return true; }
        switch (converse.Heard(text, Now()))
        {
            case ConversationStep.Goodbye:
                Console.WriteLine("  -> goodbye: going to sleep");
                await ReplyAsync("Okay, bye!", remember: false);
                return true;
            case ConversationStep.Ignored:
                return false;
        }
        if (ConversationPhrases.LocalReply(text, DateTime.Now) is { } quick)
        {
            Console.WriteLine($"  -> small talk (on this PC): {quick}");
            await ReplyAsync(quick);
            return true;
        }
        if (IsConversationCommand(text)) return false;
        await AnswerAsync(text);
        return true;
    }

    /// <summary>A short, friendly spoken answer from the brain (the Answer task), with the last turns as context.</summary>
    async Task AnswerAsync(string text)
    {
        var settings = Cfg().Brains;
        var app = KeyboardInjector.ForegroundProcessName();
        if (!settings.Enabled || !BrainDesk.CanRoute(settings, BrainTask.Answer, app))
        {
            Console.WriteLine("  -> not a command, and no brain is set up to chat");
            await ReplyAsync("I can run commands, but to chat I need a brain. Set one up in Settings, Brains.", remember: false);
            return;
        }
        notch.Show(NotchKind.Thinking, "Thinking", NotchPolicy.TailForDisplay(text, 40));
        var timer = Stopwatch.StartNew();
        BrainDesk.Outcome outcome;
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds + 2)))
        {
            try { outcome = await BrainDesk.AskAsync(settings, BrainTask.Answer, ConversationPhrases.BuildRequest(converse.Turns(), text, DateTime.Now), app, cts.Token); }
            catch (OperationCanceledException) { outcome = new(null, BrainTier.Local, $"no answer in {settings.TimeoutSeconds} s"); }
        }
        var reply = ConversationPhrases.CleanForSpeech(outcome.Reply?.Text);
        if (outcome.Reply is { } r)
            Console.WriteLine($"  brain {r.Model} ({outcome.Tier.ToString().ToLowerInvariant()}) {timer.ElapsedMilliseconds} ms, {r.InputTokens}+{r.OutputTokens} tokens");
        else Console.WriteLine($"  brain: {outcome.Notes}");
        if (reply.Length == 0) reply = "Sorry, I couldn't think of an answer just now.";
        Console.WriteLine($"  -> reply: {reply}");
        await ReplyAsync(reply, remember: outcome.Reply is not null);
    }

    /// <summary>Shows the reply on the notch and, when spoken replies are on, says it with the microphone muted.</summary>
    Task ReplyAsync(string reply, bool remember = true)
    {
        bool speak = Cfg().WakeWord.SpokenReplies && !dry;
        converse.Replied(remember ? reply : "", speak, Now());
        notch.Show(NotchKind.Success, NotchPolicy.TailForDisplay(reply, 44), reply.Length > 44 ? NotchPolicy.TailForDisplay(reply, 60) : "");
        if (!speak) return Task.CompletedTask;
        if (wake is { } w) w.Muted = true;
        try { SapiVoice.Speak(reply); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Console.WriteLine($"  (could not speak: {ex.Message})"); }
        return Task.CompletedTask;
    }

    /// <summary>
    /// After a turn: wait until the command queue is idle (or a command is asking a question the user can answer by voice) and nothing
    /// is being spoken, then unmute. The microphone stays muted the whole time so MoonLeap never hears its own voice.
    /// </summary>
    async Task SettleTurnAsync(CancellationToken ct)
    {
        if (wake is { } w) w.Muted = true;
        var started = Stopwatch.GetTimestamp();
        try
        {
            while (!ct.IsCancellationRequested && Stopwatch.GetElapsedTime(started) < TimeSpan.FromMinutes(3))
            {
                bool asking;
                lock (pendingLock) asking = pendingAnswer is not null || pendingDictation is not null;
                bool working = Volatile.Read(ref commandsInFlight) > 0 && !asking;
                if (!working && !SapiVoice.IsSpeaking) break;
                await Task.Delay(60, ct);
            }
            await Task.Delay(250, ct); // the room's echo of the last word
        }
        catch (OperationCanceledException) { }
        finally { if (wake is { } w2) w2.Muted = false; }
    }

    /// <summary>Opens the next follow-up recording (no wake phrase needed) if the conversation is still going.</summary>
    void ArmFollowUp()
    {
        var seconds = Cfg().WakeWord.StayAwakeSeconds;
        if (wake is not { IsListening: true } w || seconds <= 0 || paused || !converse.Listen(Now())) { EndConversation(null); return; }
        HoldTrim();
        _ = recognizer.Prepare().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // keep the speech model warm
        converse.TurnDone(Now());
        converse.Listen(Now());
        followUpOpen = true;
        w.FollowUp(seconds);
        notch.StartListening();
        notch.Show(NotchKind.Listening, "Listening…", "Say \"bye\" when you're done");
        Console.WriteLine($"  (awake: listening for {seconds} s, no wake phrase needed)");
    }

    /// <summary>Back to sleep; only "Hey Moon" starts the next conversation.</summary>
    void EndConversation(string? why)
    {
        followUpOpen = false;
        if (!converse.Sleep()) return;
        if (why is not null) Console.WriteLine($"  (conversation over: {why})");
        if (Volatile.Read(ref voiceInFlight) == 0) TrimSoon();
    }

    /// <summary>
    /// --converse-test "hi how are you" "open notepad" "what about tomorrow" "bye" [--brain]: runs each line through the conversation as
    /// if spoken after "Hey Moon" and prints what MoonLeap would do. Nothing is run or typed; --brain asks the brain for the replies.
    /// </summary>
    internal static async Task<int> RunConverseTestAsync(string[] args)
    {
        var lines = args.SkipWhile(a => a != "--converse-test").Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (lines.Count == 0) { Console.WriteLine("Usage: MoonLeap.TrayHost --converse-test \"hi how are you\" \"open notepad\" \"bye\" [--brain]"); return 2; }
        var settings = MoonLeap.Platform.Windows.Settings.SettingsStore.LoadFromDisk();
        var session = new ConversationSession(TimeSpan.FromSeconds(Math.Max(1, settings.WakeWord.StayAwakeSeconds)));
        session.Wake(Now());
        Console.WriteLine($"HEY MOON (awake {settings.WakeWord.StayAwakeSeconds} s, spoken replies {(settings.WakeWord.SpokenReplies ? "on" : "off")})");
        try
        {
            foreach (var line in lines)
            {
                var text = WakeKeywords.StripWakePhrase(line, settings.WakeWord.Phrase);
                Console.WriteLine($"> \"{text}\"");
                var t0 = Stopwatch.GetTimestamp();
                var step = session.Heard(text, Now());
                if (step == ConversationStep.Goodbye) { Console.WriteLine("  -> goodbye, asleep"); break; }
                if (step == ConversationStep.Ignored) { Console.WriteLine("  -> asleep: ignored"); continue; }
                if (ConversationPhrases.LocalReply(text, DateTime.Now) is { } quick)
                    Console.WriteLine($"  -> local reply ({Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms): {quick}");
                else if (IsConversationCommand(text))
                    Console.WriteLine($"  -> command (push-to-talk route, origin Wake): {IntentParser.Parse(text)?.GetType().Name ?? "screen/sequence"}");
                else if (args.Contains("--brain"))
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.Brains.TimeoutSeconds + 30));
                    var outcome = await BrainDesk.AskAsync(settings.Brains, BrainTask.Answer, ConversationPhrases.BuildRequest(session.Turns(), text, DateTime.Now), null, cts.Token);
                    var reply = ConversationPhrases.CleanForSpeech(outcome.Reply?.Text);
                    Console.WriteLine($"  -> answer ({Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, {outcome.Tier}): {(reply.Length > 0 ? reply : "(none: " + outcome.Notes + ")")}");
                    session.Replied(reply, false, Now());
                }
                else Console.WriteLine("  -> answer by voice (brain, Answer task; add --brain to ask)");
                session.TurnDone(Now());
            }
        }
        finally { BrainDesk.Shutdown(); }
        Console.WriteLine($"Remembered turns: {session.Turns().Count}");
        return 0;
    }
}
