using Daxon.Core.Apps;

namespace Daxon.Core.Nlu;

public enum InterpretationKind { Execute, Confirm, NotFound, NotUnderstood }

/// <param name="Apps">Apps to act on (Execute) or candidates to ask about (Confirm), best first.</param>
public sealed record Interpretation(InterpretationKind Kind, CommandVerb Verb, IReadOnlyList<AppEntry> Apps, string Message);

public static class CommandInterpreter
{
    public const double ExecuteThreshold = 0.90;
    public const double ConfirmThreshold = 0.62;
    /// <summary>Closing the wrong app costs more than opening the wrong one, so suggestions must be closer.</summary>
    public const double CloseConfirmThreshold = 0.64;

    /// <summary>
    /// Closing (not quitting) asks the app to close itself and it can still prompt to save, so it is recoverable;
    /// and only a dozen or so apps are running, so a clear best match is trustworthy at a lower score than when opening.
    /// </summary>
    public const double CloseExecuteThreshold = 0.80;
    private const double CloseRequiredLead = 0.08;
    public const double HabitualThreshold = 0.72;
    public const double HabitualLead = 0.15;
    private const double RequiredLead = 0.04; // best must beat the runner-up by this much to run without asking

    private static string Shorten(string text) => text.Length <= 80 ? text : text[..77] + "...";

    /// <param name="installed">Apps that can be opened.</param>
    /// <param name="running">Apps that can be closed (evaluated lazily, only for close commands).</param>
    /// <param name="tools">Windows settings pages and tools (<see cref="SystemSettings.Entries"/>). They are ranked together with the apps, so
    /// "open display cities" can land on Display Settings and "close discord settings" does not need an exact name.</param>
    public static Interpretation Interpret(string transcript, IReadOnlyList<AppEntry> installed, Func<IReadOnlyList<AppEntry>> running,
        Func<AppEntry, double>? prior = null, IReadOnlyList<AppEntry>? tools = null)
    {
        var cmd = CommandParser.Parse(transcript);
        if (cmd is null) return Guess(transcript, installed, running, prior, tools);
        if (AliasPolicy.IsVague(cmd.Target))
            return new(InterpretationKind.NotUnderstood, cmd.Verb, [], $"Which one? Say the name of the app (heard \"{Shorten(transcript.Trim())}\").");
        return Resolve(cmd, installed, running, prior, tools).Result;
    }

    /// <summary>
    /// The first word was not a command verb. Try the rest as open, close and quit; a guess counts only if it would run without asking,
    /// and the verb whose target matches best (with a small bonus for sounding like the first word) wins.
    /// </summary>
    private static Interpretation Guess(string transcript, IReadOnlyList<AppEntry> installed, Func<IReadOnlyList<AppEntry>> running,
        Func<AppEntry, double>? prior, IReadOnlyList<AppEntry>? tools)
    {
        Interpretation? chosen = null;
        double chosenScore = 0;
        foreach (var (command, verbSound) in CommandParser.GuessVerbs(transcript))
        {
            var (result, score) = Resolve(command, installed, running, prior, tools);
            if (result.Kind != InterpretationKind.Execute) continue;
            double total = score + VerbSoundWeight * verbSound;
            if (total > chosenScore) { chosen = result; chosenScore = total; }
        }
        return chosen ?? new(InterpretationKind.NotUnderstood, CommandVerb.Open, [], $"I did not understand: \"{Shorten(transcript.Trim())}\"");
    }

    private const double VerbSoundWeight = 0.25;

    private static (Interpretation Result, double Score) Resolve(ParsedCommand cmd, IReadOnlyList<AppEntry> installed, Func<IReadOnlyList<AppEntry>> running,
        Func<AppEntry, double>? prior, IReadOnlyList<AppEntry>? tools)
    {
        if (cmd.Verb != CommandVerb.Open && AppGroups.TryGet(cmd.Target, out var processNames))
        {
            var group = running().Where(a => processNames.Contains(a.Id)).ToList();
            return group.Count > 0
                ? (new Interpretation(InterpretationKind.Execute, cmd.Verb, group, $"{cmd.Verb} {cmd.Target}"), 1.0)
                : (new Interpretation(InterpretationKind.NotFound, cmd.Verb, [], $"No {cmd.Target} are running."), 0);
        }

        IEnumerable<AppEntry> pool = cmd.Verb == CommandVerb.Open ? installed : running();
        if (tools is not null) pool = pool.Concat(tools);
        var ranked = AppMatcher.Rank(cmd.Target, pool, prior);
        double confirmAt = cmd.Verb == CommandVerb.Open ? ConfirmThreshold : CloseConfirmThreshold;
        if (ranked.Count == 0 || ranked[0].Score < confirmAt)
            return (new Interpretation(InterpretationKind.NotFound, cmd.Verb, [],
                cmd.Verb == CommandVerb.Open ? $"I could not find an app called \"{cmd.Target}\"." : $"\"{cmd.Target}\" is not running."), 0);

        var best = ranked[0];
        double second = ranked.Count > 1 ? ranked[1].Score : 0;
        // Closing is recoverable, and so is opening or closing a Windows settings page: both may run at a lower score than launching an app.
        bool gentleClose = cmd.Verb == CommandVerb.Close || best.App.Id.StartsWith(SystemSettings.IdPrefix, StringComparison.Ordinal);
        double executeAt = gentleClose ? CloseExecuteThreshold : ExecuteThreshold;
        double lead = gentleClose ? CloseRequiredLead : RequiredLead;
        bool clearWinner = best.Score >= executeAt && best.Score - second >= lead;

        // An app the user opens all the time that sounds clearly closer than anything else is worth opening without asking:
        // opening the wrong app costs little, while a question for every mumbled "Chrome" costs a lot.
        if (!clearWinner && cmd.Verb == CommandVerb.Open && prior is not null && prior(best.App) > 0
            && best.Score >= HabitualThreshold && best.Score - second >= HabitualLead)
            clearWinner = true;

        // Several processes of one app can share a display name (for example, helper processes): act on all of them.
        if (!clearWinner && best.Score >= executeAt)
        {
            var sameName = ranked.Where(m => m.Score >= best.Score - 1e-9
                && m.App.DisplayName.Equals(best.App.DisplayName, StringComparison.OrdinalIgnoreCase)).Select(m => m.App).ToList();
            if (sameName.Count == ranked.Count(m => m.Score >= best.Score - lead))
                return (new Interpretation(InterpretationKind.Execute, cmd.Verb, sameName, $"{cmd.Verb} {best.App.DisplayName}"), best.Score);
        }

        if (clearWinner)
            return (new Interpretation(InterpretationKind.Execute, cmd.Verb, [best.App], $"{cmd.Verb} {best.App.DisplayName}"), best.Score);

        var candidates = ranked.Where(m => m.Score >= confirmAt && m.Score >= best.Score - 0.10).Take(3).Select(m => m.App).ToList();
        return (new Interpretation(InterpretationKind.Confirm, cmd.Verb, candidates,
            $"Did you mean {string.Join(" or ", candidates.Select(c => c.DisplayName))}?"), best.Score);
    }
}
