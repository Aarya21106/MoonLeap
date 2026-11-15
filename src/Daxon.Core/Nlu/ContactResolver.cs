using Daxon.Core.Apps;

namespace Daxon.Core.Nlu;

public enum ContactResolution { Found, Ambiguous, NotFound }

/// <param name="Contact">Best match (Id holds the phone number); null when NotFound.</param>
public sealed record ContactResult(ContactResolution Kind, AppEntry? Contact, IReadOnlyList<AppEntry> Candidates);

public static class ContactResolver
{
    public static ContactResult Resolve(string spokenName, IReadOnlyList<AppEntry> contacts)
    {
        var ranked = AppMatcher.Rank(spokenName, contacts);
        if (ranked.Count == 0 || ranked[0].Score < CommandInterpreter.ConfirmThreshold)
            return new(ContactResolution.NotFound, null, []);

        double second = ranked.Count > 1 ? ranked[1].Score : 0;
        if (ranked[0].Score >= CommandInterpreter.ExecuteThreshold && ranked[0].Score - second >= 0.04)
            return new(ContactResolution.Found, ranked[0].App, [ranked[0].App]);

        return new(ContactResolution.Ambiguous, ranked[0].App,
            ranked.Where(m => m.Score >= CommandInterpreter.ConfirmThreshold).Take(3).Select(m => m.App).ToList());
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
        var name = string.Join(' ', parts.Take(best.Value.Take)).TrimEnd(',', '.', ':', ';');
        var body = string.Join(' ', parts.Skip(best.Value.Take));
        body = MessageText.Clean(body);
        return (name, body.Length == 0 ? null : body);
    }
}
