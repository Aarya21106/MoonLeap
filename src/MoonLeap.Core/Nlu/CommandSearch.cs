namespace MoonLeap.Core.Nlu;

/// <summary>
/// Forgiving search over the <see cref="CommandCatalog"/>. Understands a plain word ("wifi"), a command ("open task manager"),
/// a problem ("blurry text", "uninstall"), a typo ("bluetoth") and a mishearing ("device manger"), and ranks title and spoken names above descriptions.
/// </summary>
public sealed class CommandSearchIndex
{
    private const double TitleWeight = 3, AliasWeight = 2.6, KeywordWeight = 2, GroupWeight = 1, TextWeight = 0.8;

    // Said while asking, never part of a name.
    private static readonly HashSet<string> Filler =
    [
        "open", "close", "show", "launch", "start", "go", "take", "me", "to", "the", "a", "an", "my", "i", "want", "need", "how", "do", "can", "you", "please",
        "what", "is", "for", "of", "on", "off", "turn", "change", "set", "and", "in", "with", "moon", "moonleap", "hey", "find", "where", "up", "it", "this", "that", "view", "check",
    ];

    // So generic that they should not decide a result on their own.
    private static readonly HashSet<string> Weak = ["settings", "setting", "page", "window", "panel", "options", "option", "manager", "tool", "control"];

    private static readonly Dictionary<string, string[]> Synonyms = new()
    {
        ["wi-fi"] = ["wifi"], ["wireless"] = ["wifi"], ["internet"] = ["network", "wifi"], ["audio"] = ["sound"], ["speakers"] = ["sound"], ["mic"] = ["microphone"],
        ["monitor"] = ["display"], ["screen"] = ["display"], ["brightness"] = ["display"], ["uninstall"] = ["programs", "installed"], ["remove"] = ["uninstall"],
        ["antivirus"] = ["security", "defender"], ["virus"] = ["security", "defender"], ["password"] = ["credential", "sign"], ["passwords"] = ["credential"],
        ["crash"] = ["reliability", "event"], ["crashes"] = ["reliability"], ["slow"] = ["performance", "startup"], ["lag"] = ["performance"],
        ["restore"] = ["system", "recovery"], ["backup"] = ["restore"], ["bg"] = ["background"], ["wallpaper"] = ["personalization"],
        ["theme"] = ["personalization"], ["driver"] = ["device"], ["drivers"] = ["device"], ["gpu"] = ["graphics"], ["printer"] = ["printers"], ["vpn"] = ["network"],
        ["texting"] = ["message"], ["message"] = ["whatsapp"], ["browse"] = ["search", "chrome"], ["google"] = ["search", "chrome"],
        ["quit"] = ["close"], ["exit"] = ["close"], ["kill"] = ["force"], ["program"] = ["app"], ["application"] = ["app"], ["apps"] = ["app"],
    };

    private sealed record Field(double Weight, string[] Tokens);

    private sealed class Doc
    {
        public required CatalogEntry Entry;
        public required Field[] Fields;
        public required string[] Phrases; // squashed titles and aliases
    }

    private readonly Doc[] _docs;
    private readonly IReadOnlyList<CatalogEntry> _entries;

    public CommandSearchIndex(IReadOnlyList<CatalogEntry> entries)
    {
        _entries = entries;
        _docs = entries.Select(e => new Doc
        {
            Entry = e,
            Fields =
            [
                new(TitleWeight, Tokens(e.Title)),
                new(AliasWeight, e.Aliases.SelectMany(Tokens).Distinct().ToArray()),
                new(KeywordWeight, e.Keywords.SelectMany(Tokens).Distinct().ToArray()),
                new(GroupWeight, Tokens(e.Group)),
                new(TextWeight, Tokens(e.Description).Where(w => w.Length > 2).Distinct().ToArray()),
            ],
            Phrases = e.Aliases.Append(e.Title).Select(TextNormalizer.Squash).Where(p => p.Length > 0).Distinct().ToArray(),
        }).ToArray();
    }

    /// <summary>Entries that match, best first. An empty query returns everything in catalog order.</summary>
    public IReadOnlyList<CatalogEntry> Search(string query, string? group = null)
    {
        var pool = _docs.Where(d => group is null || d.Entry.Group == group);
        var words = Tokens(query);
        var tokens = words.Where(w => !Filler.Contains(w)).ToArray();
        if (tokens.Length == 0)
            return words.Length == 0 ? pool.Select(d => d.Entry).ToList() : []; // only filler ("open"): nothing specific was asked

        var strong = tokens.Count(t => !Weak.Contains(t));
        var phrase = string.Concat(tokens);
        var scored = new List<(CatalogEntry Entry, double Score)>();
        foreach (var doc in pool)
        {
            double total = 0, weightSum = 0;
            int matched = 0, strongMatched = 0;
            foreach (var token in tokens)
            {
                bool weak = Weak.Contains(token);
                double weight = weak ? 0.3 : 1;
                double best = BestFor(doc, token);
                if (best <= 0 && Synonyms.TryGetValue(token, out var alts))
                    foreach (var alt in alts) best = Math.Max(best, BestFor(doc, alt) * 0.85);
                total += best * weight;
                weightSum += weight;
                if (best > 0) { matched++; if (!weak) strongMatched++; }
            }
            if (matched == 0) continue;
            if (strong > 0 ? strongMatched * 2 < strong : matched * 2 < tokens.Length) continue;

            double score = total / weightSum;
            foreach (var p in doc.Phrases)
            {
                if (p == phrase) { score += 1.0; break; }
                if (phrase.Length >= 3 && p.StartsWith(phrase, StringComparison.Ordinal)) score += 0.35;
                else if (phrase.Length >= 4 && p.Contains(phrase, StringComparison.Ordinal)) score += 0.15;
            }
            if (score >= 0.2) scored.Add((doc.Entry, score));
        }
        return scored.OrderByDescending(s => s.Score).ThenBy(s => s.Entry.Title, StringComparer.OrdinalIgnoreCase).Select(s => s.Entry).ToList();
    }

    /// <summary>The strongest field match of one query word, 0 to 1.</summary>
    private static double BestFor(Doc doc, string token)
    {
        double best = 0;
        foreach (var field in doc.Fields)
        {
            double top = 0;
            foreach (var ft in field.Tokens)
            {
                double m = Match(token, ft);
                if (m > top) top = m;
                if (top >= 1) break;
            }
            best = Math.Max(best, top * field.Weight / TitleWeight);
        }
        return best;
    }

    /// <summary>How well a typed word matches a word of the catalog: exact, prefix, contained, a typo away, or a mishearing away.</summary>
    internal static double Match(string q, string f)
    {
        if (q == f) return 1;
        if (q.Length >= 2 && f.StartsWith(q, StringComparison.Ordinal)) return 0.85;
        if (f.Length >= 4 && q.StartsWith(f, StringComparison.Ordinal) && q.Length - f.Length <= 3) return 0.8; // plural, "-ing"
        if (q.Length >= 3 && f.Contains(q, StringComparison.Ordinal)) return 0.5;
        if (q.Length >= 4 && f.Length >= 4 && Math.Abs(q.Length - f.Length) <= 2 && Distance(q, f) <= (q.Length >= 8 ? 2 : 1)) return 0.65;
        if (q.Length >= 5 && f.Length >= 5 && SoundMatcher.Compare(q, f) >= 0.9) return 0.55;
        return 0;
    }

    /// <summary>Edit distance where swapping two neighbours counts as one edit ("devcie").</summary>
    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    private static string[] Tokens(string text) =>
        TextNormalizer.Normalize(text).Replace("wi fi", "wifi").Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
}
