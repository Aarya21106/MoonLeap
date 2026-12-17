using MoonLeap.Core.Safety;
using MoonLeap.Core.Ui;

namespace MoonLeap.TrayHost;

internal sealed partial class MoonLeapHost
{
    /// <summary>Who the command being handled came from: the user's own words (Reflex) or a brain's rewrite of them (Agent).</summary>
    ActionOrigin origin = ActionOrigin.Reflex;

    /// <summary>
    /// Runs an action past <see cref="SafetyGate"/>: Deny is reported and refused, Confirm asks <paramref name="question"/>,
    /// Allow goes ahead. True only when the action may run.
    /// </summary>
    async Task<bool> PassGateAsync(ActionRecord action, string question, bool sticky = false)
    {
        action = action with { Origin = origin }; // a brain's rewrite is an untrusted plan: closing asks first, for example
        var verdict = SafetyGate.Evaluate(action);
        if (verdict.Denied)
        {
            Console.WriteLine($"  Refused: {verdict.Reason}");
            notch.Show(NotchKind.Warning, "Not allowed", NotchPolicy.TailForDisplay(verdict.Reason, 44));
            return false;
        }
        return !verdict.NeedsConfirmation || await AskAsync(question, sticky);
    }

    /// <summary>The gate's answer as one line for dry runs: "allow", "ask first (why)" or "refuse (why)".</summary>
    static string Describe(GateVerdict verdict) => verdict.Verdict switch
    {
        Verdict.Allow => "allow",
        Verdict.Confirm => $"ask first ({verdict.Reason})",
        _ => $"refuse ({verdict.Reason})",
    };
}
