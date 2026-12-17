namespace MoonLeap.Core.Ui;

/// <summary>
/// Decides what the Moon companion shows, following the notch: the notch is the single source of truth for what
/// MoonLeap is doing, and the companion is another view of it. Not thread-safe; call it from the UI thread.
/// </summary>
public sealed class CompanionDirector
{
    /// <summary>Longest bubble text, ellipsis included.</summary>
    public const int MaxLabelChars = 32;

    public CompanionState State { get; private set; } = CompanionState.Idle;

    /// <summary>When <see cref="State"/> last changed, on the caller's clock.</summary>
    public double EnteredAt { get; private set; }

    /// <summary>Short text for the bubble; empty when idle.</summary>
    public string Label { get; private set; } = "";

    /// <summary>
    /// The companion state for a notch status. Paused (MoonLeap paused) wins; a question is shown as Paused too
    /// (amber: waiting for the user's answer).
    /// </summary>
    public static CompanionState FromNotch(NotchKind kind, bool paused)
    {
        if (paused) return CompanionState.Paused;
        return kind switch
        {
            NotchKind.Idle => CompanionState.Idle,
            NotchKind.Listening => CompanionState.Listening,
            NotchKind.Thinking => CompanionState.Thinking,
            NotchKind.Working => CompanionState.Working,
            NotchKind.Success => CompanionState.Done,
            NotchKind.Warning => CompanionState.Error,
            NotchKind.Error => CompanionState.Error,
            NotchKind.Question => CompanionState.Paused,
            _ => CompanionState.Idle,
        };
    }

    /// <summary>Cuts text to <paramref name="max"/> characters, ending with an ellipsis when it was longer.</summary>
    public static string Shorten(string? text, int max = MaxLabelChars)
    {
        text = (text ?? "").Trim();
        if (text.Length <= max) return text;
        return text[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// Takes the latest notch status. Returns true when the state or label changed (so the window should repaint);
    /// <see cref="EnteredAt"/> moves only when the state itself changes.
    /// </summary>
    public bool Update(NotchKind kind, bool paused, double nowSeconds, string title = "")
    {
        var state = FromNotch(kind, paused);
        var label = state == CompanionState.Idle ? "" : Shorten(title);
        var changed = state != State || label != Label;
        if (state != State)
        {
            State = state;
            EnteredAt = nowSeconds;
        }
        Label = label;
        return changed;
    }
}
