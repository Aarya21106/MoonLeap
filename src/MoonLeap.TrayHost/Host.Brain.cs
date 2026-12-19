using System.Diagnostics;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// The understand fallback: when the rules do not know a sentence, a brain rewrites it into one line of MoonLeap's own command language.
// That line goes through the same rules and the same SafetyGate as spoken words, marked as an agent's plan (closing asks first), so a
// brain can never act directly. A line the rules still do not understand is dropped.
internal sealed partial class MoonLeapHost
{
    int toldNoBrain; // 1 once the notch has said no brain is available (once per session)

    /// <summary>The one-line rewrite. <see cref="TryBrainRewriteAsync"/> (Host.Agent.cs) calls it first, then the agent if it found no command.</summary>
    async Task<bool> TryOneLineRewriteAsync(string transcript)
    {
        var settings = Cfg().Brains;
        var said = transcript.Trim();
        if (SafetyGate.IsUntrusted(origin) || !settings.Enabled || !settings.UnderstandFallback || said.Length < 3 || said.Length > 500
            || !CommandRewriter.WorthAsking(said)) return false;
        var app = KeyboardInjector.ForegroundAppName();
        notch.Show(NotchKind.Working, "Thinking", NotchPolicy.TailForDisplay(said, 40));
        var timer = Stopwatch.StartNew();
        BrainDesk.Outcome outcome;
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds + 2)))
        {
            try { outcome = await BrainDesk.AskAsync(settings, BrainTask.Rewrite, CommandRewriter.BuildRequest(said, app), app, cts.Token); }
            catch (OperationCanceledException) { Console.WriteLine($"  brain: no answer in {settings.TimeoutSeconds} s"); return false; }
        }
        if (outcome.Reply is not { } reply)
        {
            if (outcome.Notes.Length > 0) Console.WriteLine($"  brain: {outcome.Notes}");
            // Say why once per session (not "Didn't catch that"); after that the usual notch, so it does not nag.
            if (Interlocked.Exchange(ref toldNoBrain, 1) != 0) return false;
            Console.WriteLine($"  -> NotUnderstood, and no brain could help: \"{NotchPolicy.TailForDisplay(said, 60)}\"");
            notch.Show(NotchKind.Warning, "No brain available", outcome.Notes.Contains("key", StringComparison.OrdinalIgnoreCase)
                ? "Add a key in Settings > Brains" : "Open Settings > Brains");
            return true;
        }
        var result = CommandRewriter.ParseReply(reply.Text, IsPlainCommand);
        Console.WriteLine($"  brain {reply.Model} ({outcome.Tier.ToString().ToLowerInvariant()}) {timer.ElapsedMilliseconds} ms, {reply.InputTokens}+{reply.OutputTokens} tokens: "
            + (result.Command is null ? result.Reason : $"\"{result.Command}\""));
        if (result.Command is null) return false;
        Console.WriteLine($"  -> Understood as: \"{result.Command}\"");
        notch.Show(NotchKind.Success, "Understood as", NotchPolicy.TailForDisplay(result.Command, 40));
        var previousOrigin = origin;
        origin = ActionOrigin.Rewrite;
        try { await HandleAsync(result.Command); }
        finally { origin = previousOrigin; }
        return true;
    }

    /// <summary>
    /// A line the rules understand as written: no guessed verb, and no typing (a brain must never choose what gets typed into the app in
    /// front, which could be a terminal). Dictation stays something only the user's own words start.
    /// </summary>
    static bool IsPlainCommand(string line) => IntentParser.Parse(line) switch
    {
        null or DictateIntent => false,
        AppIntent => CommandParser.Parse(line) is not null,
        _ => true,
    };
}
