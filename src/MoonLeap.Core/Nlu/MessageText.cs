using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Tidies the words of a message: "tell him that his shoelace is untied" is sent as "his shoelace is untied", and
/// <c>like, "Hi, how are you?"</c> as <c>Hi, how are you?</c>. Inner punctuation and casing are kept.
/// </summary>
public static partial class MessageText
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // "like" only counts with a comma, colon or quote after it, so "like the photo I sent" keeps its first word.
    [GeneratedRegex(@"^(?:(?:(?:and\s+)?(?:say|saying|says|that says)|(?:and\s+)?(?:tell|telling)\s+(?:him|her|them)(?:\s+(?:that|to))?|that)[,:]?\s+|like\s*[,:]\s*|like\s+(?=[""“”])|[,:]\s*)", Opt)]
    private static partial Regex LeadIn();

    // "I'm late on WhatsApp": the app named at the end belongs to the command, not the message.
    [GeneratedRegex(@"[,]?\s+(?:on|in|via|using|over|through)\s+whats\s?app[.!]?$", Opt)]
    private static partial Regex TrailingApp();

    private static readonly (char Open, char Close)[] QuotePairs =
        [('"', '"'), ('“', '”'), ('”', '”'), ('“', '“'), ('\'', '\''), ('‘', '’'), ('’', '’')];

    private static bool IsDoubleQuote(char c) => c is '"' or '“' or '”';

    public static string Clean(string body)
    {
        body = body.Trim();
        var text = body;
        for (int i = 0; i < 3; i++)
        {
            var next = LeadIn().Replace(text, "", 1).Trim();
            if (next == text || next.Length == 0) break;
            text = next;
        }
        text = TrailingApp().Replace(text, "").Trim();
        text = Unquote(text);
        return text.Length == 0 ? body : text;
    }

    /// <summary>Removes quote marks that wrap the whole message: <c>"I am busy."</c> is <c>I am busy.</c>, but <c>"hi" and "bye"</c> is kept.</summary>
    private static string Unquote(string text)
    {
        if (text.Length >= 2)
        {
            // A full stop said after the closing quote: "I am busy".
            var core = text[^1] is '.' or '!' or '?' && text.Length >= 3 ? text[..^1] : text;
            foreach (var (open, close) in QuotePairs)
            {
                if (core.Length < 3 || core[0] != open || core[^1] != close) continue;
                var inner = core[1..^1];
                bool wraps = IsDoubleQuote(open) ? !inner.Any(IsDoubleQuote) : !inner.Contains(open + " ") && !inner.Contains(" " + close);
                if (wraps && inner.Trim().Length > 0) return inner.Trim();
            }
        }
        // Only an opening (or only a closing) double quote was heard.
        int quotes = text.Count(IsDoubleQuote);
        if (quotes == 1 && text.Length > 1)
        {
            if (IsDoubleQuote(text[0])) return text[1..].Trim();
            if (IsDoubleQuote(text[^1])) return text[..^1].Trim();
        }
        return text;
    }
}
