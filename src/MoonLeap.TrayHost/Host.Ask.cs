using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

// Questions and dictation: yes/no by voice or Y / N, corrections, and waiting for message text.
internal sealed partial class MoonLeapHost
{
    /// <summary>The open question takes Y from the keyboard only: a spoken "yes" does not count (a "no" still does).</summary>
    bool pendingKeyOnly;

    /// <summary>
    /// Asks a yes/no question. Answer by voice ("yes", "no"), or press Y / N (Esc = no). No answer in 20 s counts as no.
    /// <paramref name="keyOnly"/>: an agent's system shortcut or open; only a deliberate Y key says yes.
    /// </summary>
    async Task<bool> AskAsync(string question, bool sticky = false, bool correctable = false, bool keyOnly = false, CountdownConfirm? countdown = null)
    {
        // Decided by mode, not by console state: the installed host is a Windows program with no console, so its input counts as
        // "redirected", yet push-to-talk questions are answered by voice or the Y / N hook below.
        if (typed is not null)
        {
            if (Console.IsInputRedirected) { Console.WriteLine($"  ? {question} (no console, assuming no)"); return false; }
            Console.Write($"  ? {question} [y/n] ");
            var k = Console.ReadKey(intercept: true).Key;
            Console.WriteLine(k == ConsoleKey.Y ? "y" : "n");
            return k == ConsoleKey.Y;
        }

        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (pendingLock) { pendingAnswer?.TrySetResult(false); pendingAnswer = answer; pendingSticky = sticky; pendingCorrectable = correctable; pendingCorrection = null; questionSuperseded = false; pendingKeyOnly = keyOnly; }
        Console.WriteLine(keyOnly ? $"  ? {question}  Press Y / N" : $"  ? {question}  Say yes or no (or press Y / N)");
        bool byVoice = Cfg().Commands.VoiceAnswers && !keyOnly;
        // An agent's countdown: Y is Now, N or Esc is Cancel; running out means no for sending, paying, deleting or credentials.
        var hint = byVoice ? "Say yes or no, or press Y / N" : "Press Y or N";
        if (countdown is not null)
            hint = $"Y = Now, N = Cancel · {(countdown.TimeoutAnswer ? "goes ahead" : "cancels")} in {countdown.Duration.TotalSeconds:0} s";
        notch.Ask(char.ToUpperInvariant(question[0]) + question[1..], hint);
        if (byVoice) recorder?.HoldWarm(true); // microphone ready, so even a very quick "yes" is caught whole

        answerHook?.CaptureAnswers(yes => answer.TrySetResult(yes));
        _ = Task.Run(async () =>
        {
            while (!answer.Task.IsCompleted)
            {
                try
                {
                    if (Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(intercept: true).Key;
                        if (key == ConsoleKey.Y) answer.TrySetResult(true);
                        else if (key is ConsoleKey.N or ConsoleKey.Escape) answer.TrySetResult(false);
                    }
                }
                catch (InvalidOperationException) { return; }
                await Task.Delay(40);
            }
        });

        int seconds = countdown is not null ? (int)Math.Ceiling(countdown.Duration.TotalSeconds)
            : sticky ? Math.Max(45, Cfg().Commands.AnswerTimeoutSeconds) : Cfg().Commands.AnswerTimeoutSeconds;
        bool answered = await RepliedInTimeAsync(answer.Task, seconds);
        bool yes = answered && answer.Task.Result;
        if (countdown is not null)
        {
            if (answered) countdown.Respond(yes, byKey: true); // the hook and the console only pass a yes that the mode allows
            else countdown.Tick(countdown.Duration);
            yes = countdown.Answer == true;
            answered = true;
            if (countdown.State == CountdownState.TimedOut) Console.WriteLine($"  (countdown over: {(yes ? "going ahead" : "cancelled")})");
        }
        answer.TrySetResult(false); // timed out or answered: stop the key reader
        answerHook?.CaptureAnswers(null);
        lock (pendingLock) { if (pendingAnswer == answer) { pendingAnswer = null; pendingSticky = false; pendingCorrectable = false; pendingKeyOnly = false; } }
        notch.EndQuestion();
        if (byVoice) recorder?.HoldWarm(false);
        if (!answered)
        {
            Console.WriteLine("  (no answer, cancelled)");
            notch.Show(NotchKind.Warning, "No answer", "Cancelled");
        }
        else if (!yes) notch.Show(NotchKind.Idle);
        return yes;
    }

    /// <summary>
    /// Waits for a spoken or typed reply. The clock does not run out while the user is holding the hotkey or their words are still
    /// being read: an answer that started in time counts, however long it takes to say.
    /// </summary>
    async Task<bool> RepliedInTimeAsync(Task reply, int seconds)
    {
        var started = Stopwatch.GetTimestamp();
        var limit = TimeSpan.FromSeconds(seconds);
        while (true)
        {
            var left = limit - Stopwatch.GetElapsedTime(started);
            if (left <= TimeSpan.Zero)
            {
                if (Volatile.Read(ref voiceInFlight) == 0 || left < TimeSpan.FromMinutes(-3)) return reply.IsCompleted;
                left = TimeSpan.FromMilliseconds(200);
            }
            if (await Task.WhenAny(reply, Task.Delay(left)) == reply) return true;
        }
    }

    /// <summary>If message text is being waited for, this utterance is it (empty included: the listener asks once more).</summary>
    bool HandledAsDictation(string text)
    {
        TaskCompletionSource<string>? waiting;
        lock (pendingLock) waiting = pendingDictation;
        return waiting is not null && waiting.TrySetResult(text);
    }

    /// <summary>Asks what to say and takes the next utterance verbatim. Null if the user cancels, says nothing twice, or does not answer in time.</summary>
    async Task<string?> ListenForMessageAsync(string who)
    {
        recorder?.HoldWarm(true);
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (pendingLock) pendingDictation = said;
                Console.WriteLine($"  ? What should the message to {who} say?  Hold the hotkey and speak (say \"cancel\" to stop)");
                notch.Ask($"Message to {who}", attempt == 0 ? "Hold Ctrl+Win and say your message" : "Didn't catch that · hold Ctrl+Win and speak");
                bool replied = await RepliedInTimeAsync(said.Task, Math.Max(30, Cfg().Commands.AnswerTimeoutSeconds));
                lock (pendingLock) { if (pendingDictation == said) pendingDictation = null; }
                notch.EndQuestion();
                if (!replied)
                {
                    Console.WriteLine("  (no message, cancelled)");
                    notch.Show(NotchKind.Warning, "No message", "Cancelled");
                    return null;
                }
                var text = said.Task.Result.Trim();
                if (text.Length == 0) continue; // nothing heard: ask once more
                if (ConfirmationParser.Parse(text) == Answer.No)
                {
                    Console.WriteLine("  Cancelled.");
                    notch.Show(NotchKind.Idle);
                    return null;
                }
                return MessageText.Clean(text);
            }
            Console.WriteLine("  (nothing heard twice, message cancelled)");
            notch.Show(NotchKind.Warning, "Didn't catch that", "Message cancelled");
            return null;
        }
        finally { recorder?.HoldWarm(false); }
    }

    /// <summary>True when the last question was dropped because the user said a different command. Asking the next candidate then would be wrong: they have moved on.</summary>
    bool QuestionSuperseded() { lock (pendingLock) return questionSuperseded; }

    /// <summary>If a question is waiting and the utterance is a yes/no, answer it. A different command cancels the question.</summary>
    bool HandledAsAnswer(string text)
    {
        TaskCompletionSource<bool>? waiting; bool sticky, correctable, keyOnly;
        lock (pendingLock) { waiting = pendingAnswer; sticky = pendingSticky; correctable = pendingCorrectable; keyOnly = pendingKeyOnly; }
        if (waiting is null) return false;
        if (keyOnly && !string.IsNullOrWhiteSpace(text))
        {
            // Only the key says yes here; a spoken "no" (or anything else) cancels.
            if (ConfirmationParser.Parse(text) == Answer.Yes)
            {
                Console.WriteLine("  (this one needs the Y key)");
                notch.Remind("Press Y to go ahead, N to stop");
                return true;
            }
            waiting.TrySetResult(false);
            return true;
        }
        bool byVoice = Cfg().Commands.VoiceAnswers;

        // Silence or a cough is not an answer and not a new command: keep the question open, and put it back on screen.
        if (string.IsNullOrWhiteSpace(text))
        {
            Console.WriteLine("  (nothing heard, still waiting for your answer)");
            notch.Remind(byVoice ? "Didn't catch that · say yes or no, or press Y / N" : "Press Y or N");
            return true;
        }
        if (!byVoice) { Supersede(waiting); return false; } // keyboard-only: speech is a new command

        switch (ConfirmationParser.Parse(text))
        {
            case Answer.Yes: waiting.TrySetResult(true); return true;
            case Answer.No: waiting.TrySetResult(false); return true;
        }
        // "no, Ragul Class", or just "Ragul Class" / "send a message to Ragul Class" said again after a misheard name.
        if (correctable && (ConfirmationParser.Correction(text) ?? ContactResolver.NameFromReply(text, LoadContacts())) is { } name)
        {
            lock (pendingLock) pendingCorrection = name;
            waiting.TrySetResult(false);
            return true;
        }
        if (sticky)
        {
            // Something else was said (a misheard word, a side remark). Do not forget the question.
            Console.WriteLine($"  (still waiting: say yes or no, or press Y / N)");
            notch.Remind($"Heard “{NotchPolicy.TailForDisplay(text, 18)}” · say yes or no");
            return true;
        }
        Supersede(waiting); // something else was said: drop the question, run the new command
        return false;
    }

    void Supersede(TaskCompletionSource<bool> question)
    {
        lock (pendingLock) questionSuperseded = true;
        question.TrySetResult(false);
    }
}
