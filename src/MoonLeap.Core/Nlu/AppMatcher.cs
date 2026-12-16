using MoonLeap.Core.Apps;

namespace MoonLeap.Core.Nlu;

public sealed record AppMatch(AppEntry App, double Score);

public static class AppMatcher
{
    /// <summary>Ranks apps by how closely they sound and read like the spoken name.</summary>
    /// <param name="prior">Optional usage preference added to apps that already resemble the spoken name (never to unrelated ones).</param>
    public static IReadOnlyList<AppMatch> Rank(string spoken, IEnumerable<AppEntry> apps, Func<AppEntry, double>? prior = null)
    {
        var words = TextNormalizer.Normalize(spoken);
        var query = new Spoken(words.Replace(" ", ""), SoundMatcher.Encode(words));
        if (query.Squashed.Length == 0) return [];
        return apps.Select(a => new AppMatch(a, WithPrior(Score(query, AppAliases.WithAliases(a)), a, prior)))
                   .Where(m => m.Score > 0)
                   .OrderByDescending(m => m.Score)
                   .ToList();
    }

    private static double WithPrior(double score, AppEntry app, Func<AppEntry, double>? prior) =>
        prior is not null && score >= 0.5 ? Math.Min(1.0, score + prior(app)) : score;

    /// <summary>What was heard: the words run together (for exact matches) and as phonemes (for everything else).</summary>
    private readonly record struct Spoken(string Squashed, string Sound);

    private static double Score(Spoken query, AppEntry app)
    {
        double best = 0;
        foreach (var (words, weight, isToken) in Candidates(app))
        {
            double w = weight;
            // A single word of a longer name only counts in proportion to how much of the spoken name it covers:
            // "microsoft store" must not match "Microsoft Edge" just because both start with "Microsoft".
            if (isToken && words.Length < query.Squashed.Length) w *= Math.Sqrt((double)words.Length / query.Squashed.Length);
            best = Math.Max(best, Similarity(query, words) * w);
        }
        return best;
    }

    private static IEnumerable<(string Words, double Weight, bool IsToken)> Candidates(AppEntry app)
    {
        yield return (TextNormalizer.Normalize(app.DisplayName), 1.0, false);
        foreach (var alias in app.Aliases) yield return (TextNormalizer.Normalize(alias), 1.0, false);
        foreach (var token in TextNormalizer.Normalize(app.DisplayName).Split(' '))
            if (token.Length >= 3) yield return (token, 0.95, true); // "chrome" matches "Google Chrome"
    }

    /// <summary>Same name = certain. Otherwise judged mainly by how it sounds; spelling only counts for a little, as a back-up for odd names.</summary>
    private static double Similarity(Spoken spoken, string candidateWords)
    {
        var squashed = candidateWords.Replace(" ", "");
        if (spoken.Squashed == squashed) return 1;
        var heard = spoken.Sound;
        var other = SoundMatcher.Encode(candidateWords);
        double sound = SoundMatcher.Similarity(heard, other);
        // A match on one or two sounds proves little, so it cannot reach "certain".
        int shortest = Math.Min(heard.Length, other.Length);
        if (shortest < 3) sound *= 0.6;
        else if (shortest == 3) sound *= 0.85; // "tab" is not "date": three sounds are thin evidence
        return Math.Max(sound, Phonetics.Blend(spoken.Squashed, squashed) * 0.85);
    }
}
