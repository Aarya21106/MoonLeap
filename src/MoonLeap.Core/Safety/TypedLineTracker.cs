namespace MoonLeap.Core.Safety;

/// <summary>
/// Remembers what an agent typed since its last Enter, so a command split into harmless pieces ("de", "l /s c:\") is checked whole:
/// <see cref="Preview"/> gives the line the gate should judge before typing, and the line is judged again when Enter is pressed.
/// Capped at <see cref="MaxLine"/> characters; past that the line cannot be checked and the gate asks (overflow). Only Enter (or a
/// typed line break) starts a new line; nothing else shortens it, which errs towards checking too much. Thread-safe.
/// <remarks>The agent's command grammar has no "hold key" command (every press is down and up at once), so there is no held-key
/// state to compose across lines: a chord can only come from one <c>press</c>, which the gate checks whole.</remarks>
/// </summary>
public sealed class TypedLineTracker
{
    public const int MaxLine = 4000;
    private readonly object gate = new();
    private string line = "";
    private bool overflow;

    /// <summary>The line the gate should check if <paramref name="text"/> were typed now, and whether it overflows the cap.</summary>
    public (string Line, bool Overflow) Preview(string? text)
    {
        lock (gate)
        {
            var next = line + (text ?? "");
            // A typed line break inside the text is judged with everything before it: that is what a terminal would run.
            if (overflow || next.Length > MaxLine) return (next.Length > MaxLine ? next[^MaxLine..] : next, true);
            return (next, false);
        }
    }

    /// <summary>Records text that was typed. A line break in it starts a new line after it.</summary>
    public void Typed(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (gate)
        {
            var next = line + text;
            if (next.Length > MaxLine) { overflow = true; next = next[^MaxLine..]; }
            int cut = next.LastIndexOfAny(['\n', '\r']);
            if (cut >= 0) { next = next[(cut + 1)..]; overflow = false; }
            line = next;
        }
    }

    /// <summary>The pending line and its overflow flag (for an Enter check).</summary>
    public (string Line, bool Overflow) Pending { get { lock (gate) return (line, overflow); } }

    /// <summary>Records a key press: Enter (with or without modifiers) ends the line.</summary>
    public void Pressed(string? keys)
    {
        if (keys is null) return;
        var parts = keys.ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 0 && parts[^1] is "enter" or "return") Reset();
    }

    public void Reset() { lock (gate) { line = ""; overflow = false; } }
}
