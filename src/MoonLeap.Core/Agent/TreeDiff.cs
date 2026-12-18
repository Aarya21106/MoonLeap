using System.Text;

namespace MoonLeap.Core.Agent;

/// <summary>
/// What changed between two snapshots of the same window, for the agent's later turns: only the rows that were added (<c>+</c>),
/// removed (<c>-</c>) or changed (<c>~</c>, value, focus or enabled). Elements are matched by <see cref="UiElement.Selector"/>
/// (and their order among equal selectors), never by Ref, which is renumbered every snapshot. Moves alone are not changes.
/// </summary>
public static class TreeDiff
{
    public static string Diff(UiSnapshot before, UiSnapshot after)
    {
        var sb = new StringBuilder();
        if (before.App != after.App || before.Title != after.Title || before.WindowHandle != after.WindowHandle)
            sb.Append(TreeText.Header(after)).Append('\n');

        var old = Keyed(before.Elements);
        var now = Keyed(after.Elements);

        foreach (var (key, e) in now.OrderBy(p => p.Value.Ref).Select(p => (p.Key, p.Value)))
        {
            if (!old.TryGetValue(key, out var was)) { sb.Append("+ ").Append(TreeText.Row(e)).Append('\n'); continue; }
            var changes = Changes(was, e);
            if (changes.Length > 0) sb.Append("~ ").Append(TreeText.Row(e)).Append(" (was ").Append(changes).Append(")\n");
        }
        foreach (var e in old.Where(p => !now.ContainsKey(p.Key)).Select(p => p.Value).OrderBy(e => e.Ref))
            sb.Append("- ").Append(TreeText.Row(e)).Append('\n');

        return sb.Length == 0 ? "(no change)\n" : sb.ToString();
    }

    private static Dictionary<string, UiElement> Keyed(IReadOnlyList<UiElement> elements)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new Dictionary<string, UiElement>(StringComparer.Ordinal);
        foreach (var e in elements.OrderBy(e => e.Ref))
        {
            var basis = string.IsNullOrEmpty(e.Selector) ? $"{e.Role}\"{e.Name}\"" : e.Selector;
            seen.TryGetValue(basis, out var n);
            seen[basis] = n + 1;
            result[n == 0 ? basis : $"{basis}~{n}"] = e;
        }
        return result;
    }

    private static string Changes(UiElement was, UiElement now)
    {
        var parts = new List<string>(3);
        var oldValue = was.IsPassword ? null : was.Value;
        var newValue = now.IsPassword ? null : now.Value;
        if (!string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
            parts.Add(now.IsPassword || was.IsPassword ? "value changed" : $"value=\"{TreePruner.Clip(oldValue).Replace('"', '\'')}\"");
        if (was.Name != now.Name) parts.Add($"\"{TreePruner.Clip(was.Name).Replace('"', '\'')}\"");
        if (was.Focused != now.Focused) parts.Add(was.Focused ? "focused" : "not focused");
        if (was.Enabled != now.Enabled) parts.Add(was.Enabled ? "enabled" : "disabled");
        return string.Join(", ", parts);
    }
}
