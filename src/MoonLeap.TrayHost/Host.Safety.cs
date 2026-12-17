using MoonLeap.Core.Safety;
using MoonLeap.Core.Ui;

namespace MoonLeap.TrayHost;

internal sealed partial class MoonLeapHost
{
    /// <summary>
    /// Runs an action past <see cref="SafetyGate"/>: Deny is reported and refused, Confirm asks <paramref name="question"/>,
    /// Allow goes ahead. True only when the action may run.
    /// </summary>
    async Task<bool> PassGateAsync(ActionRecord action, string question, bool sticky = false)
    {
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
