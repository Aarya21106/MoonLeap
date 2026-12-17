namespace MoonLeap.Core.Nlu;

public enum Answer { None, Yes, No }

/// <summary>Reads a spoken yes/no. Anything longer than a few words is treated as a new command, not an answer.</summary>
public static class ConfirmationParser
{
    private static readonly HashSet<string> YesWords = new()
    {
        "yes", "yeah", "yep", "yup", "yea", "sure", "ok", "okay", "correct", "confirm", "affirmative", "absolutely", "definitely", "right",
    };
    private static readonly HashSet<string> NoWords = new()
    {
        "no", "nope", "nah", "cancel", "nevermind", "wrong", "negative", "abort", "dont", "stop",
    };

    public static Answer Parse(string transcript)
    {
        var text = TextNormalizer.Normalize(transcript);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > 4) return Answer.None;

        if (text is "do it" or "go ahead" or "thats right" or "that right" or "sounds good" or "please do") return Answer.Yes;
        if (words[0] == "send" && (words.Length == 1 || words[1] is "it" or "this" or "that" or "now")) return Answer.Yes; // "send it, bro"
        if (text is "go for it" or "yes please" or "lets go") return Answer.Yes;
        if (text.StartsWith("never mind") || text.StartsWith("not that") || text.StartsWith("do not")) return Answer.No;
        if (YesWords.Contains(words[0])) return Answer.Yes;
        if (NoWords.Contains(words[0])) return Answer.No;
        return Answer.None;
    }

    /// <summary>
    /// Nothing but yes/no words ("yes", "no no", "okay sure"). With no question open, such an utterance is a stray answer, not a
    /// command: "stop Spotify" is not one, "stop" is.
    /// </summary>
    public static bool IsBareAnswer(string transcript)
    {
        var words = TextNormalizer.Normalize(transcript).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is > 0 and <= 3 && words.All(w => YesWords.Contains(w) || NoWords.Contains(w));
    }

    /// <summary>"No, Julian Glass" after "use contact Priyan Class?": the name the user actually meant, or null when it is a plain no.</summary>
    public static string? Correction(string transcript)
    {
        var m = System.Text.RegularExpressions.Regex.Match(transcript.Trim(),
            @"^(?:no|nope|nah|not (?:him|her|that one))[,.!]?\s+(?:(?:it(?:'s| is)|i (?:said|meant)|say|call|use|the)\s+)*(?<n>[^.!?]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var name = m.Success ? m.Groups["n"].Value.Trim() : "";
        return name.Length == 0 || Parse(name) != Answer.None ? null : name;
    }
}
