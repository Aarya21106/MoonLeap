using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// More ways of saying a WhatsApp message: the app named first ("Go to WhatsApp and message Tarun ..."), "let Tarun know that ...",
/// "ask Tarun on WhatsApp if ...", "WhatsApp Tarun hi", and a quoted or "like,"-led message. Contact names are tidied in one place,
/// so "a WhatsApp to Tarun" or "Tarun on WhatsApp" is just "Tarun".
/// </summary>
public static partial class IntentParser
{
    private const string Quote = @"[""“”]";
    private const string NotContact = @"(?!(?:me|us|it|him|her|them|you|everyone|everybody|someone|somebody)\b)";
    private const string OnWhatsApp = @"(?:on|via|through|over|in|using)\s+whats\s?app";

    // "Go to WhatsApp and message Tarun ...", "open WhatsApp, then text Mom ...", "on WhatsApp, message Tarun ..."
    [GeneratedRegex(@"^(?:go\s+to|open(?:\s+up)?|launch|start|switch\s+to|bring\s+up|in|on|using|via|through)\s+(?:the\s+)?whats\s?app(?:\s+app)?(?:\s*[,.;:]\s*|\s+)(?:(?:and|then)[,]?\s+)*(?<rest>(?:message|msg|text|send|tell|ask|let|write|compose|draft|call|ring|dial|video|chat|search|find|look\s+up|open|show)\b.+)$", Opt)]
    private static partial Regex ViaWhatsApp();

    // "message Tarun "I am busy"", "text Mom, like, "on my way""
    [GeneratedRegex(@"^" + Send + @"\s+(?<c>[^.!?,:;""“”]+?)\s*[,:]?\s*(?:(?:like|saying|say)\s*[,:]?\s*)?(?<m>" + Quote + @".*)$", Opt)]
    private static partial Regex MessageQuoted();

    // "message Tarun, like, I am very busy today"
    [GeneratedRegex(@"^" + Send + @"\s+(?<c>[^.!?,:;""“”]+?)(?:\s*[,:]\s*|\s+)like\s*[,:]\s*(?<m>\S.*)$", Opt)]
    private static partial Regex MessageLike();

    // "let Tarun know on WhatsApp that the cab is here", "let Priya know I reached"
    [GeneratedRegex(@"^let\s+" + NotContact + @"(?<c>[^.!?,]+?)\s+know(?:\s+" + OnWhatsApp + @")?(?:\s+that\b|\s*[,:])?\s+(?<m>\S.*)$", Opt)]
    private static partial Regex LetKnow();

    // "ask Tarun on WhatsApp if he is free": only with WhatsApp said, since "ask Google ..." is not a message. The words are kept as said.
    [GeneratedRegex(@"^ask\s+" + NotContact + @"(?<c>[^.!?,]+?)\s+" + OnWhatsApp + @"[,:]?\s+(?<m>\S.*)$", Opt)]
    private static partial Regex AskOnWhatsApp();

    [GeneratedRegex(@"^ask\s+" + NotContact + @"(?<c>[^.!?,]+?)\s+(?<m>(?:if|whether|when|where|what|why|how|who|to|about)\b.+?)\s+" + OnWhatsApp + @"$", Opt)]
    private static partial Regex AskThenOnWhatsApp();

    // "WhatsApp Tarun hi how are you", "WhatsApp Rahul, are you coming?"
    [GeneratedRegex(@"^whats\s?app[,:]?\s+(?!(?:video|voice|call|called|calling|group|groups|chat|chats|search|web|desktop|settings|me|is|was|isn['’]?t|not|and|then|app|status|update|message|messages|for)\b)(?<w>\S.*)$", Opt)]
    private static partial Regex WhatsAppFirst();

    /// <summary>The usual first words of a message: a greeting, "I'm", "are you", "call me".</summary>
    [GeneratedRegex(@"^(?:hi+|hello|hey|hola|namaste|yo|good\s+(?:morning|afternoon|evening|night)|gm|gn|(?:are|can|could|will|would|do|did|have|should)\s+(?:you|u)|where\s+are|what['’]?s\s+up|what\s+is\s+up|how\s+(?:are|is|was|r)|i\s+am|i['’]m|im|i\s+will|i['’]ll|i['’]ve|i\s+have|i\s+was|i\s+need|i\s+want|i\s+reached|call\s+me|please|pls|thank\s+you|thanks|happy\s+birthday|see\s+you|sorry|let['’]?s|don['’]t|on\s+my\s+way|running\s+late|reached)\b", Opt)]
    private static partial Regex Opener();

    // "a WhatsApp to Tarun", "a message to Tarun", "(call) to Tarun": the noun or the "to" before the name.
    [GeneratedRegex(@"^to\s+(?=\S)|^(?:an?\s+)?(?:whats\s?app(?:\s+(?:message|text|msg))?|(?:whats\s?app\s+)?(?:message|text|msg))\s+(?:to|for)\s+", Opt)]
    private static partial Regex LeadingNoun();

    // "Tarun on WhatsApp", "Tarun a WhatsApp message", "Tarun a message": the app or the noun after the name.
    [GeneratedRegex(@"(?:\s+" + OnWhatsApp + @"|\s+an?\s+(?:whats\s?app\s+)?(?:message|text|msg)|\s+an?\s+whats\s?app)+$", Opt)]
    private static partial Regex TrailingNoun();

    private static string Contact(Match m) => ContactName(Name(m, "c"));

    /// <summary>A contact as spoken, without the words that belong to the command: never "Tarun on WhatsApp" or "a WhatsApp to Tarun".</summary>
    internal static string ContactName(string name)
    {
        var c = TrailingNoun().Replace(LeadingNoun().Replace(name.Trim(), ""), "").Trim().Trim(',', '.', ':', ';', '"', '\'').Trim();
        return c.Length == 0 ? name.Trim() : c;
    }

    /// <summary>"Tarun hi how are you": the name is the first one to three words when the rest starts like a message. Null when it does not.</summary>
    private static (string Contact, string Text)? SplitAtOpener(string words)
    {
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int k = 1; k <= Math.Min(3, parts.Length - 1); k++)
        {
            var rest = string.Join(' ', parts[k..]);
            if (!Opener().IsMatch(rest)) continue;
            var name = string.Join(' ', parts[..k]).Trim(',', '.', ':', ';');
            if (name.Length == 0 || Opener().IsMatch(name)) return null;
            return (ContactName(name), MessageText.Clean(rest));
        }
        return null;
    }

    /// <summary>"Tarun, I'm outside" (the name before a comma) or "Tarun hi how are you" (before a message opener). Only used when WhatsApp was said.</summary>
    private static (string Contact, string Text)? SplitNameAndWords(string words)
    {
        int comma = words.IndexOf(',');
        if (comma > 0)
        {
            var name = words[..comma].Trim();
            var text = MessageText.Clean(words[(comma + 1)..]);
            int count = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (count is >= 1 and <= 3 && name.Any(char.IsLetter) && !Opener().IsMatch(name) && text.Any(char.IsLetterOrDigit))
                return (ContactName(name), text);
        }
        return SplitAtOpener(words);
    }

    /// <summary>"Go to WhatsApp and message Tarun, like, ...": the rest is read as its own command, and only a WhatsApp reading of it counts.</summary>
    private static Intent? ParseViaWhatsApp(string raw)
    {
        if (Match(ViaWhatsApp(), raw) is not { } m) return null;
        var rest = m.Groups["rest"].Value.Trim();
        var intent = Parse(rest);
        // "send Tarun hi": with WhatsApp already said, "send" before a name is "message".
        if (intent is null or AppIntent && rest.StartsWith("send ", StringComparison.OrdinalIgnoreCase)) intent = Parse("message " + rest[5..]);
        return intent switch
        {
            WhatsAppLooseIntent loose => SplitNameAndWords(loose.Words) is { } said ? new WhatsAppMessageIntent(said.Contact, said.Text) : loose,
            WebSearchIntent search => new WhatsAppSearchIntent(search.Query),
            WhatsAppMessageIntent or WhatsAppComposeIntent or WhatsAppChatIntent or WhatsAppCallIntent or WhatsAppGroupIntent or WhatsAppSearchIntent => intent,
            _ => null,
        };
    }
}
