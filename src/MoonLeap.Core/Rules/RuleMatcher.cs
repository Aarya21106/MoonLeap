namespace MoonLeap.Core.Rules;

/// <summary>
/// Whether an utterance IS one of a rule's phrases. The whole utterance must be the phrase, once a few filler words around it are
/// dropped ("it's anime time", "anime time please", "hey moon, anime time"), with at most a letter or two misheard in a longer phrase.
/// Never a part of a longer sentence: "is it anime time tomorrow" or "open anime time" do not start the rule.
/// </summary>
public static class RuleMatcher
{
    private static readonly HashSet<string> LeadingFiller = new(StringComparer.Ordinal)
    {
        "hey", "hi", "hay", "ok", "okay", "so", "well", "alright", "yo", "oh", "please", "pls", "moon", "moonleap", "now", "and", "ah", "da", "dei", "bro",
    };

    private static readonly HashSet<string> TrailingFiller = new(StringComparer.Ordinal)
    {
        "now", "please", "pls", "moon", "okay", "ok", "yeah", "guys", "bro", "da", "dei", "thanks",
    };

    /// <summary>Lead-in phrases dropped whole before the filler words ("it's", "it is", "let's go", "time for").</summary>
    private static readonly string[][] LeadingPhrases =
    [
        ["its"], ["it", "is"], ["lets", "go"], ["lets"], ["let", "us"], ["time", "for"], ["its", "time", "for"], ["hey", "moon"], ["ok", "moon"], ["okay", "moon"], ["hi", "moon"],
    ];

    /// <summary>The enabled phrase rule whose phrase the utterance is, or null. An exact match wins over a near one.</summary>
    public static (Rule Rule, string Trigger)? Match(string utterance, IEnumerable<Rule> rules)
    {
        var words = Words(utterance);
        if (words.Count == 0 || words.Count > RuleSafety.MaxTriggerWords + 6) return null;
        (Rule, string, int)? best = null;
        foreach (var rule in rules)
        {
            if (!rule.Enabled || rule.TriggerKind != RuleTriggerKind.Phrase) continue;
            foreach (var trigger in rule.Triggers)
            {
                if (Score(words, trigger) is { } score && (best is null || score < best.Value.Item3)) best = (rule, trigger, score);
            }
        }
        return best is { } b ? (b.Item1, b.Item2) : null;
    }

    /// <summary>The rule a spoken name refers to ("anime time", "the startup tabs", "snap", "double snap"), enabled or not.</summary>
    public static Rule? Find(string name, IEnumerable<Rule> rules)
    {
        var cleaned = RuleText.NormalizeTrigger(name);
        var list = rules.ToList();
        if (cleaned is "snap" or "double snap" or "snap twice" or "snapping" or "finger snap" or "snaps" or "two snaps" or "snap snap")
            return list.FirstOrDefault(r => r.TriggerKind == RuleTriggerKind.DoubleSnap);
        var words = Words(cleaned);
        if (words.Count == 0) return null;
        (Rule, int)? best = null;
        foreach (var rule in list)
        {
            foreach (var trigger in rule.Triggers)
                if (Score(words, trigger, allowFiller: false) is { } score && (best is null || score < best.Value.Item2)) best = (rule, score);
        }
        return best?.Item1;
    }

    /// <summary>0 for the same words, 1 or 2 for a near match (letters misheard), or null.</summary>
    internal static int? Score(IReadOnlyList<string> said, string trigger, bool allowFiller = true)
    {
        var target = trigger.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (target.Length == 0) return null;
        foreach (var candidate in allowFiller ? Trimmings(said) : [said])
        {
            if (candidate.Count == 0) continue;
            var a = string.Join(' ', candidate);
            var b = string.Join(' ', target);
            if (a == b) return 0;
            if (a.Replace(" ", "") == b.Replace(" ", "")) return 0; // "kungfu panda" is "kung fu panda"
            if (candidate.Count != target.Length) continue;
            int budget = b.Length >= 12 ? 2 : b.Length >= 7 ? 1 : 0;
            if (budget == 0) continue;
            // Every word must still start with the same letter: a misheard letter, not a different word.
            bool sameStarts = true;
            for (int i = 0; i < target.Length; i++) if (candidate[i][0] != target[i][0]) { sameStarts = false; break; }
            if (!sameStarts) continue;
            int d = Distance(a, b, budget);
            if (d <= budget) return d;
        }
        return null;
    }

    /// <summary>The utterance as said, then with lead-in and trailing filler dropped step by step (the shortest is tried last).</summary>
    private static IEnumerable<IReadOnlyList<string>> Trimmings(IReadOnlyList<string> said)
    {
        yield return said;
        var words = said.ToList();
        foreach (var phrase in LeadingPhrases)
        {
            if (words.Count > phrase.Length && words.Take(phrase.Length).SequenceEqual(phrase))
            {
                words = words.Skip(phrase.Length).ToList();
                yield return words;
            }
        }
        // Up to three filler words off each end; each step is tried, so a trigger that itself ends in "time" still matches.
        for (int k = 0; k < 3 && words.Count > 1 && TrailingFiller.Contains(words[^1]); k++)
        {
            words = words.Take(words.Count - 1).ToList();
            yield return words;
        }
        var front = words.ToList();
        for (int k = 0; k < 3 && front.Count > 1 && LeadingFiller.Contains(front[0]); k++)
        {
            front = front.Skip(1).ToList();
            yield return front;
        }
    }

    internal static List<string> Words(string text) => RuleText.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>Levenshtein distance, stopping early once past <paramref name="cap"/>.</summary>
    internal static int Distance(string a, string b, int cap)
    {
        if (Math.Abs(a.Length - b.Length) > cap) return cap + 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                rowMin = Math.Min(rowMin, cur[j]);
            }
            if (rowMin > cap) return cap + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
