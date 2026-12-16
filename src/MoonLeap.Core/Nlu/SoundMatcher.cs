using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Compares how two phrases SOUND, not how they are spelled. Each word becomes phonemes (CMU Pronouncing Dictionary, with
/// letter-to-sound rules for names the dictionary lacks), then the sequences are compared with an edit distance in which
/// confusable sounds are cheap to swap (k/g, m/v, short vowels) and weak sounds are cheap to drop, as happens in mumbled speech.
/// "drove", "grove" and "probe" end up close to "chrome", and "chrome" scores far below "code".
/// </summary>
public static class SoundMatcher
{
    // Phoneme alphabet: one character per phoneme, in the order used by the dictionary resource (see cmudict.tsv.gz).
    private static readonly string[] Arpa =
    [
        "AA", "AE", "AH", "AO", "AW", "AY", "B", "CH", "D", "DH", "EH", "ER", "EY", "F", "G", "HH", "IH", "IY", "JH", "K",
        "L", "M", "N", "NG", "OW", "OY", "P", "R", "S", "SH", "T", "TH", "UH", "UW", "V", "W", "Y", "Z", "ZH",
    ];

    private static char C(string arpa) => (char)(0x30 + Array.IndexOf(Arpa, arpa));

    // ---- features ------------------------------------------------------------------------------------------------------

    private enum Manner { Stop, Affricate, Fricative, Nasal, Liquid, Glide }

    private readonly record struct Consonant(Manner Manner, double Place, bool Voiced);
    private readonly record struct Vowel(double Height, double Back, double Round);

    private static readonly Dictionary<char, Consonant> Consonants = new()
    {
        [C("P")] = new(Manner.Stop, 0, false), [C("B")] = new(Manner.Stop, 0, true),
        [C("T")] = new(Manner.Stop, 3, false), [C("D")] = new(Manner.Stop, 3, true),
        [C("K")] = new(Manner.Stop, 5, false), [C("G")] = new(Manner.Stop, 5, true),
        [C("CH")] = new(Manner.Affricate, 4, false), [C("JH")] = new(Manner.Affricate, 4, true),
        [C("F")] = new(Manner.Fricative, 1, false), [C("V")] = new(Manner.Fricative, 1, true),
        [C("TH")] = new(Manner.Fricative, 2, false), [C("DH")] = new(Manner.Fricative, 2, true),
        [C("S")] = new(Manner.Fricative, 3, false), [C("Z")] = new(Manner.Fricative, 3, true),
        [C("SH")] = new(Manner.Fricative, 4, false), [C("ZH")] = new(Manner.Fricative, 4, true),
        [C("HH")] = new(Manner.Fricative, 6, false),
        [C("M")] = new(Manner.Nasal, 0, true), [C("N")] = new(Manner.Nasal, 3, true), [C("NG")] = new(Manner.Nasal, 5, true),
        [C("L")] = new(Manner.Liquid, 3, true), [C("R")] = new(Manner.Liquid, 4, true),
        [C("W")] = new(Manner.Glide, 0, true), [C("Y")] = new(Manner.Glide, 4.5, true),
    };

    private static readonly Dictionary<char, Vowel> Vowels = new()
    {
        [C("IY")] = new(4, 0, 0), [C("IH")] = new(3, 0.5, 0), [C("EY")] = new(3, 0, 0), [C("EH")] = new(2, 0, 0),
        [C("AE")] = new(1, 0, 0), [C("AA")] = new(0, 1.5, 0), [C("AO")] = new(1, 2, 1), [C("AH")] = new(1.5, 1, 0),
        [C("UH")] = new(3, 1.5, 1), [C("UW")] = new(4, 2, 1), [C("OW")] = new(2.5, 2, 1), [C("AW")] = new(1, 1.5, 1),
        [C("AY")] = new(1, 0.5, 0), [C("OY")] = new(2, 1.5, 1), [C("ER")] = new(2, 1, 0),
    };

    private static readonly char R = C("R");

    /// <summary>
    /// Pairs that speakers of Indian English, and anyone speaking quickly, swap without noticing: "v" and "w" ("wall red" for "Valorant"),
    /// and the "th" sounds that become "t" and "d" ("tin" for "thin"). A recogniser trained mostly on other accents lands on the near one.
    /// </summary>
    private static readonly HashSet<(char, char)> Interchangeable =
    [
        (C("V"), C("W")), (C("TH"), C("T")), (C("DH"), C("D")), (C("TH"), C("D")), (C("DH"), C("T")),
    ];

    private static double Substitution(char a, char b)
    {
        if (a == b) return 0;
        bool ca = Consonants.TryGetValue(a, out var x), cb = Consonants.TryGetValue(b, out var y);
        if (ca && cb)
        {
            if (Interchangeable.Contains((a, b)) || Interchangeable.Contains((b, a))) return 0.12;
            double manner = 0.12 * Math.Abs((int)x.Manner - (int)y.Manner);
            double place = Math.Min(0.3, 0.1 * Math.Abs(x.Place - y.Place));
            double voice = x.Voiced == y.Voiced ? 0 : 0.15;
            return Math.Min(0.95, manner + place + voice);
        }
        if (!ca && !cb)
        {
            var p = Vowels[a]; var q = Vowels[b];
            double d = 0.14 * Math.Abs(p.Height - q.Height) + 0.14 * Math.Abs(p.Back - q.Back) + 0.12 * Math.Abs(p.Round - q.Round);
            if (a == C("AH") || b == C("AH")) d *= 0.6; // a reduced vowel is what any vowel turns into when mumbled
            return Math.Min(0.9, d);
        }
        // A vowel against a liquid or glide ("r" and "er", "w" and "oo") is a near miss; against anything else it is a miss.
        var c = ca ? x : y;
        return c.Manner is Manner.Liquid or Manner.Glide ? 0.65 : 1.0;
    }

    /// <summary>Cost of a sound that is missing from one side. Vowels and weak consonants vanish easily; clusters lose a member easily.</summary>
    private static double Skip(string s, int i)
    {
        char c = s[i];
        if (!Consonants.TryGetValue(c, out var k)) return 0.45;
        double cost = k.Manner is Manner.Liquid or Manner.Glide || c == C("HH") ? 0.55 : 0.75;
        bool cluster = (i > 0 && Consonants.ContainsKey(s[i - 1])) || (i + 1 < s.Length && Consonants.ContainsKey(s[i + 1]));
        return cluster ? Math.Min(cost, 0.5) : cost;
    }

    /// <summary>0 to 1: how alike two phoneme strings sound (1 = identical).</summary>
    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return a.Length == b.Length ? 1 : 0;
        var da = new double[a.Length]; var db = new double[b.Length];
        double wa = 0, wb = 0;
        for (int i = 0; i < a.Length; i++) wa += da[i] = Skip(a, i);
        for (int j = 0; j < b.Length; j++) wb += db[j] = Skip(b, j);

        var prev = new double[b.Length + 1];
        var cur = new double[b.Length + 1];
        for (int j = 1; j <= b.Length; j++) prev[j] = prev[j - 1] + db[j - 1];
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = prev[0] + da[i - 1];
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + db[j - 1], prev[j] + da[i - 1]), prev[j - 1] + Substitution(a[i - 1], b[j - 1]));
            (prev, cur) = (cur, prev);
        }
        return Math.Max(0, 1 - prev[b.Length] / Math.Max(wa, wb));
    }

    /// <summary>Sound similarity of two phrases written as ordinary text.</summary>
    public static double Compare(string a, string b) => Similarity(Encode(a), Encode(b));

    // ---- text to phonemes ----------------------------------------------------------------------------------------------

    private static readonly Lazy<Dictionary<string, string>> Dictionary = new(LoadDictionary);
    private static readonly ConcurrentDictionary<string, string> Cache = new();

    private static Dictionary<string, string> LoadDictionary()
    {
        var map = new Dictionary<string, string>(120_000);
        using var resource = typeof(SoundMatcher).Assembly.GetManifestResourceStream("cmudict.tsv.gz");
        if (resource is null) return map; // without the dictionary every word falls back to the spelling rules
        using var reader = new StreamReader(new GZipStream(resource, CompressionMode.Decompress), Encoding.ASCII);
        while (reader.ReadLine() is { } line)
        {
            int tab = line.IndexOf('\t');
            if (tab > 0) map[line[..tab]] = line[(tab + 1)..];
        }
        return map;
    }

    /// <summary>Phonemes for a phrase (already lowercase words, as produced by <see cref="TextNormalizer.Normalize"/>).</summary>
    public static string Encode(string phrase) => Cache.GetOrAdd(phrase, static p =>
    {
        var sb = new StringBuilder();
        foreach (var token in p.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            foreach (var part in SplitDigits(token))
                sb.Append(Word(part));
        return sb.ToString();
    });

    private static readonly string[] DigitWords = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];

    private static IEnumerable<string> SplitDigits(string token)
    {
        int start = 0;
        for (int i = 1; i <= token.Length; i++)
        {
            if (i < token.Length && char.IsDigit(token[i]) == char.IsDigit(token[start])) continue;
            var piece = token[start..i];
            if (char.IsDigit(piece[0])) foreach (var d in piece) yield return DigitWords[d - '0'];
            else yield return piece;
            start = i;
        }
    }

    private static string Word(string word)
    {
        word = new string(word.Where(char.IsAsciiLetter).ToArray());
        if (word.Length == 0) return "";
        return Dictionary.Value.TryGetValue(word, out var known) ? known : LetterToSound(word);
    }

    private static bool IsVowelLetter(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';

    /// <summary>Rough English spelling rules, for app names and other words the dictionary does not know.</summary>
    private static string LetterToSound(string w)
    {
        var sb = new StringBuilder();
        void Add(params string[] ph) { foreach (var p in ph) sb.Append(C(p)); }
        bool At(int i, string s) => string.CompareOrdinal(w, i, s, 0, s.Length) == 0;
        char At1(int i) => i >= 0 && i < w.Length ? w[i] : '\0';

        for (int i = 0; i < w.Length; i++)
        {
            char ch = w[i];
            if (i > 0 && ch == w[i - 1] && !IsVowelLetter(ch)) continue; // doubled consonant

            if (At(i, "tch")) { Add("CH"); i += 2; }
            else if (At(i, "chr")) { Add("K"); i += 1; }
            else if (At(i, "ch")) { Add("CH"); i++; }
            else if (At(i, "sh")) { Add("SH"); i++; }
            else if (At(i, "th")) { Add("TH"); i++; }
            else if (At(i, "ph")) { Add("F"); i++; }
            else if (At(i, "gh")) { if (i + 2 < w.Length && !IsVowelLetter(At1(i + 2)) || i + 2 >= w.Length) { i++; } else { Add("G"); i++; } }
            else if (At(i, "ck")) { Add("K"); i++; }
            else if (At(i, "qu")) { Add("K", "W"); i++; }
            else if (i == 0 && At(i, "kn")) { Add("N"); i++; }
            else if (i == 0 && At(i, "wr")) { Add("R"); i++; }
            else if (At(i, "wh")) { Add("W"); i++; }
            else if (At(i, "ng")) { Add("NG"); i++; }
            else if (At(i, "nk")) { Add("NG", "K"); i++; }
            else if (At(i, "dge")) { Add("JH"); i += 2; }
            else if (ch == 'c') Add(At1(i + 1) is 'e' or 'i' or 'y' ? "S" : "K");
            else if (ch == 'g') Add(At1(i + 1) is 'e' or 'i' or 'y' && w.Length > i + 2 ? "JH" : "G");
            else if (ch == 'x') Add("K", "S");
            else if (ch == 'j') Add("JH");
            else if (ch == 'z') Add("Z");
            else if (ch == 's') Add(IsVowelLetter(At1(i - 1)) && IsVowelLetter(At1(i + 1)) ? "Z" : "S");
            else if (ch == 'h') Add("HH");
            else if (ch == 'y' && i == 0) Add("Y");
            else if (ch == 'y') Add(i == w.Length - 1 ? "IY" : "IH");
            else if (ch is 'b' or 'd' or 'f' or 'k' or 'l' or 'm' or 'n' or 'p' or 'r' or 't' or 'v' or 'w')
            {
                if (ch == 'b' && i == w.Length - 1 && At1(i - 1) == 'm') continue; // "climb"
                Add(ch.ToString().ToUpperInvariant());
            }
            else if (ch == 'e' && i == w.Length - 1 && w.Length > 2 && !IsVowelLetter(At1(i - 1))) { /* silent final e */ }
            else if (IsVowelLetter(ch))
            {
                string pair = i + 1 < w.Length ? w.Substring(i, 2) : "";
                switch (pair)
                {
                    case "ee": case "ea": case "ie": Add("IY"); i++; continue;
                    case "oo": case "ew": case "ue": case "ui": Add("UW"); i++; continue;
                    case "ou": Add("AW"); i++; continue;
                    case "oa": Add("OW"); i++; continue;
                    case "ai": case "ei": case "ay": Add("EY"); i++; continue;
                    case "oi": case "oy": Add("OY"); i++; continue;
                    case "au": case "aw": Add("AO"); i++; continue;
                    case "ow": Add("OW"); i++; continue;
                    case "ar": Add("AA", "R"); i++; continue;
                    case "or": Add("AO", "R"); i++; continue;
                    case "er": case "ir": case "ur": Add("ER"); i++; continue;
                }
                // Vowel, one consonant, final "e": the vowel says its name ("make", "chrome").
                bool magicE = i + 2 == w.Length - 1 && w[^1] == 'e' && !IsVowelLetter(At1(i + 1));
                switch (ch)
                {
                    case 'a': Add(magicE ? "EY" : "AE"); break;
                    case 'e': Add(magicE ? "IY" : "EH"); break;
                    case 'i': Add(magicE ? "AY" : "IH"); break;
                    case 'o': Add(magicE ? "OW" : "AA"); break;
                    default: Add(magicE ? "UW" : "AH"); break;
                }
            }
        }
        return sb.ToString();
    }
}
