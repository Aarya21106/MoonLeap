namespace MoonLeap.Core.Safety;

public enum CountdownState { Running, Approved, Cancelled, TimedOut }

/// <summary>
/// The countdown shown for an agent's Confirm verdict: Cancel (or "no", N, Esc) stops it, Now (or "yes", Y) goes ahead at once, and
/// when the time runs out the answer is <see cref="TimeoutAnswer"/>: NO for anything critical (send, pay, delete, credentials) or
/// anything that only a deliberate key may approve; yes otherwise. Pure: time comes in through <see cref="Tick"/>. The first answer wins.
/// </summary>
public sealed class CountdownConfirm
{
    private static readonly string[] CriticalWords =
        ["send", "pay", "buy", "purchase", "order", "checkout", "transfer", "delete", "remove", "erase", "password", "credential",
         "sign in", "log in", "login", "submit", "card", "anuppu", "azhi"];

    public CountdownConfirm(TimeSpan duration, bool critical, bool keyOnly = false)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        Duration = duration;
        Critical = critical;
        KeyOnly = keyOnly;
    }

    public TimeSpan Duration { get; }
    public bool Critical { get; }
    public bool KeyOnly { get; }
    public TimeSpan Elapsed { get; private set; }
    public CountdownState State { get; private set; } = CountdownState.Running;
    public TimeSpan Left => State == CountdownState.Running ? Duration - Elapsed : TimeSpan.Zero;

    /// <summary>What running out of time means: NO when critical or key-only, yes otherwise.</summary>
    public bool TimeoutAnswer => !Critical && !KeyOnly;

    /// <summary>The final answer once the countdown is over; null while it runs.</summary>
    public bool? Answer => State switch
    {
        CountdownState.Approved => true,
        CountdownState.Cancelled => false,
        CountdownState.TimedOut => TimeoutAnswer,
        _ => null,
    };

    public CountdownState Tick(TimeSpan elapsed)
    {
        if (State != CountdownState.Running) return State;
        Elapsed = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        if (Elapsed >= Duration) State = CountdownState.TimedOut;
        return State;
    }

    public CountdownState Now() => Set(CountdownState.Approved);
    public CountdownState Cancel() => Set(CountdownState.Cancelled);

    /// <summary>A yes or no from the voice or the Y / N keys. A spoken yes does not count when the countdown is key-only.</summary>
    public CountdownState Respond(bool yes, bool byKey) => !yes ? Cancel() : byKey || !KeyOnly ? Now() : State;

    private CountdownState Set(CountdownState s)
    {
        if (State == CountdownState.Running) State = s;
        return State;
    }

    /// <summary>The question or the gate's reason is about sending, paying, deleting or credentials.</summary>
    public static bool IsCritical(string? text)
    {
        var words = " " + string.Join(' ', new string(CommandDenyList.Normalize(text ?? "").Select(c => char.IsLetter(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
        return CriticalWords.Any(w => words.Contains(" " + w + " ", StringComparison.Ordinal));
    }
}
