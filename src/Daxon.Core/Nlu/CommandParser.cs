using System.Text.RegularExpressions;

namespace Daxon.Core.Nlu;

/// <summary>Close = close the windows; Quit = end the app completely, including background processes.</summary>
public enum CommandVerb { Open, Close, Quit, ForceClose }

public sealed record ParsedCommand(CommandVerb Verb, string Target, bool All);

public static partial class CommandParser
{
    private const string VerbPattern =
        "force close|force quit|kill|terminate|opened|opening|open|launched|launching|launch|start up|start|run|fire up|bring up|switch to|closed|closing|close|quit|exit|shut down|shut|stop|end";

    [GeneratedRegex("^(?<v>" + VerbPattern + @")\s+(?<t>.+)$")] private static partial Regex Command();
    [GeneratedRegex("^(?<v>" + VerbPattern + @")\b")] private static partial Regex VerbAtStart();
    [GeneratedRegex(@"\b(?:no wait|wait no|no no|i mean|scratch that|sorry|actually|rather)\b")] private static partial Regex Correction();
    [GeneratedRegex(@"^(?:no )+")] private static partial Regex LeadingNo();
    [GeneratedRegex(@"^(?:the |my |up )+")] private static partial Regex Determiners();
    [GeneratedRegex(@" (?:app|application|program)$")] private static partial Regex AppSuffix();

    // Common garbles of the first word. Anything else that is not a verb is handled by GuessVerbs, which needs no list.
    private static readonly Dictionary<string, string> HeardAs = new()
    {
        ["course"] = "close", ["coast"] = "close", ["cost"] = "close", ["closely"] = "close", ["clothes"] = "close", ["clothe"] = "close", ["clos"] = "close",
        ["hope"] = "open", ["oping"] = "open", ["oppen"] = "open", ["opan"] = "open",
    };

    private static string FixVerb(string text)
    {
        int space = text.IndexOf(' ');
        return space > 0 && HeardAs.TryGetValue(text[..space], out var verb) ? verb + text[space..] : text;
    }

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
        return CoreVerbs.Select(v => (new ParsedCommand(v.Verb, target, false), SoundMatcher.Compare(first, v.Word))).ToList();
    }

    /// <summary>"close close installed apps" and "quit whatsapp whatsapp whatsapp" are one command said with a stutter.</summary>
    [GeneratedRegex(@"\b(\w+(?: \w+)?)(?: \1\b)+")] private static partial Regex Repeats();
    private static string CollapseRepeats(string text) => Repeats().Replace(text, "$1");

    /// <summary>A command names one app, so a long run of words after the verb is ordinary talking, not a command.</summary>
    public const int MaxTargetWords = 6;

    public static ParsedCommand? Parse(string transcript)
    {
        var text = FixVerb(CollapseRepeats(ApplySelfCorrection(TextNormalizer.Normalize(transcript))));
        var m = Command().Match(text);
        if (!m.Success) return null;

        var target = m.Groups["t"].Value;
        bool all = target.StartsWith("all ");
        if (all) target = target[4..];
        target = Determiners().Replace(target, "");
        target = AppSuffix().Replace(target, "").Trim();
        if (target.Length == 0 || target is "app" or "application" or "program") return null;
        if (target.Split(' ').Length > MaxTargetWords) return null;

        return new ParsedCommand(ToVerb(m.Groups["v"].Value), target, all);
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
        "close" or "closed" or "closing" => CommandVerb.Close,
        "quit" or "exit" or "shut down" or "shut" or "stop" or "end" => CommandVerb.Quit,
        _ => CommandVerb.Open,
    };
}
