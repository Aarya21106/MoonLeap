using System.Text;

namespace MoonLeap.Core.Nlu;

public static class Phonetics
{
    /// <summary>Consonant skeleton: "claude" and "cloud" both give "kld"; "chrome" gives "krm".</summary>
    public static string Skeleton(string squashed)
    {
        var s = squashed.ToLowerInvariant();
        s = s.Replace("ph", "f").Replace("ck", "k").Replace("chr", "kr").Replace("ch", "x").Replace("sh", "x")
             .Replace("kn", "n").Replace("wr", "r").Replace("gh", "g").Replace("qu", "k");
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            char mapped = c switch
            {
                'c' => next is 'e' or 'i' or 'y' ? 's' : 'k',
                'q' => 'k',
                'z' => 's',
                'w' => 'v',
                'x' => 'x',
                _ => c,
            };
            bool vowel = mapped is 'a' or 'e' or 'i' or 'o' or 'u' or 'y' or 'h';
            if (vowel && sb.Length > 0) continue;       // keep only a leading vowel
            if (vowel && mapped is 'h') continue;
            if (sb.Length > 0 && sb[^1] == mapped) continue; // collapse repeats
            sb.Append(mapped);
        }
        return sb.ToString();
    }

    public static double JaroWinkler(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return a.Length == b.Length ? 1 : 0;
        if (a == b) return 1;
        int window = Math.Max(Math.Max(a.Length, b.Length) / 2 - 1, 0);
        var aMatch = new bool[a.Length];
        var bMatch = new bool[b.Length];
        int matches = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int lo = Math.Max(0, i - window), hi = Math.Min(b.Length - 1, i + window);
            for (int j = lo; j <= hi; j++)
            {
                if (bMatch[j] || a[i] != b[j]) continue;
                aMatch[i] = bMatch[j] = true;
                matches++;
                break;
            }
        }
        if (matches == 0) return 0;
        int transpositions = 0, k = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (!aMatch[i]) continue;
            while (!bMatch[k]) k++;
            if (a[i] != b[k]) transpositions++;
            k++;
        }
        double m = matches;
        double jaro = (m / a.Length + m / b.Length + (m - transpositions / 2.0) / m) / 3;
        int prefix = 0;
        while (prefix < Math.Min(4, Math.Min(a.Length, b.Length)) && a[prefix] == b[prefix]) prefix++;
        return jaro + prefix * 0.1 * (1 - jaro);
    }

    /// <summary>1 minus normalised edit distance (1 = identical, 0 = nothing in common).</summary>
    public static double EditSimilarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return 1.0 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }

    /// <summary>Average of prefix-friendly Jaro-Winkler and strict edit similarity; unrelated short words score low.</summary>
    public static double Blend(string a, string b) => (JaroWinkler(a, b) + EditSimilarity(a, b)) / 2;
}
