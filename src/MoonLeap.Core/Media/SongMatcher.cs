namespace MoonLeap.Core.Media;

/// <summary>
/// Rates a player's "Play &lt;title&gt;" button against what the user asked for ("Believer", "Shape of You by Ed Sheeran"), so the
/// right search result is started and never a playlist or a different song.
/// </summary>
public static class SongMatcher
{
    private const string Prefix = "Play ";

    /// <summary>Scores at or above this are pressed without asking; anything lower only leaves the search open.</summary>
    public const int AutoPlay = 70;

    /// <summary>
    /// 0: not a candidate. Only "Play …" buttons count. 100: the exact title. 81–90: contains every word asked for (fewer extra words
    /// first). 71–79: the whole title is inside the request and covers at least half of it ("Shape of You" for "Shape of You by Ed
    /// Sheeran"); more covered words win, so "Lose Yourself" beats "Yourself". Below <see cref="AutoPlay"/>: most words only.
    /// </summary>
    public static int Score(string buttonName, IReadOnlyList<string> queryWords)
    {
        if (!buttonName.StartsWith(Prefix, StringComparison.Ordinal) || queryWords.Count == 0) return 0;
        var titleWords = Words(buttonName[Prefix.Length..]);
        if (titleWords.Count == 0) return 0;
        if (titleWords.SequenceEqual(queryWords)) return 100;
        int hits = queryWords.Count(titleWords.Contains);
        if (hits == queryWords.Count) return 90 - Math.Min(9, titleWords.Count - hits);
        if (titleWords.All(queryWords.Contains) && hits * 2 >= queryWords.Count) return AutoPlay + Math.Min(9, hits);
        return hits * 2 >= queryWords.Count + 1 ? 20 + Math.Min(9, hits) : 0;
    }

    /// <summary>The title in a "Play …" button name.</summary>
    public static string TitleOf(string buttonName) => buttonName.StartsWith(Prefix, StringComparison.Ordinal) ? buttonName[Prefix.Length..] : buttonName;

    /// <summary>Lower-case words, without punctuation and without words that never decide a match ("by", "the", "song", "feat").</summary>
    public static List<string> Words(string text) =>
        [.. text.ToLowerInvariant().Split([' ', ',', '.', '-', '(', ')', '\'', '’', '"', '&', '/', '!', '?'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("by" or "the" or "song" or "feat" or "ft" or "a"))];
}
