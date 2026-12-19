using System.Text;
using MoonLeap.Core.Safety;

namespace MoonLeap.Core.Agent;

/// <summary>
/// The screen as a brain reads it: a header line, then one row per element, e.g. <c>#12 button "Send"</c> or
/// <c>#4 edit "Search" value="cats" focused</c>. Password fields never show a value, whatever the snapshot holds, and values or names that
/// look like secrets (card numbers, tokens, codes in OTP fields, anything in a field named password/PIN/CVV/token) show as [hidden].
/// </summary>
public static class TreeText
{
    public static string Render(UiSnapshot s, bool withBounds = false)
    {
        var sb = new StringBuilder(64 + s.Elements.Count * 32);
        sb.Append(Header(s)).Append('\n');
        foreach (var e in s.Elements) sb.Append(Row(e, withBounds)).Append('\n');
        return sb.ToString();
    }

    /// <summary><c>App: chrome · Title: "…"</c></summary>
    public static string Header(UiSnapshot s) => $"App: {s.App} · Title: \"{Quote(s.Title)}\"";

    /// <summary>One element's row, without a trailing newline.</summary>
    public static string Row(UiElement e, bool withBounds = false)
    {
        var sb = new StringBuilder(48);
        sb.Append('#').Append(e.Ref).Append(' ').Append(e.Role);
        if (e.Name.Length > 0) sb.Append(" \"").Append(Quote(SecretRedactor.Text(e.Name))).Append('"');
        var value = SecretRedactor.Value(e.Name + " " + e.AutomationId, e.Value);
        if (e.IsPassword) sb.Append(" password");
        else if (!string.IsNullOrEmpty(value) && e.Value != e.Name) sb.Append(" value=\"").Append(Quote(value)).Append('"');
        if (e.Focused) sb.Append(" focused");
        if (!e.Enabled) sb.Append(" disabled");
        if (e.Layer is { } layer) sb.Append(" (in open ").Append(layer).Append(')');
        if (withBounds) sb.Append(" @").Append(e.X).Append(',').Append(e.Y).Append(' ').Append(e.Width).Append('x').Append(e.Height);
        return sb.ToString();
    }

    /// <summary>A rough token count for budgeting a brain prompt (about four characters per token).</summary>
    public static int EstimateTokens(string text) => string.IsNullOrEmpty(text) ? 0 : (text.Length + 3) / 4;

    private static string Quote(string text) => TreePruner.Clip(text).Replace('"', '\'');
}
