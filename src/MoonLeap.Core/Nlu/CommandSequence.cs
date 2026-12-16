using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// "Open Notepad then force close Notepad" is two commands, run one after the other. A sentence is split only when every piece
/// is a command on its own, so "then" inside a message ("tell Mom I'll eat then leave"), a search ("search for then and now") or
/// an app's name stays where it is.
/// </summary>
public static partial class CommandSequence
{
    [GeneratedRegex(@"\s*[,.;]?\s+(?:and\s+)?(?:then|after\s+that|afterwards)[,]?\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Separator();

    /// <summary>The commands in order. A single-item list (the transcript itself) when it is not a sequence.</summary>
    public static IReadOnlyList<string> Split(string transcript)
    {
        // A message, a search or a call keeps its words: "then" belongs to what is said or searched.
        if (IntentParser.Parse(transcript) is not (null or AppIntent)) return [transcript];

        var parts = Separator().Split(transcript)
            .Select(p => p.Trim().Trim(',', '.', ';', ' '))
            .Where(p => p.Length > 0)
            .ToList();
        if (parts.Count < 2 || !parts.All(IsCommand)) return [transcript];
        return parts;
    }

    private static bool IsCommand(string part) => IntentParser.Parse(part) switch
    {
        null => false,
        AppIntent => CommandParser.Parse(part) is not null,
        _ => true,
    };
}
