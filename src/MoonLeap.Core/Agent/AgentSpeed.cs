using System.Globalization;
using System.Text;

namespace MoonLeap.Core.Agent;

/// <summary>
/// Buffers streamed text pieces and gives back complete lines as soon as their newline arrives. A piece that repeats the
/// one before it at the same offset (a resent chunk) is dropped. <see cref="Consumed"/> is the text up to the last line handed out.
/// </summary>
public sealed class LineAssembler
{
    readonly StringBuilder all = new();
    int lineStart, lastPieceAt = -1;
    string? lastPiece;

    public IReadOnlyList<string> Push(string? piece)
    {
        if (string.IsNullOrEmpty(piece)) return [];
        if (piece == lastPiece && lastPieceAt >= 0 && all.Length - piece.Length == lastPieceAt
            && all.ToString(lastPieceAt, piece.Length) == piece && piece.Length > 1) return []; // resent chunk
        lastPieceAt = all.Length;
        lastPiece = piece;
        all.Append(piece);
        var lines = new List<string>();
        for (int i = lineStart; i < all.Length; i++)
        {
            if (all[i] != '\n') continue;
            lines.Add(all.ToString(lineStart, i - lineStart).TrimEnd('\r'));
            lineStart = i + 1;
        }
        return lines;
    }

    /// <summary>The last line, which had no newline, at the end of the stream.</summary>
    public string? Flush()
    {
        if (lineStart >= all.Length) return null;
        var tail = all.ToString(lineStart, all.Length - lineStart);
        lineStart = all.Length;
        return tail;
    }

    /// <summary>The text through the last complete line handed out.</summary>
    public string Consumed => all.ToString(0, lineStart);
}

/// <summary>How the screen changed after one action.</summary>
public enum ScreenChange { Unknown, NoChange, Changed, BigChange, NewWindow }

/// <summary>One outcome line per action, from <see cref="TreeDiff"/>.</summary>
public static class ActionOutcome
{
    public static ScreenChange Classify(UiSnapshot before, UiSnapshot after)
    {
        if (before.WindowHandle != after.WindowHandle || before.App != after.App || before.Title != after.Title) return ScreenChange.NewWindow;
        var diff = TreeDiff.Diff(before, after);
        if (diff == "(no change)\n") return ScreenChange.NoChange;
        int rows = diff.Count(c => c == '\n');
        return rows > Math.Max(10, before.Elements.Count / 2) ? ScreenChange.BigChange : ScreenChange.Changed;
    }

    public static string Line(ScreenChange change) => change switch
    {
        ScreenChange.NoChange => "no visible change",
        ScreenChange.Changed => "screen changed",
        ScreenChange.BigChange => "screen changed a lot",
        ScreenChange.NewWindow => "a new window or page opened",
        _ => "",
    };

    /// <summary>Later #refs of the same reply cannot be trusted after this: end the batch (and cancel the stream).</summary>
    public static bool EndsBatch(ScreenChange change) => change is ScreenChange.BigChange or ScreenChange.NewWindow;
}

/// <summary>
/// The user wins: a real mouse move over <see cref="ThresholdPx"/>, a click, a wheel turn or a key press while armed means the user
/// took over. MoonLeap's own input carries <see cref="InputTag"/> in dwExtraInfo and only moves the baseline. Pure; thread-safe.
/// </summary>
public sealed class TakeoverDetector(int thresholdPx = 40)
{
    /// <summary>The dwExtraInfo marker on every SendInput record MoonLeap makes ("MOON").</summary>
    public const uint InputTag = 0x4D4F4F4E;

    public static bool IsOurs(nuint extraInfo) => extraInfo == InputTag;

    public int ThresholdPx { get; } = thresholdPx;
    readonly Lock gate = new();
    readonly HashSet<uint> held = [];
    bool armed, suspended, hasBase;
    int baseX, baseY;

    public void Arm() { lock (gate) { armed = true; hasBase = false; held.Clear(); } }
    public void Disarm() { lock (gate) armed = false; }
    /// <summary>While a confirmation question is open the user's answer is not a takeover.</summary>
    public void Suspend(bool on) { lock (gate) { suspended = on; hasBase = false; } }

    public bool OnMouseMove(int x, int y, nuint extraInfo)
    {
        lock (gate)
        {
            if (IsOurs(extraInfo) || !hasBase || !armed || suspended) { baseX = x; baseY = y; hasBase = true; return false; }
            long dx = x - baseX, dy = y - baseY;
            return dx * dx + dy * dy > (long)ThresholdPx * ThresholdPx;
        }
    }

    public bool OnMouseButton(nuint extraInfo) { lock (gate) return armed && !suspended && !IsOurs(extraInfo); }

    public bool OnKey(uint vk, bool down, nuint extraInfo)
    {
        lock (gate)
        {
            if (!down) { held.Remove(vk); return false; }
            if (IsOurs(extraInfo) || !held.Add(vk)) return false; // ours, or auto-repeat
            if (vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C or 0x1B or 0xE8) return false; // modifiers, Esc (Esc twice), mask key
            return armed && !suspended;
        }
    }
}

/// <summary>
/// A shorter table for small local models: keeps focused, dialog/menu/popup, typing targets and the first interactive items at the top,
/// then the elements whose names share words with the goal. Refs are unchanged, so the actor still finds every element.
/// </summary>
public static class TableFilter
{
    static readonly HashSet<string> Stop = new(StringComparer.Ordinal) { "the", "and", "for", "with", "into", "from", "this", "that", "please", "open", "click", "then", "can", "you", "what", "how", "make" };
    static readonly HashSet<string> Interactive = new(StringComparer.Ordinal) { "button", "edit", "link", "hyperlink", "menuitem", "tabitem", "checkbox", "radio", "combobox", "listitem", "treeitem", "slider", "document" };

    public static (IReadOnlyList<UiElement> Kept, int Omitted) Focus(IReadOnlyList<UiElement> elements, string goal, int keep = 60, int topInteractive = 12)
    {
        if (elements.Count <= keep) return (elements, 0);
        var words = Words(goal);
        var chosen = new HashSet<int>();
        int top = 0;
        foreach (var e in elements)
        {
            if (e.Focused || e.Layer is not null || e.Role is "edit" or "combobox" or "document") chosen.Add(e.Ref);
            else if (Interactive.Contains(e.Role) && top < topInteractive) { chosen.Add(e.Ref); top++; }
        }
        foreach (var e in elements.Select(e => (e, score: Words(e.Name + " " + e.Value).Count(words.Contains)))
                     .Where(x => x.score > 0).OrderByDescending(x => x.score).Select(x => x.e))
        {
            if (chosen.Count >= keep) break;
            chosen.Add(e.Ref);
        }
        var kept = elements.Where(e => chosen.Contains(e.Ref)).ToList();
        return (kept, elements.Count - kept.Count);
    }

    public static string Render(UiSnapshot s, string goal, int keep = 60)
    {
        var (kept, omitted) = Focus(s.Elements, goal, keep);
        if (omitted == 0) return TreeText.Render(s);
        return TreeText.Render(s with { Elements = kept }) + $"(+{omitted} more not listed; scroll or say \"list all\")\n";
    }

    static HashSet<string> Words(string? text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in (text ?? "").ToLowerInvariant().Split((char[])[' ', ',', '.', '-', '_', '/', '"', '\'', '(', ')', ':', '&'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.Length < 3 || Stop.Contains(raw)) continue;
            var w = raw.EndsWith("ing", StringComparison.Ordinal) && raw.Length > 5 ? raw[..^3] : raw.EndsWith('s') && raw.Length > 3 ? raw[..^1] : raw;
            set.Add(w);
        }
        return set;
    }
}

/// <summary>
/// The clocks of one action, in ms. Obs: reading the screen for the turn. Net: request sent to first text (streaming; 0 otherwise).
/// Inf: first text to the end of this command's line (non-streaming: the whole brain call). Line: line complete to dispatch start.
/// Disp: the actor's gate plus input. App: dispatch end until the screen probe saw the change. Holds no screen content or typed text.
/// </summary>
public sealed record ActionTiming(int Turn, string Kind, string Status, double Obs, double Net, double Inf, double Line, double Disp, double App, bool Streamed, string Change)
{
    public string ToJson()
    {
        static string N(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
        return $"{{\"turn\":{Turn},\"kind\":\"{Kind}\",\"status\":\"{Status}\",\"obs\":{N(Obs)},\"net\":{N(Net)},\"inf\":{N(Inf)},\"line\":{N(Line)},\"disp\":{N(Disp)},\"app\":{N(App)},\"streamed\":{(Streamed ? "true" : "false")},\"change\":\"{Change}\"}}";
    }

    public static string KindOf(AgentCommand c) => c switch
    {
        ClickCommand => "click", TypeCommand => "type", PressCommand => "press", ScrollCommand => "scroll", WaitCommand => "wait",
        OpenCommand => "open", PointCommand => "point", SayCommand => "say", DoneCommand => "done", FailCommand => "fail", _ => "other",
    };
}
