using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// "Open Notepad then force close Notepad" is two commands, run one after the other. A sentence is split only when every piece
/// is a command on its own, so "then" inside a message ("tell Mom I'll eat then leave"), a search ("search for then and now") or
/// an app's name stays where it is.
/// </summary>
/// <remarks>
/// "and" splits too ("open Spotify and play some music"), but only before a command verb, so "Command and Conquer" and
/// "open notepad and chrome" stay whole. Once a piece carries words of its own (a message, a search, typing), it is not split further:
/// "open Notepad and type salt and pepper" types "salt and pepper".
/// </remarks>
public static partial class CommandSequence
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\s*[,.;]?\s+(?:and\s+)?(?:then|after\s+that|afterwards)[,]?\s+", Opt)]
    private static partial Regex Separator();

    [GeneratedRegex(@"\s*[,;]?\s+and\s+(?=(?:open|close|quit|exit|launch|start|play|pause|resume|stop|skip|mute|unmute|message|text|send|tell|search|google|look\s+up|go\s+to|switch\s+to|minimi[sz]e|maximi[sz]e|restore|hide|show|type|dictate|write|call|move|force\s+close|kill|turn)\b)", Opt)]
    private static partial Regex AndVerb();

    /// <summary>The commands in order. A single-item list (the transcript itself) when it is not a sequence.</summary>
    public static IReadOnlyList<string> Split(string transcript)
    {
        // A message, a search or a call keeps its words: "then" belongs to what is said or searched.
        if (IntentParser.Parse(transcript) is not (null or AppIntent)) return [transcript];

        var parts = Separator().Split(transcript)
            .Select(Tidy)
            .Where(p => p.Length > 0)
            .ToList();
        if (parts.Count >= 2 && parts.All(IsCommand))
            return parts.SelectMany(p => SplitOnAnd(p) ?? [p]).ToList();
        return SplitOnAnd(transcript) ?? [transcript];
    }

    private static string Tidy(string part) => part.Trim().Trim(',', '.', ';', ' ');

    /// <summary>"open Spotify and play some music": split before an "and" that starts a command, when the piece before it is one too. Null when there is no such split.</summary>
    private static List<string>? SplitOnAnd(string text)
    {
        if (text.IndexOfAny(['"', '“', '”']) >= 0) return null; // quoted words are never split
        foreach (Match m in AndVerb().Matches(text))
        {
            var left = Tidy(text[..m.Index]);
            var right = Tidy(text[(m.Index + m.Length)..]);
            if (left.Length == 0 || right.Length == 0 || !IsCommand(left)) continue;
            // A message, a search or typing keeps every word after its verb, "and" included.
            if (IsCommand(right) && IntentParser.Parse(right) is not AppIntent) return [left, right];
            if (SplitOnAnd(right) is { } rest) return [left, .. rest];
            if (IsCommand(right)) return [left, right];
        }
        return null;
    }

    private static bool IsCommand(string part) => IntentParser.Parse(part) switch
    {
        null => false,
        AppIntent => CommandParser.Parse(part) is not null,
        _ => true,
    };
}
