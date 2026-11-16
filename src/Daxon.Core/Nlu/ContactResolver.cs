using Daxon.Core.Apps;

namespace Daxon.Core.Nlu;

public enum ContactResolution { Found, Ambiguous, NotFound }

/// <param name="Contact">Best match (Id holds the phone number); null when NotFound.</param>
public sealed record ContactResult(ContactResolution Kind, AppEntry? Contact, IReadOnlyList<AppEntry> Candidates);

public static class ContactResolver
{
    private const double NextGuessWindow = 0.15;

    public static ContactResult Resolve(string spokenName, IReadOnlyList<AppEntry> contacts)
    {
        var ranked = AppMatcher.Rank(spokenName, contacts);
        if (ranked.Count == 0 || ranked[0].Score < CommandInterpreter.ConfirmThreshold)
            return new(ContactResolution.NotFound, null, []);

        double second = ranked.Count > 1 ? ranked[1].Score : 0;
        if (ranked[0].Score >= CommandInterpreter.ExecuteThreshold && ranked[0].Score - second >= 0.04)
            return new(ContactResolution.Found, ranked[0].App, [ranked[0].App]);

        // The runners-up are what is asked next if the first suggestion is declined, so only ones close to the best are worth asking about.
        return new(ContactResolution.Ambiguous, ranked[0].App,
            ranked.Where(m => m.Score >= CommandInterpreter.ConfirmThreshold && m.Score >= ranked[0].Score - NextGuessWindow).Take(3).Select(m => m.App).ToList());
    }

    /// <summary>A saved contact name as it can be typed into WhatsApp's search box: letters, digits and name punctuation only (emoji and symbols dropped).</summary>
    public static string SearchText(string displayName)
    {
        var kept = new string(displayName.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '\'' or '.' or '_' or '-').ToArray());
        return string.Join(' ', kept.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
    }

    /// <summary>
    /// A reply to "Use contact X?" that is neither yes nor no but names a contact: "Ragul Class", or the whole command said again
    /// ("Send a message to Ragul Class"). It corrects the question, as "no, Ragul Class" does. Null when the reply names nobody.
    /// </summary>
    public static string? NameFromReply(string reply, IReadOnlyList<AppEntry> contacts)
    {
        switch (IntentParser.Parse(reply))
        {
            case WhatsAppComposeIntent c: return c.Contact;
            case WhatsAppCallIntent c: return c.Contact;
            case WhatsAppMessageIntent m: return m.Contact;
            case WhatsAppChatIntent c: return c.Contact;
            case WhatsAppLooseIntent l: return SplitLeading(l.Words, contacts)?.Name;
        }
        // A bare name: short, not a command of another kind, and close to a saved contact.
        var name = reply.Trim().TrimEnd('.', ',', '!', '?', ' ');
        bool shortName = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is >= 1 and <= 4;
        return shortName && CommandParser.Parse(reply) is null && Resolve(name, contacts).Kind != ContactResolution.NotFound ? name : null;
    }

    /// <summary>
    /// "Message Julian Class hi from Daxon" with no "saying": the name is the leading words that best match a saved contact, the rest is the message.
    /// Returns null when no leading words sound like any contact.
    /// </summary>
    public static (string Name, string? Body)? SplitLeading(string words, IReadOnlyList<AppEntry> contacts, int maxNameWords = 5)
    {
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        (int Take, double Score)? best = null;
        for (int k = 1; k <= Math.Min(maxNameWords, parts.Length); k++)
        {
            var ranked = AppMatcher.Rank(string.Join(' ', parts.Take(k)), contacts);
            if (ranked.Count == 0 || ranked[0].Score < CommandInterpreter.ConfirmThreshold) continue;
            // A longer name must beat a shorter one by a margin, so "Julian" does not lose to "Julian Class hi".
            if (best is null || ranked[0].Score > best.Value.Score + 0.02) best = (k, ranked[0].Score);
        }
        if (best is null) return null;
        int take = best.Value.Take;
        // "Rahul Class" can pick the contact "Rahul_chem Class" on "Rahul" alone and leave "Class" as the message. When the next spoken word
        // is a word of the matched contact's own name, it belongs to the name.
        while (take < parts.Length && AppMatcher.Rank(string.Join(' ', parts.Take(take)), contacts) is [var top, ..]
               && TextNormalizer.Normalize(top.App.DisplayName).Split(' ').Contains(TextNormalizer.Normalize(parts[take])))
            take++;
        var name = string.Join(' ', parts.Take(take)).TrimEnd(',', '.', ':', ';');
        var body = string.Join(' ', parts.Skip(take));
        body = MessageText.Clean(body);
        return (name, body.Length == 0 ? null : body);
    }
}
