using System.Globalization;
using System.Text;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Speech;

/// <summary>
/// Turns app and contact names into hotword lines for the recogniser. Sherpa encodes the plain words itself,
/// using a piece-score file built from the model's vocabulary (see <see cref="WriteBpeVocab"/>).
/// </summary>
public static class HotwordBuilder
{
    // Words too common in app names to be worth boosting on their own.
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "google", "visual", "studio", "desktop", "client", "manager", "center", "setup", "settings",
        "documentation", "uninstall", "update", "updater", "launcher", "service", "services", "help", "tools", "tool", "viewer", "editor",
        "console", "command", "prompt", "app", "apps", "classic", "preview", "beta", "installer",
    };

    // A boosted name that sounds like a command word steals that word: with "Claude" boosted, "Close display settings" came out as
    // "Claude display settings" in 15 of 94 recordings. Such names are left to the normal decoder.
    private static readonly string[] CommandWords = ["open", "close", "quit", "exit", "start", "stop", "launch", "search"];
    private const double CommandSoundLimit = 0.72;

    /// <summary>True if the word is easily confused with a command word (see <see cref="CommandWords"/>).</summary>
    public static bool SoundsLikeCommandWord(string word)
    {
        var heard = TextNormalizer.Normalize(word);
        return heard.Length > 0 && CommandWords.Any(v => SoundMatcher.Compare(heard, v) >= CommandSoundLimit);
    }

    private static string Clean(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s.Trim())
            sb.Append(char.IsLetterOrDigit(c) || c is '\'' ? c : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>As written, all lower case, and first letter capitalised ("WhatsApp", "whatsapp", "Whatsapp").</summary>
    private static IEnumerable<string> Variants(string phrase)
    {
        var lower = phrase.ToLowerInvariant();
        var capitalised = string.Join(' ', lower.Split(' ').Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        return new[] { phrase, lower, capitalised }.Distinct(StringComparer.Ordinal);
    }

    /// <summary>Hotwords as plain text, one phrase per line with its boost ("Claude :2.0"), in a few spelling variants.</summary>
    public static IReadOnlyList<string> PlainLines(IEnumerable<string> phrases, float score, int maxLines = 600)
    {
        var scoreText = " :" + score.ToString("0.0#", CultureInfo.InvariantCulture);
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string phrase)
        {
            foreach (var variant in Variants(phrase))
                if (seen.Add(variant) && lines.Count < maxLines) lines.Add(variant + scoreText);
        }

        foreach (var raw in phrases)
        {
            var phrase = Clean(raw);
            if (phrase.Length < 3) continue;
            var words = phrase.Split(' ');
            if (!SoundsLikeCommandWord(words[0])) Add(phrase); // the first word is where a command verb would be heard
            if (words.Length > 1)
                foreach (var word in words.Where(w => w.Length >= 5 && !CommonWords.Contains(w) && !SoundsLikeCommandWord(w))) Add(word);
        }
        return lines;
    }

    public static void WritePlainHotwords(IEnumerable<string> phrases, string path, float score) =>
        File.WriteAllLines(path, PlainLines(phrases, score));

    /// <summary>Writes a "piece score" file from the model's vocabulary (earlier ids rank higher) for sherpa's own piece encoder.</summary>
    public static void WriteBpeVocab(string tokensPath, string path)
    {
        var lines = File.ReadLines(tokensPath).Select(l => l.Contains(' ') ? l[..l.LastIndexOf(' ')] : l).Where(t => t.Length > 0);
        File.WriteAllLines(path, lines.Select((piece, i) => piece + "\t" + (-i).ToString(CultureInfo.InvariantCulture)));
    }
}
