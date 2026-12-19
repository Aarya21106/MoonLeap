using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Rules;

/// <summary>How rule phrases are compared and how a rule is read back to the user.</summary>
public static partial class RuleText
{
    /// <summary>
    /// Lowercase words only: curly quotes and apostrophes dropped ("it's" -> "its"), every other mark a space, um / uh removed.
    /// Commas survive as " , " when <paramref name="keepCommas"/> (the parser splits lists on them).
    /// </summary>
    public static string Clean(string text, bool keepCommas = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length + 8);
        foreach (var raw in text.Normalize(NormalizationForm.FormKC))
        {
            var c = char.ToLowerInvariant(raw);
            if (c is '\'' or '’' or '‘' or '`' or '´') continue;
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(c);
            else if (keepCommas && c is ',' or ';' or '、') sb.Append(" , ");
            else if (char.IsLetterOrDigit(c)) sb.Append(c); // other alphabets (Tamil script) stay as words
            else sb.Append(' ');
        }
        var s = Hesitation().Replace(sb.ToString(), " ");
        return Spaces().Replace(s, " ").Trim();
    }

    /// <summary>A trigger as it is stored: cleaned, without surrounding filler ("its", "the", "now", "please").</summary>
    public static string NormalizeTrigger(string text)
    {
        var words = Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && TriggerEdgeFiller.Contains(words[0])) words.RemoveAt(0);
        while (words.Count > 1 && TriggerEdgeFiller.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    private static readonly HashSet<string> TriggerEdgeFiller = new(StringComparer.Ordinal) { "the", "a", "an", "words", "word", "phrase", "please", "pls", "now", "just" };

    /// <summary>"when you say “anime time” I'll open aniwatch.com in Brave", for the read-back and Settings.</summary>
    public static string Describe(Rule rule) => $"{DescribeTrigger(rule)} I'll {DescribeActions(rule)}";

    public static string DescribeTrigger(Rule rule) => rule.TriggerKind == RuleTriggerKind.DoubleSnap
        ? "when you snap twice"
        : "when you say " + string.Join(" or ", rule.Triggers.Select(t => $"“{t}”"));

    /// <summary>"open aniwatch.com in Brave, then say good morning".</summary>
    public static string DescribeActions(Rule rule)
    {
        var parts = new List<string>();
        int i = 0;
        var actions = rule.Actions;
        while (i < actions.Count)
        {
            var a = actions[i];
            if (a.Kind == RuleActionKind.OpenUrl)
            {
                // Consecutive addresses in the same browser read as one list: "open chatgpt.com, claude.ai and aistudio.google.com in Chrome".
                var group = new List<string>();
                int j = i;
                while (j < actions.Count && actions[j].Kind == RuleActionKind.OpenUrl && actions[j].Browser == a.Browser) group.Add(RuleSites.Short(actions[j++].Value));
                parts.Add($"open {JoinList(group)}" + (a.Browser == RuleBrowser.Default ? "" : $" in {RuleSites.BrowserName(a.Browser)}"));
                i = j;
                continue;
            }
            parts.Add(a.Kind switch
            {
                RuleActionKind.OpenApp => $"open {a.Value}",
                RuleActionKind.Say => $"say “{a.Value}”",
                _ => $"do “{a.Value}”",
            });
            i++;
        }
        return string.Join(", then ", parts);
    }

    public static string JoinList(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };

    [GeneratedRegex(@"\b(?:um+|uh+|erm|hmm+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Hesitation();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
