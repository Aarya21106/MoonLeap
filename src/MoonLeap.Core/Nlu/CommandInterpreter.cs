using MoonLeap.Core.Apps;

namespace MoonLeap.Core.Nlu;

public enum InterpretationKind { Execute, Confirm, NotFound, NotUnderstood }

/// <param name="Apps">Apps to act on (Execute) or candidates to ask about (Confirm), best first.</param>
/// <param name="Then">A window change to make after opening ("open Chrome full screen").</param>
public sealed record Interpretation(InterpretationKind Kind, CommandVerb Verb, IReadOnlyList<AppEntry> Apps, string Message, CommandVerb? Then = null);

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
    public const double OpenClearScore = 0.80;
    public const double OpenClearLead = 0.12;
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
        return Interpret(cmd, installed, running, prior, tools);
    }

    /// <summary>For commands that were not spoken as one sentence, such as the app in "move Chrome to desktop 2".</summary>
    public static Interpretation Interpret(ParsedCommand cmd, IReadOnlyList<AppEntry> installed, Func<IReadOnlyList<AppEntry>> running,
        Func<AppEntry, double>? prior = null, IReadOnlyList<AppEntry>? tools = null) =>
        Resolve(cmd, installed, running, prior, tools).Result with { Then = cmd.Then };

    /// <summary>
    /// The first word was not a command verb. Try the rest as open, close and quit; a guess counts only if it would run without asking,
    /// and the verb whose target matches best (with a small bonus for sounding like the first word) wins.
    /// </summary>
    private static Interpretation Guess(string transcript, IReadOnlyList<AppEntry> installed, Func<IReadOnlyList<AppEntry>> running,
        Func<AppEntry, double>? prior, IReadOnlyList<AppEntry>? tools)
    {
        // A bare settings name is not a mumbled verb plus a name: "advanced display settings" must not become "close display settings".
        if (SystemSettings.IsExactName(CommandParser.CleanName(transcript)))
            return new(InterpretationKind.NotUnderstood, CommandVerb.Open, [], $"Say what to do with it: \"{Shorten(transcript.Trim())}\"");
        Interpretation? chosen = null, asked = null;
        double chosenScore = 0, askedScore = 0;
        foreach (var (command, verbSound) in CommandParser.GuessVerbs(transcript))
        {
            if (verbSound < MinGuessedVerbSound) continue;
            var (result, score) = Resolve(command, installed, running, prior, tools);
            // A first word that clearly sounds like the verb ("Claude" for "close") plus a target that is only roughly right: ask instead of dropping it.
            if (result.Kind == InterpretationKind.Confirm && verbSound >= MinGuessedDestructiveVerbSound)
            {
                double askTotal = score + VerbSoundWeight * verbSound;
                if (askTotal > askedScore) { asked = result; askedScore = askTotal; }
                continue;
            }
            if (result.Kind != InterpretationKind.Execute) continue;
            // Closing a Windows settings page loses nothing, so a fainter verb is enough there ("Flowers power plant" for "close power plan").
            if (command.Verb != CommandVerb.Open && verbSound < MinGuessedDestructiveVerbSound
                && !result.Apps.All(a => a.Id.StartsWith(SystemSettings.IdPrefix, StringComparison.Ordinal))) continue;
            double total = score + VerbSoundWeight * verbSound;
            if (total > chosenScore) { chosen = result; chosenScore = total; }
        }
        return chosen ?? asked ?? new(InterpretationKind.NotUnderstood, CommandVerb.Open, [], $"I did not understand: \"{Shorten(transcript.Trim())}\"");
    }

    private const double VerbSoundWeight = 0.25;

    /// <summary>
    /// A first word that is not a verb is only taken for a mumbled one if it sounds enough like it. "Claude display settings" is
    /// 0.73 like "close"; "Desktop one" is 0.16 and "No, what about" is 0.12. Without a floor, ordinary speech whose other words
    /// resembled an app closed WezTerm and opened WhatsApp. Opening is harmless, so its floor is low; closing or quitting an app costs
    /// the user their window, so a guess must sound clearly like the verb (closing a settings page needs only the low floor).
    /// </summary>
    public const double MinGuessedVerbSound = 0.30;
    public const double MinGuessedDestructiveVerbSound = 0.65;

    private static readonly HashSet<string> LeftoverWords = new() { "to", "a", "is", "in", "of", "and", "uh" };

    /// <summary>
    /// Ranks the spoken name, and again without one leading function word ("to ferra": the "to" is the start of "Opera"),
    /// and keeps the ranking whose best candidate leads by more. The thresholds for acting stay where they are.
    /// </summary>
    private static IReadOnlyList<AppMatch> RankTarget(string target, IEnumerable<AppEntry> pool, Func<AppEntry, double>? prior)
    {
        var apps = pool as IReadOnlyList<AppEntry> ?? pool.ToList();
        var whole = AppMatcher.Rank(target, apps, prior);
        int space = target.IndexOf(' ');
        if (space <= 0 || !LeftoverWords.Contains(target[..space])) return whole;
        var trimmed = AppMatcher.Rank(target[(space + 1)..], apps, prior);
        double Lead(IReadOnlyList<AppMatch> r) => r.Count == 0 ? 0 : r[0].Score - (r.Count > 1 ? r[1].Score : 0);
        return Lead(trimmed) > Lead(whole) && (trimmed.Count > 0 && (whole.Count == 0 || trimmed[0].Score >= whole[0].Score - 0.05)) ? trimmed : whole;
    }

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
        // Windows settings pages are opened and closed, not maximized or moved.
        if (tools is not null && !ParsedCommand.IsWindowVerb(cmd.Verb)) pool = pool.Concat(tools);
        var ranked = RankTarget(cmd.Target, pool, prior);
        double confirmAt = cmd.Verb == CommandVerb.Open ? ConfirmThreshold : CloseConfirmThreshold;
        if (ranked.Count == 0 || ranked[0].Score < confirmAt)
            return (new Interpretation(InterpretationKind.NotFound, cmd.Verb, [],
                cmd.Verb == CommandVerb.Open ? $"I could not find an app called \"{cmd.Target}\"." : $"\"{cmd.Target}\" is not running."), 0);

        var best = ranked[0];
        double second = ranked.Count > 1 ? ranked[1].Score : 0;
        // Closing is recoverable, and so is opening or closing a Windows settings page: both may run at a lower score than launching an app.
        bool gentleClose = cmd.Verb == CommandVerb.Close || ParsedCommand.IsWindowVerb(cmd.Verb) || best.App.Id.StartsWith(SystemSettings.IdPrefix, StringComparison.Ordinal);
        double executeAt = gentleClose ? CloseExecuteThreshold : ExecuteThreshold;
        double lead = gentleClose ? CloseRequiredLead : RequiredLead;
        bool clearWinner = best.Score >= executeAt && best.Score - second >= lead;

        // An app the user opens all the time that sounds clearly closer than anything else is worth opening without asking:
        // opening the wrong app costs little, while a question for every mumbled "Chrome" costs a lot.
        if (!clearWinner && cmd.Verb == CommandVerb.Open && prior is not null && prior(best.App) > 0
            && best.Score >= HabitualThreshold && best.Score - second >= HabitualLead)
            clearWinner = true;

        // Opening the wrong app costs little, so a clear and fairly close winner opens without a question ("Open Opera JX").
        if (!clearWinner && cmd.Verb == CommandVerb.Open && best.Score >= OpenClearScore && best.Score - second >= OpenClearLead)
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
