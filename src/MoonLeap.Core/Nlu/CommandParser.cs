using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>Close = close the windows; Quit = end the app completely, including background processes.</summary>
/// <remarks>Maximize, Minimize ("hide" means the same), FullScreen and Restore change a window's state; Move only comes from a "move X to desktop N" command.</remarks>
/// <remarks>Shrink is "make it smaller": restore when the window is maximized, otherwise minimize.</remarks>
public enum CommandVerb { Open, Close, Quit, ForceClose, Maximize, Minimize, FullScreen, Restore, Move, Shrink }

/// <param name="Then">"open Chrome full screen": a window change to make once the app is open.</param>
public sealed record ParsedCommand(CommandVerb Verb, string Target, bool All, CommandVerb? Then = null)
{
    /// <summary>The verbs that change a window rather than start or end an app. They are undone by "restore", so they run at a lower match score.</summary>
    public static bool IsWindowVerb(CommandVerb verb) => verb is CommandVerb.Maximize or CommandVerb.Minimize or CommandVerb.FullScreen or CommandVerb.Restore or CommandVerb.Move or CommandVerb.Shrink;
}

public static partial class CommandParser
{
    private const string VerbPattern =
        "force close|force quit|kill|terminate|get rid of|opened|opening|open|launched|launching|launch|start up|start|run|fire up|bring up|switch to|closed|closing|close|quit|exit|shut down|shut|stop|end"
        + "|maximi[sz]ed|maximi[sz]ing|maximi[sz]e|minimi[sz]ed|minimi[sz]ing|minimi[sz]e|hiding|hide|restore|restored|full ?screen";

    [GeneratedRegex("^(?<v>" + VerbPattern + @")\s+(?<t>.+)$")] private static partial Regex Command();
    [GeneratedRegex("^(?<v>" + VerbPattern + @")\b")] private static partial Regex VerbAtStart();
    [GeneratedRegex(@"\b(?:no wait|wait no|no no|i mean|scratch that|sorry|actually|rather)\b")] private static partial Regex Correction();
    [GeneratedRegex(@"^(?:no )+")] private static partial Regex LeadingNo();
    [GeneratedRegex(@"^(?:the |my |up )+")] private static partial Regex Determiners();
    [GeneratedRegex(@" (?:app|application|program|thing|thingy|one)$")] private static partial Regex AppSuffix();

    // "make Chrome full screen", "put Spotify in full screen", "Chrome full screen" (Parakeet often hears "for screen")
    private const string StateWord = @"(?:(?:full|for|fluid) ?screen(?: mode)?|maximi[sz]ed(?: mode)?|minimi[sz]ed(?: mode)?)";
    [GeneratedRegex(@"^(?:make|put|set)\s+(?<t>.+?)\s+(?:to\s+|in\s+|into\s+)?(?<s>" + StateWord + ")$")] private static partial Regex MakeState();
    [GeneratedRegex(@"^(?<t>.+?)\s+(?:in\s+)?(?<s>(?:full|for|fluid) ?screen(?: mode)?)$")] private static partial Regex TargetThenFullScreen();
    [GeneratedRegex(@"^(?<t>.+?)\s+(?:in\s+|on\s+)?(?<s>" + StateWord + ")$")] private static partial Regex OpenThen();

    private static CommandVerb ToStateVerb(string word) =>
        word.StartsWith("min", StringComparison.Ordinal) ? CommandVerb.Minimize
        : word.StartsWith("max", StringComparison.Ordinal) ? CommandVerb.Maximize
        : CommandVerb.FullScreen;

    /// <summary>"window", "this", "it": the window in front, not an app to look up.</summary>
    public static bool IsForegroundReference(string target)
    {
        var words = TextNormalizer.Normalize(target).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && words.All(w => w is "window" or "this" or "that" or "it" or "current" or "app" or "the" or "one" or "active" or "foreground"
            or "front" or "top" or "in" or "whatever" or "currently" or "focused" or "frontmost");
    }

    // Common garbles of the first word. Anything else that is not a verb is handled by GuessVerbs, which needs no list.
    private static readonly Dictionary<string, string> HeardAs = new()
    {
        ["course"] = "close", ["coast"] = "close", ["cost"] = "close", ["closely"] = "close", ["clothes"] = "close", ["clothe"] = "close", ["clos"] = "close",
        ["fluid"] = "full", ["hope"] = "open", ["oping"] = "open", ["oppen"] = "open", ["opan"] = "open",
    };

    private static string FixVerb(string text)
    {
        int space = text.IndexOf(' ');
        return space > 0 && HeardAs.TryGetValue(text[..space], out var verb) ? verb + text[space..] : text;
    }

    /// <summary>Words that begin other commands or ordinary replies. Starting with one of them rules out "a mumbled open, close or quit".</summary>
    private static readonly HashSet<string> OtherCommandWords = new()
    {
        "move", "send", "put", "take", "make", "set", "go", "show", "new", "create", "add", "remove", "delete", "switch", "jump", "change",
        "message", "text", "call", "search", "google", "find", "look", "tell", "no", "yes", "yeah", "yep", "nope", "okay", "ok", "what", "how", "why", "when", "where", "who",
    };

    /// <summary>A "target" starting with one of these makes the sentence a statement or a question: "chrome is open", "it was closed".</summary>
    private static readonly HashSet<string> StatementWords = new() { "is", "are", "was", "were", "am", "will", "would", "can", "could", "should", "did", "does", "do", "has", "have", "had", "not" };

    private static readonly (string Word, CommandVerb Verb)[] CoreVerbs = [("open", CommandVerb.Open), ("close", CommandVerb.Close), ("quit", CommandVerb.Quit)];

    /// <summary>
    /// When the first word is not a command verb at all ("Claude display settings" for "close display settings"), offers the rest of the
    /// phrase as a command under each core verb, with how much the first word sounds like that verb. The caller decides which verb
    /// makes the target resolve, so a mumbled verb is repaired by what follows it instead of by a list of known mishearings.
    /// </summary>
    public static IReadOnlyList<(ParsedCommand Command, double VerbSound)> GuessVerbs(string transcript)
    {
        var text = CollapseRepeats(TextNormalizer.Normalize(transcript));
        int space = text.IndexOf(' ');
        if (space <= 0 || VerbAtStart().IsMatch(text)) return [];
        var target = Determiners().Replace(text[(space + 1)..], "");
        target = AppSuffix().Replace(target, "").Trim();
        if (target.Length == 0 || target.Split(' ').Length > MaxTargetWords) return [];
        var first = text[..space];
        if (OtherCommandWords.Contains(first)) return []; // "move whatsapp to disturb" is a garbled move, not a garbled close
        if (StatementWords.Contains(target.Split(' ')[0])) return []; // "chrome is open" says how things are, it asks for nothing
        return CoreVerbs.Select(v => (new ParsedCommand(v.Verb, target, false), SoundMatcher.Compare(first, v.Word))).ToList();
    }

    /// <summary>"close close installed apps" and "quit whatsapp whatsapp whatsapp" are one command said with a stutter.</summary>
    [GeneratedRegex(@"\b(\w+(?: \w+)?)(?: \1\b)+")] private static partial Regex Repeats();
    private static string CollapseRepeats(string text) => Repeats().Replace(text, "$1");

    /// <summary>An app name taken from the middle of a longer command: lowercased, tidied, and with a stutter ("WhatsApp WhatsApp WhatsApp") collapsed.</summary>
    public static string CleanName(string name) => CollapseRepeats(TextNormalizer.Normalize(name));

    /// <summary>A command names one app, so a long run of words after the verb is ordinary talking, not a command.</summary>
    public const int MaxTargetWords = 6;

    /// <summary>
    /// The command in the utterance. Noise before it is skipped when the whole does not parse ("yeah so open Chrome"; see
    /// <see cref="NoisyTranscript.AfterJunk"/>), but a force close must be said cleanly from the start.
    /// </summary>
    public static ParsedCommand? Parse(string transcript)
    {
        // The same plain words IntentParser reads: changes of mind applied, polite wrappers off.
        if (SpokenCommand.Clean(transcript) is not { } said) return null;
        transcript = said;
        if (EverydayEnglish.IsTanglish(transcript) && Rewritten(transcript) is { } tamil) return tamil;
        if (ParseText(Prepare(transcript)) is { } command) return command;
        // The rest is prepared on its own, so its app name is repaired too ("so open spot if I").
        foreach (var rest in NoisyTranscript.AfterJunk(transcript))
            if (ParseText(Prepare(rest)) is { } salvaged)
                return salvaged.Verb == CommandVerb.ForceClose ? null : salvaged;
        // Everyday English: "can u open chrome for me", "notepad open". IntentParser reads the same plain form, so both agree.
        return Rewritten(transcript);
    }

    private static ParsedCommand? Rewritten(string transcript) =>
        EverydayEnglish.Rewrite(transcript) is { } plain && ParseText(Prepare(plain)) is { Verb: not CommandVerb.ForceClose } understood ? understood : null;

    /// <summary>The whole utterance as a command, with no noise skipped. IntentParser uses it, as it skips noise itself.</summary>
    internal static ParsedCommand? ParseWithoutSalvage(string transcript) => ParseText(Prepare(transcript));

    private static string Prepare(string transcript) =>
        FixVerb(CollapseRepeats(ApplySelfCorrection(Fillers().Replace(TextNormalizer.Normalize(NoisyTranscript.RepairAppNames(transcript)), ""))));

    /// <summary>"open notepad na", "close chrome bro", "open spotify right now": words after a command, not part of an app's name.
    /// Kept out of TextNormalizer, which also compares contact and app names ("Karthik Da" is a name).</summary>
    [GeneratedRegex(@"(?: (?:pls|plz|right now|na|naa|bro|yaar|yar|da|dude|buddy|quickly|immediately|asap|please|now|for me))+$")] private static partial Regex Fillers();

    private static ParsedCommand? ParseText(string text)
    {
        if (WindowPhrase(text) is { } windowCommand) return windowCommand;
        if (StateFirst(text) is { } stateCommand) return stateCommand;
        var m = Command().Match(text);
        if (!m.Success) return null;

        var target = m.Groups["t"].Value;
        bool all = target.StartsWith("all ");
        if (all) target = target[4..];
        // "close the chrome one": "the ... one" points at an app, it is not part of its name.
        if (target.StartsWith("the ", StringComparison.Ordinal) && target.EndsWith(" one", StringComparison.Ordinal) && target.Length > 8) target = target[..^4];
        target = Determiners().Replace(target, "");
        target = AppSuffix().Replace(target, "").Trim();
        if (target.Length == 0 || target is "app" or "application" or "program") return null;
        if (target.Split(' ').Length > MaxTargetWords) return null;

        var verb = ToVerb(m.Groups["v"].Value);
        CommandVerb? then = null;
        if (verb == CommandVerb.Open && OpenThen().Match(target) is { Success: true } open && open.Groups["t"].Value.Trim() is { Length: > 0 } opened)
        {
            then = ToStateVerb(open.Groups["s"].Value);
            target = opened;
        }
        return new ParsedCommand(verb, target, all, then);
    }

    /// <summary>"make Chrome full screen" and "Chrome full screen": the state comes last, so there is no leading verb to match.</summary>
    private static ParsedCommand? StateFirst(string text)
    {
        var m = MakeState().Match(text);
        if (!m.Success && !VerbAtStart().IsMatch(text)) m = TargetThenFullScreen().Match(text);
        if (!m.Success) return null;
        var target = AppSuffix().Replace(Determiners().Replace(m.Groups["t"].Value, ""), "").Trim();
        if (target.Length == 0 || target.Split(' ').Length > MaxTargetWords) return null;
        return new ParsedCommand(ToStateVerb(m.Groups["s"].Value), target, false);
    }

    /// <summary>"open chrome no wait edge" becomes "open edge"; "close vs code, I mean notepad" becomes "close notepad".</summary>
    private static string ApplySelfCorrection(string text)
    {
        var parts = Correction().Split(text).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (parts.Count < 2) return text;

        var last = LeadingNo().Replace(parts[^1], "").Trim();
        if (VerbAtStart().IsMatch(last)) return last;

        var verb = parts.Select(p => VerbAtStart().Match(p)).FirstOrDefault(v => v.Success);
        return verb is null ? last : $"{verb.Value} {last}";
    }

    private static CommandVerb ToVerb(string v) => v switch
    {
        "force close" or "force quit" or "kill" or "terminate" => CommandVerb.ForceClose,
        "close" or "closed" or "closing" or "get rid of" => CommandVerb.Close,
        "maximize" or "maximise" or "maximized" or "maximised" or "maximizing" or "maximising" => CommandVerb.Maximize,
        "minimize" or "minimise" or "minimized" or "minimised" or "minimizing" or "minimising" or "hide" or "hiding" => CommandVerb.Minimize,
        "restore" or "restored" => CommandVerb.Restore,
        "fullscreen" or "full screen" => CommandVerb.FullScreen,
        "quit" or "exit" or "shut down" or "shut" or "stop" or "end" => CommandVerb.Quit,
        _ => CommandVerb.Open,
    };
}
