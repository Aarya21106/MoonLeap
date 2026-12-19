using System.Text;

namespace MoonLeap.Core.Speech;

/// <summary>
/// Word error rate for comparing speech models: word-level edit distance (substitutions, deletions, insertions) divided by the
/// number of reference words. Both sides are normalised the same way first, so Whisper's capitals and punctuation are not errors.
/// </summary>
public static class WordErrorRate
{
    /// <summary>Lowercase words, punctuation removed, apostrophes dropped inside words ("What's" becomes "whats"), hyphens split.</summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c is '\'' or '’') continue;
            else sb.Append(' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Minimum number of word substitutions, deletions and insertions that turn <paramref name="hypothesis"/> into <paramref name="reference"/>.</summary>
    public static int Errors(IReadOnlyList<string> reference, IReadOnlyList<string> hypothesis)
    {
        var prev = new int[hypothesis.Count + 1];
        var cur = new int[hypothesis.Count + 1];
        for (int j = 0; j <= hypothesis.Count; j++) prev[j] = j;
        for (int i = 1; i <= reference.Count; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= hypothesis.Count; j++)
            {
                int sub = prev[j - 1] + (reference[i - 1] == hypothesis[j - 1] ? 0 : 1);
                cur[j] = Math.Min(sub, Math.Min(prev[j] + 1, cur[j - 1] + 1));
            }
            (prev, cur) = (cur, prev);
        }
        return prev[hypothesis.Count];
    }

    /// <summary>(errors, reference words) for one pair of texts, so a corpus total is the sum of errors over the sum of words.</summary>
    public static (int Errors, int Words) Score(string reference, string hypothesis)
    {
        var r = Words(reference);
        return (Errors(r, Words(hypothesis)), r.Count);
    }

    /// <summary>Word error rate of one pair: 0 is perfect; can exceed 1 when many words are inserted. An empty reference counts any word as an error.</summary>
    public static double Of(string reference, string hypothesis)
    {
        var (errors, words) = Score(reference, hypothesis);
        return words == 0 ? (errors == 0 ? 0 : 1) : (double)errors / words;
    }
}
