namespace MoonLeap.Core.Ui;

/// <summary>What the notch is currently telling the user.</summary>
public enum NotchKind
{
    /// <summary>Resting: a very small pill (or nothing).</summary>
    Idle,
    /// <summary>Hotkey held, microphone open. Detail carries the live transcript.</summary>
    Listening,
    /// <summary>Key released; turning speech into text and a command.</summary>
    Thinking,
    /// <summary>An action is running. Title is the verb ("Opening"), Detail the target ("Google Chrome").</summary>
    Working,
    Success,
    Warning,
    Error,
    /// <summary>A yes/no question is waiting for an answer.</summary>
    Question,
}

public sealed record NotchStatus(NotchKind Kind, string Title = "", string Detail = "");

/// <summary>Where the app reports what it is doing. Implementations must be thread-safe and never block.</summary>
public interface INotch
{
    void Show(NotchKind kind, string title = "", string detail = "");

    /// <summary>Live microphone level, 0..1, while listening.</summary>
    void SetLevel(float level);
}

public sealed class NullNotch : INotch
{
    public static readonly NullNotch Instance = new();
    public void Show(NotchKind kind, string title = "", string detail = "") { }
    public void SetLevel(float level) { }
}

/// <summary>Rules that do not depend on how the notch is drawn, so they can be tested.</summary>
public static class NotchPolicy
{
    /// <summary>A kind that has to repaint continuously (moving bars, spinner), as opposed to a still image.</summary>
    public static bool IsAnimated(NotchKind kind) => kind is NotchKind.Listening or NotchKind.Thinking or NotchKind.Working;

    /// <summary>How long the notch stays on this state before shrinking back to idle; null means until replaced.</summary>
    public static TimeSpan? Linger(NotchKind kind, double resultSeconds) => kind switch
    {
        NotchKind.Success => TimeSpan.FromSeconds(resultSeconds),
        NotchKind.Warning => TimeSpan.FromSeconds(resultSeconds + 1.5),
        NotchKind.Error => TimeSpan.FromSeconds(resultSeconds + 1.5),
        _ => null,
    };

    /// <summary>Keeps the tail of a long live transcript (the newest words), cutting at a word boundary.</summary>
    public static string TailForDisplay(string text, int maxChars)
    {
        text = text.Trim();
        if (text.Length <= maxChars) return text;
        var cut = text.Length - (maxChars - 1);
        var space = text.IndexOf(' ', cut);
        if (space is > 0 && space < text.Length - 1) cut = space + 1;
        return "…" + text[cut..];
    }
}
