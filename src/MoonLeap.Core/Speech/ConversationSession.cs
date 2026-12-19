namespace MoonLeap.Core.Speech;

/// <summary>Where a "Hey Moon" conversation is.</summary>
public enum ConversationState
{
    /// <summary>Asleep: only the wake phrase starts a conversation.</summary>
    Idle,
    /// <summary>Awake between turns: the next utterance is heard without the wake phrase.</summary>
    Awake,
    /// <summary>A recording is open (after the wake phrase, or a follow-up).</summary>
    Listening,
    /// <summary>What was said is being understood, run or answered.</summary>
    Thinking,
    /// <summary>A reply is being spoken; the microphone is muted so MoonLeap does not hear itself.</summary>
    Speaking,
}

/// <summary>One line of the conversation, for the brain's short memory.</summary>
public sealed record ConversationTurn(bool FromUser, string Text);

/// <summary>
/// The "Hey Moon" conversation, as a pure state machine (the host feeds it events and the time):
/// Idle → (wake) Listening → (heard) Thinking → (reply) Speaking → (done) Awake → (listen) Listening → … until a goodbye, a cancel, or
/// <see cref="StayAwake"/> without a word. Keeps the last <see cref="MaxTurns"/> turns so follow-ups ("open it again", "what about
/// tomorrow") have something to refer to. Thread-safe: the listener, the command runner and the timers all touch it.
/// </summary>
public sealed class ConversationSession
{
    public const int MaxTurns = 6;

    private readonly Lock _gate = new();
    private readonly LinkedList<ConversationTurn> _turns = new();
    private ConversationState _state = ConversationState.Idle;
    private TimeSpan _lastActivity;

    public ConversationSession(TimeSpan stayAwake) => StayAwake = stayAwake;

    /// <summary>Quiet this long while awake ends the conversation. Zero: no conversation, one command per wake phrase (the old behaviour).</summary>
    public TimeSpan StayAwake { get; set; }

    public ConversationState State { get { lock (_gate) return _state; } }

    /// <summary>True from the wake phrase until the conversation ends.</summary>
    public bool IsActive => State != ConversationState.Idle;

    /// <summary>The wake phrase was heard: a conversation starts (or goes on) with a recording open. A fresh conversation forgets old turns.</summary>
    public void Wake(TimeSpan now)
    {
        lock (_gate)
        {
            if (_state == ConversationState.Idle) _turns.Clear();
            _state = ConversationState.Listening;
            _lastActivity = now;
        }
    }

    /// <summary>A follow-up recording was opened. Ignored while asleep.</summary>
    public bool Listen(TimeSpan now)
    {
        lock (_gate)
        {
            if (_state == ConversationState.Idle) return false;
            _state = ConversationState.Listening;
            _lastActivity = now;
            return true;
        }
    }

    /// <summary>
    /// Something was said in the conversation. A goodbye ends it (returns <see cref="ConversationStep.Goodbye"/>); anything else is
    /// remembered and moves to Thinking. Returns <see cref="ConversationStep.Ignored"/> while asleep.
    /// </summary>
    public ConversationStep Heard(string text, TimeSpan now)
    {
        lock (_gate)
        {
            if (_state == ConversationState.Idle) return ConversationStep.Ignored;
            _lastActivity = now;
            if (ConversationPhrases.IsGoodbye(text))
            {
                _state = ConversationState.Idle;
                return ConversationStep.Goodbye;
            }
            _state = ConversationState.Thinking;
            AddLocked(new ConversationTurn(true, text.Trim()));
            return ConversationStep.Route;
        }
    }

    /// <summary>MoonLeap answered (spoken or shown): remember it, and mark Speaking when it is read aloud.</summary>
    public void Replied(string text, bool spoken, TimeSpan now)
    {
        lock (_gate)
        {
            if (_state == ConversationState.Idle) return;
            if (!string.IsNullOrWhiteSpace(text)) AddLocked(new ConversationTurn(false, text.Trim()));
            if (spoken) _state = ConversationState.Speaking;
            _lastActivity = now;
        }
    }

    /// <summary>The turn is over (reply spoken, command finished): awake, waiting for the next words. The quiet clock starts now.</summary>
    public void TurnDone(TimeSpan now)
    {
        lock (_gate)
        {
            if (_state == ConversationState.Idle) return;
            _state = ConversationState.Awake;
            _lastActivity = now;
        }
    }

    /// <summary>
    /// The clock: true (and back to Idle) when the conversation has been waiting for words longer than <see cref="StayAwake"/>. Thinking
    /// and Speaking never time out: a long command or answer is not silence.
    /// </summary>
    public bool Tick(TimeSpan now)
    {
        lock (_gate)
        {
            if (_state is not (ConversationState.Awake or ConversationState.Listening)) return false;
            if (now - _lastActivity < StayAwake) return false;
            _state = ConversationState.Idle;
            return true;
        }
    }

    /// <summary>Ends the conversation at once (cancelled, paused, switched off, nothing said). True if one was going.</summary>
    public bool Sleep()
    {
        lock (_gate)
        {
            bool was = _state != ConversationState.Idle;
            _state = ConversationState.Idle;
            return was;
        }
    }

    /// <summary>The remembered turns, oldest first.</summary>
    public IReadOnlyList<ConversationTurn> Turns() { lock (_gate) return [.. _turns]; }

    private void AddLocked(ConversationTurn turn)
    {
        if (turn.Text.Length == 0) return;
        _turns.AddLast(turn);
        while (_turns.Count > MaxTurns) _turns.RemoveFirst();
    }
}

/// <summary>What to do with words heard in a conversation.</summary>
public enum ConversationStep
{
    /// <summary>No conversation is going.</summary>
    Ignored,
    /// <summary>"Bye", "that's all", "podhum": say goodbye and go back to sleep.</summary>
    Goodbye,
    /// <summary>Run it as a command, or answer it.</summary>
    Route,
}
