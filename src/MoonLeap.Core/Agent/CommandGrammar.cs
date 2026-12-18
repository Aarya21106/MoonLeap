using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Agent;

/// <summary>
/// The agent's one-line command language, both ways: <c>click #12</c>, <c>double click #3</c>, <c>right click #3</c>,
/// <c>type #4 "hello"</c> / <c>type "hello"</c>, <c>press ctrl+s</c>, <c>scroll down 3</c> / <c>scroll up #5</c>, <c>wait 500</c>,
/// <c>open notepad</c>, <c>point #7 "Wi-Fi"</c>, <c>say "…"</c>, <c>done "…"</c>, <c>fail "…"</c>.
/// Tolerant of case, extra spaces, missing or curly quotes and a trailing full stop; anything else (an unknown verb, a key that is
/// not on the allowlist, text that is too long) is rejected with null, so a brain's odd line never turns into an action.
/// </summary>
public static partial class CommandGrammar
{
    public const int MaxTextLength = 500;
    public const int MaxLabelLength = 120;
    public const int MaxOpenLength = 200;
    public const int MaxLineLength = 700;
    public const int MaxWaitMs = 10_000;
    public const int MaxScroll = 50;
    public const int MaxRef = 9_999;
    public const int MaxKeysInCombo = 4;

    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?<kind>double\s*-?\s*click|right\s*-?\s*click|click)\s+#?\s*(?<ref>\d{1,4})$", Opt)]
    private static partial Regex Click();

    [GeneratedRegex(@"^type\s+(?:#\s*(?<ref>\d{1,4})\s+)?(?<text>.+)$", Opt | RegexOptions.Singleline)]
    private static partial Regex Type();

    [GeneratedRegex(@"^press\s+(?<keys>.+)$", Opt)]
    private static partial Regex Press();

    [GeneratedRegex(@"^scroll\s+(?<dir>up|down|left|right)(?:\s+#\s*(?<ref>\d{1,4}))?(?:\s+(?<n>\d{1,3}))?(?:\s+#\s*(?<ref2>\d{1,4}))?$", Opt)]
    private static partial Regex Scroll();

    [GeneratedRegex(@"^wait\s+(?<ms>\d{1,6})\s*(?:ms)?$", Opt)]
    private static partial Regex Wait();

    [GeneratedRegex(@"^open\s+(?<target>.+)$", Opt)]
    private static partial Regex Open();

    [GeneratedRegex(@"^point(?:\s+at)?\s+#?\s*(?<ref>\d{1,4})(?:\s+(?<label>.+))?$", Opt)]
    private static partial Regex Point();

    [GeneratedRegex(@"^(?<verb>say|done|fail)(?:\s*[:]?\s+(?<text>.+))?$", Opt | RegexOptions.Singleline)]
    private static partial Regex Words();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*\+\s*|\s+")]
    private static partial Regex KeySplit();

    [GeneratedRegex(@"^(?:[-*>\u2022]\s+|\d{1,2}[.)]\s+)")]
    private static partial Regex Bullet();

    /// <summary>One line in, one command out; null when the line is not exactly one valid command.</summary>
    public static AgentCommand? Parse(string? line)
    {
        if (line is null || line.Length > MaxLineLength) return null;
        var text = line.Trim().Replace('“', '"').Replace('”', '"').Replace('‘', '\'').Replace('’', '\'');
        if (text.Length == 0 || text.Contains('\n') || text.Contains('\r')) return null;
        // Bullets and numbering a brain sometimes puts in front: "- click #3", "1. click #3", "> click #3".
        text = LeadingBullet(text);
        text = Spaces().Replace(text, " ");

        if (Click().Match(TrimStop(text)) is { Success: true } c)
        {
            if (!Ref(c.Groups["ref"].Value, out var r)) return null;
            var kind = Spaces().Replace(c.Groups["kind"].Value.ToLowerInvariant().Replace("-", " "), " ").Replace(" ", "");
            return new ClickCommand(r, Double: kind == "doubleclick", Right: kind == "rightclick");
        }
        if (Type().Match(text) is { Success: true } t)
        {
            int? r = null;
            if (t.Groups["ref"].Success) { if (!Ref(t.Groups["ref"].Value, out var n)) return null; r = n; }
            var raw = t.Groups["text"].Value.Trim();
            // Unquoted text that looks like a target or a key ("type #10", "type {Enter}", "type <enter>") is a small model's mistake,
            // not words to type: refuse it rather than type junk into a document.
            if (raw.Length > 0 && raw[0] is not ('"' or '\u201C' or '\'') && (raw[0] is '#' or '{' or '<' || raw.Contains('{') && raw.Contains('}'))) return null;
            var body = Quoted(raw);
            if (body is null || body.Length == 0 || body.Length > MaxTextLength) return null;
            return new TypeCommand(r, body);
        }
        if (Press().Match(text) is { Success: true } p)
            return NormalizeKeys(StripQuotes(TrimStop(p.Groups["keys"].Value))) is { } keys ? new PressCommand(keys) : null;
        if (Scroll().Match(TrimStop(text)) is { Success: true } s)
        {
            if (s.Groups["ref"].Success && s.Groups["ref2"].Success) return null;
            int? r = null;
            var refText = s.Groups["ref"].Success ? s.Groups["ref"].Value : s.Groups["ref2"].Success ? s.Groups["ref2"].Value : null;
            if (refText is not null) { if (!Ref(refText, out var n)) return null; r = n; }
            int amount = 3;
            if (s.Groups["n"].Success && (!int.TryParse(s.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out amount) || amount < 1 || amount > MaxScroll)) return null;
            return new ScrollCommand(s.Groups["dir"].Value.ToLowerInvariant(), amount, r);
        }
        if (Wait().Match(TrimStop(text)) is { Success: true } w)
            return int.TryParse(w.Groups["ms"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms is >= 0 and <= MaxWaitMs ? new WaitCommand(ms) : null;
        if (Point().Match(text) is { Success: true } pt)
        {
            if (!Ref(pt.Groups["ref"].Value, out var r)) return null;
            var label = pt.Groups["label"].Success ? Quoted(pt.Groups["label"].Value) : "";
            if (label is null || label.Length > MaxLabelLength) return null;
            return new PointCommand(r, label);
        }
        if (Open().Match(text) is { Success: true } o)
        {
            var target = StripQuotes(TrimStop(o.Groups["target"].Value)).Trim();
            if (target.Length == 0 || target.Length > MaxOpenLength || target.Any(char.IsControl)) return null;
            return new OpenCommand(target);
        }
        if (Words().Match(text) is { Success: true } x)
        {
            var verb = x.Groups["verb"].Value.ToLowerInvariant();
            var body = x.Groups["text"].Success ? Quoted(x.Groups["text"].Value) : "";
            if (body is null || body.Length > MaxTextLength) return null;
            if (verb == "say" && body.Length == 0) return null;
            return verb switch { "say" => new SayCommand(body), "done" => new DoneCommand(body), _ => new FailCommand(body) };
        }
        return null;
    }

    /// <summary>The canonical line for a command; <see cref="Parse"/> reads it back to the same command.</summary>
    public static string Format(AgentCommand command) => command switch
    {
        ClickCommand { Double: true } c => $"double click #{c.Ref}",
        ClickCommand { Right: true } c => $"right click #{c.Ref}",
        ClickCommand c => $"click #{c.Ref}",
        TypeCommand { Ref: { } r } t => $"type #{r} {Quote(t.Text)}",
        TypeCommand t => $"type {Quote(t.Text)}",
        PressCommand p => $"press {p.Keys}",
        ScrollCommand { Ref: { } r } s => $"scroll {s.Direction} {s.Amount} #{r}",
        ScrollCommand s => $"scroll {s.Direction} {s.Amount}",
        WaitCommand w => $"wait {w.Milliseconds}",
        OpenCommand o => $"open {o.Target}",
        PointCommand p => p.Label.Length == 0 ? $"point #{p.Ref}" : $"point #{p.Ref} {Quote(p.Label)}",
        SayCommand s => $"say {Quote(s.Text)}",
        DoneCommand d => d.Summary.Length == 0 ? "done" : $"done {Quote(d.Summary)}",
        FailCommand f => f.Reason.Length == 0 ? "fail" : $"fail {Quote(f.Reason)}",
        _ => throw new ArgumentException("Unknown command", nameof(command)),
    };

    // ---- keys ----

    /// <summary>Canonical key names (what <see cref="PressCommand.Keys"/> holds), and the spoken or written forms that mean them.</summary>
    private static readonly Dictionary<string, string> KeyAliases = BuildAliases();

    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal) { "ctrl", "shift", "alt", "win" };

    private static Dictionary<string, string> BuildAliases()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string canonical, params string[] aliases) { d[canonical] = canonical; foreach (var a in aliases) d[a] = canonical; }
        Add("ctrl", "control", "ctl", "ctrl.");
        Add("shift");
        Add("alt", "option", "menu");
        Add("win", "windows", "window", "super", "meta", "lwin", "rwin", "start");
        Add("enter", "return");
        Add("esc", "escape");
        Add("tab");
        Add("space", "spacebar", "space bar");
        Add("backspace", "back space", "bksp");
        Add("delete", "del");
        Add("insert", "ins");
        Add("home");
        Add("end");
        Add("pageup", "page up", "pgup");
        Add("pagedown", "page down", "pgdn");
        Add("up", "uparrow", "up arrow", "arrow up", "arrowup");
        Add("down", "downarrow", "down arrow", "arrow down", "arrowdown");
        Add("left", "leftarrow", "left arrow", "arrow left", "arrowleft");
        Add("right", "rightarrow", "right arrow", "arrow right", "arrowright");
        Add("plus", "=", "equals", "equal");
        Add("minus", "-", "dash", "hyphen");
        Add("comma", ",");
        Add("period", ".", "dot", "full stop");
        Add("slash", "/", "forward slash");
        Add("backslash", "\\", "back slash");
        Add("semicolon", ";");
        Add("quote", "'", "apostrophe");
        Add("backtick", "`", "grave");
        Add("bracketleft", "[", "open bracket", "left bracket");
        Add("bracketright", "]", "close bracket", "right bracket");
        Add("capslock", "caps lock", "caps");
        Add("apps", "context menu", "application");
        Add("printscreen", "print screen", "prtsc");
        for (char ch = 'a'; ch <= 'z'; ch++) Add(ch.ToString());
        for (char ch = '0'; ch <= '9'; ch++) Add(ch.ToString());
        for (int f = 1; f <= 24; f++) Add("f" + f.ToString(CultureInfo.InvariantCulture));
        return d;
    }

    /// <summary>The canonical key names, for whoever turns them into key presses.</summary>
    public static IReadOnlyCollection<string> KeyNames { get; } = BuildAliases().Values.Distinct().ToArray();

    /// <summary>
    /// "Ctrl + Shift + T", "control shift t", "page down", "ESCAPE" → "ctrl+shift+t", "pagedown", "esc". Modifiers come first in a fixed
    /// order (ctrl, shift, alt, win), and there is exactly one non-modifier key unless the combo is only modifiers. Null when any part is
    /// not an allowlisted key.
    /// </summary>
    public static string? NormalizeKeys(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys) || keys.Length > 60) return null;
        var text = keys.Trim().ToLowerInvariant();
        // Two-word names first, so "page down" is one key and not "page" + "down".
        foreach (var two in KeyAliases.Keys.Where(k => k.Contains(' ')).OrderByDescending(k => k.Length))
            text = text.Replace(two, two.Replace(" ", "_"), StringComparison.Ordinal);
        var parts = KeySplit().Split(text).Where(p => p.Length > 0).Select(p => p.Replace("_", " ")).ToList();
        // "press control and t", "ctrl plus s": "and" joins, "plus" joins when it sits between two keys.
        var cleaned = new List<string>();
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part == "and" && i > 0 && i < parts.Count - 1) continue;
            if (part == "plus" && i > 0 && i < parts.Count - 1) continue;
            if (part == "key" || part == "the" || part == "button") continue;
            cleaned.Add(part);
        }
        if (cleaned.Count == 0 || cleaned.Count > MaxKeysInCombo) return null;
        var mods = new List<string>();
        string? main = null;
        foreach (var part in cleaned)
        {
            if (!KeyAliases.TryGetValue(part, out var canonical)) return null;
            if (Modifiers.Contains(canonical)) { if (!mods.Contains(canonical)) mods.Add(canonical); }
            else if (main is null) main = canonical;
            else return null; // two ordinary keys at once ("a+b") is not a shortcut
        }
        var ordered = new[] { "ctrl", "shift", "alt", "win" }.Where(mods.Contains).ToList();
        if (main is not null) ordered.Add(main);
        return ordered.Count == 0 ? null : string.Join('+', ordered);
    }

    // ---- helpers ----

    private static bool Ref(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 1 and <= MaxRef;

    private static string LeadingBullet(string text)
    {
        var m = Bullet().Match(text);
        return m.Success ? text[m.Length..].TrimStart() : text;
    }

    private static string TrimStop(string text) => text.TrimEnd().TrimEnd('.', ';').TrimEnd();

    private static string StripQuotes(string text)
    {
        var t = text.Trim();
        return t.Length >= 2 && (t[0] == '"' && t[^1] == '"' || t[0] == '\'' && t[^1] == '\'') ? t[1..^1] : t;
    }

    /// <summary>The text of a quoted argument ("hello" or hello), with \" and \\ read; null when the quotes do not pair up.</summary>
    private static string? Quoted(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return "";
        if (t[0] != '"')
        {
            // Unquoted: everything to the end of the line, without a closing full stop.
            if (t.Contains('"')) return null;
            return TrimStop(t);
        }
        var sb = new StringBuilder();
        int i = 1;
        for (; i < t.Length; i++)
        {
            char ch = t[i];
            if (ch == '\\' && i + 1 < t.Length && t[i + 1] is '"' or '\\') { sb.Append(t[++i]); continue; }
            if (ch == '"') break;
            sb.Append(ch);
        }
        if (i >= t.Length) return null; // no closing quote
        var after = t[(i + 1)..].Trim();
        if (after.Length > 0 && after != ".") return null;
        if (sb.ToString().Any(c => char.IsControl(c) && c != '\t')) return null;
        return sb.ToString();
    }

    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
