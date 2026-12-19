using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

public static partial class TextNormalizer
{
    [GeneratedRegex(@"[^a-z0-9+#\s]")] private static partial Regex Punctuation();
    [GeneratedRegex(@"(\w)[\u0027\u2019]s\b")] private static partial Regex Possessive(); // "microsoft's store" -> "microsoft store"
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\b[a-z0-9](?: [a-z0-9])+\b")] private static partial Regex SpacedLetters();
    [GeneratedRegex(@"\b(?:um+|uh+|er+m?|hmm+)\b|^ah+\b")] private static partial Regex Hesitations();
    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay|yo) )?(?:(?:moonleap|moon leap|moon) )?(?:(?:please|pls|plz|kindly) )?(?:(?:can|could|would|will) you )?(?:(?:i (?:want|need|would like|wanna|d like) you to|go ahead and|lets|just) )?(?:(?:please|pls|plz|kindly) )?")]
    private static partial Regex LeadingPoliteness();
    /// <summary>Politeness and acknowledgements after the command, often a nearby voice: "open Chrome thank you", "pause the music okay".</summary>
    [GeneratedRegex(@"(?: (?:please|for me|now|quickly|thanks|thank you|yeah|yes|yep|okay|ok))+$")] private static partial Regex TrailingPoliteness();

    /// <summary>Lowercase, strip punctuation and fillers, and join spelled-out letters ("v s code" becomes "vs code").</summary>
    public static string Normalize(string text)
    {
        var s = Possessive().Replace(text.ToLowerInvariant(), "$1").Replace("'", "").Replace("-", " ").Replace("&", " and ");
        s = Punctuation().Replace(s, " ");
        s = Hesitations().Replace(s, " ");
        s = Spaces().Replace(s, " ").Trim();
        s = SpacedLetters().Replace(s, m => m.Value.Replace(" ", ""));
        s = LeadingPoliteness().Replace(s, "");
        s = TrailingPoliteness().Replace(s, "");
        return s.Trim();
    }

    /// <summary>Normalised and without spaces, for comparing names ("wi fi" equals "wifi").</summary>
    public static string Squash(string text) => Normalize(text).Replace(" ", "");
}
