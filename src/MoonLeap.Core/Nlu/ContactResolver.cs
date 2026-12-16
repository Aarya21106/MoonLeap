using MoonLeap.Core.Apps;

namespace MoonLeap.Core.Nlu;

public enum ContactResolution { Found, Ambiguous, NotFound }

/// <param name="Contact">Best match (Id holds the phone number); null when NotFound.</param>
public sealed record ContactResult(ContactResolution Kind, AppEntry? Contact, IReadOnlyList<AppEntry> Candidates);

public static class ContactResolver
{
    private const double NextGuessWindow = 0.15;

    /// <param name="prior">Optional preference for people messaged often or lately; only lifts a contact that already resembles what was said.</param>
    public static ContactResult Resolve(string spokenName, IReadOnlyList<AppEntry> contacts, Func<AppEntry, double>? prior = null)
    {
        var ranked = AppMatcher.Rank(spokenName, contacts, prior);
        if (ranked.Count == 0 || ranked[0].Score < CommandInterpreter.ConfirmThreshold)
            return new(ContactResolution.NotFound, null, []);

        double second = ranked.Count > 1 ? ranked[1].Score : 0;
        if (ranked[0].Score >= CommandInterpreter.ExecuteThreshold && ranked[0].Score - second >= 0.04)
            return new(ContactResolution.Found, ranked[0].App, [ranked[0].App]);
        // A phone book where dozens of names end alike scores them all alike, so a clearly best name was still asked about every time.
        // Judged on the part that differs, one name that stands well clear of the rest is used without asking (what is typed is still confirmed before it is sent).
        if (DistinctLead(spokenName, contacts, prior) is { } clear && clear.App.Id == ranked[0].App.Id && clear.App.DisplayName == ranked[0].App.DisplayName)
            return new(ContactResolution.Found, ranked[0].App, [ranked[0].App]);

        // The runners-up are what is asked next if the first suggestion is declined, so only ones close to the best are worth asking about.
        return new(ContactResolution.Ambiguous, ranked[0].App,
            ranked.Where(m => m.Score >= CommandInterpreter.ConfirmThreshold && m.Score >= ranked[0].Score - NextGuessWindow).Take(3).Select(m => m.App).ToList());
    }

    private const double DistinctMinScore = 0.50;
    private const double DistinctMinLead = 0.15;

    /// <summary>
    /// Phone books are full of names that share a last word ("Priyan Class", "Julian Class"; "Sir", "Mam"). That word says nothing about who is meant.
    /// When the spoken name ends in such a word (however it was heard: "glass", "plus"), the contacts that end in it are ranked on the part that differs;
    /// returns the best of them when it clearly stands apart, else null.
    /// </summary>
    private static AppMatch? DistinctLead(string spoken, IReadOnlyList<AppEntry> contacts, Func<AppEntry, double>? prior)
    {
        var words = TextNormalizer.Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return null;
        string? suffix = null; double suffixSound = 0;
        foreach (var g in SharedLastWords(contacts))
        {
            double sound = SoundMatcher.Compare(words[^1], g);
            if (sound > suffixSound) { suffix = g; suffixSound = sound; }
        }
        if (suffix is null || suffixSound < SuffixSound) return null;

        var group = contacts.Where(c => LastWord(c.DisplayName) == suffix).ToList();
        var byDistinctName = group.Select(c => new AppEntry(WithoutLast(c.DisplayName), c.Id,
            [.. c.Aliases.Select(a => LastWord(a) == suffix ? WithoutLast(a) : a)], c.Publisher)).ToList();
        var ranked = AppMatcher.Rank(string.Join(' ', words[..^1]), byDistinctName, prior);
        if (ranked.Count == 0 || ranked[0].Score < DistinctMinScore) return null;
        double next = ranked.Count > 1 ? ranked[1].Score : 0;
        if (ranked[0].Score - next < DistinctMinLead) return null;
        return new AppMatch(group.First(c => c.Id == ranked[0].App.Id && WithoutLast(c.DisplayName) == ranked[0].App.DisplayName), ranked[0].Score);
    }

    private const double SuffixSound = 0.55;

    private static string LastWord(string name) => TextNormalizer.Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
    private static string WithoutLast(string name)
    {
        var w = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return w.Length <= 1 ? name : string.Join(' ', w[..^1]);
    }

    /// <summary>Last words that end several contacts ("class", "sir", "mam"): at least three, and at least 3% of the book.</summary>
    private static IReadOnlyList<string> SharedLastWords(IReadOnlyList<AppEntry> contacts) =>
        contacts.Where(c => TextNormalizer.Normalize(c.DisplayName).Contains(' ')).GroupBy(c => LastWord(c.DisplayName))
            .Where(g => g.Key.Length > 0 && g.Count() >= Math.Max(3, contacts.Count * 3 / 100)).Select(g => g.Key).ToList();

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
    /// For words the parser took whole as a contact name ("Julian Class hi from MoonLeap"): when they are not a contact as spoken but their leading
    /// words are, returns that name and the message that follows. Null when the words are just a name, or when no leading words match a contact.
    /// </summary>
    public static (string Name, string Body)? SplitNameAndMessage(string words, IReadOnlyList<AppEntry> contacts)
    {
        if (contacts.Count == 0 || words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3) return null;
        if (Resolve(words, contacts).Kind == ContactResolution.Found) return null; // the whole thing really is a saved name
        return SplitLeading(words, contacts) is { Body: { Length: > 0 } body } split ? (split.Name, body) : null;
    }

    /// <summary>
    /// "Message Julian Class hi from MoonLeap" with no "saying": the name is the leading words that best match a saved contact, the rest is the message.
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
