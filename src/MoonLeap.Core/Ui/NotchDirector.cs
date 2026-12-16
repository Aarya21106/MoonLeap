namespace MoonLeap.Core.Ui;

/// <summary>
/// Decides what the notch shows when several things want it at once: the user holding the hotkey, a command still running
/// from a moment ago, and a question waiting for an answer. The rules:
/// <list type="bullet">
/// <item>While the hotkey is held the notch shows listening, whatever else finishes meanwhile.</item>
/// <item>A question that is still open comes back whenever the notch would otherwise go blank (a press that was too short,
/// an aborted press, speech that was not understood), so it can never silently disappear while it still wants an answer.</item>
/// <item>A late live-transcript update for a press that has already ended is dropped.</item>
/// <item>Once nothing is being heard or done any more, a spinner that nobody replaced is cleared (<see cref="Settle"/>).</item>
/// </list>
/// </summary>
public sealed class NotchDirector(INotch? inner = null) : INotch
{
    private readonly object _lock = new();
    private INotch _inner = inner ?? NullNotch.Instance;
    private bool _listening;
    private NotchStatus? _question; // the open question, as first asked
    private NotchStatus? _held;     // what arrived while listening, shown if the press comes to nothing
    private NotchKind _shown;       // the kind last sent to the notch

    /// <summary>Where the statuses go. Can be attached after construction (the real notch starts late).</summary>
    public INotch Inner { set { lock (_lock) _inner = value; } }

    public bool HasQuestion { get { lock (_lock) return _question is not null; } }

    public void Show(NotchKind kind, string title = "", string detail = "")
    {
        lock (_lock)
        {
            if (kind == NotchKind.Listening)
            {
                if (_listening) Put(new NotchStatus(kind, title, detail));
                return;
            }
            var status = kind == NotchKind.Idle && _question is not null ? _question : new NotchStatus(kind, title, detail);
            if (_listening) _held = status;
            else Put(status);
        }
    }

    private void Put(NotchStatus status)
    {
        _shown = status.Kind;
        _inner.Show(status.Kind, status.Title, status.Detail);
    }

    public void SetLevel(float level) => _inner.SetLevel(level);

    /// <summary>Hotkey down.</summary>
    public void StartListening()
    {
        lock (_lock)
        {
            _listening = true;
            _held = null;
            Put(new NotchStatus(NotchKind.Listening, "Listening"));
        }
    }

    /// <summary>Hotkey up: show that the words are being read.</summary>
    public void StopListening(string title)
    {
        lock (_lock)
        {
            _listening = false;
            _held = null;
            Put(new NotchStatus(NotchKind.Thinking, title));
        }
    }

    /// <summary>The press was abandoned: go back to whatever was going on (a result that arrived meanwhile, the open question, or rest).</summary>
    public void CancelListening()
    {
        lock (_lock)
        {
            _listening = false;
            var back = _held ?? _question ?? new NotchStatus(NotchKind.Idle);
            _held = null;
            Put(back);
        }
    }

    /// <summary>
    /// Call when nothing is being recorded, read or run any more. If the notch is still on a spinner ("Understanding",
    /// "Opening") then whatever was meant to replace it never did; it must not spin forever, so it goes back to the open
    /// question or to rest.
    /// </summary>
    public void Settle()
    {
        lock (_lock)
        {
            if (!_listening && _shown is NotchKind.Thinking or NotchKind.Working) Put(_question ?? new NotchStatus(NotchKind.Idle));
        }
    }

    /// <summary>Opens a question. It stays the notch's fallback until <see cref="EndQuestion"/>.</summary>
    public void Ask(string title, string detail)
    {
        lock (_lock)
        {
            _question = new NotchStatus(NotchKind.Question, title, detail);
            if (_listening) _held = _question;
            else Put(_question);
        }
    }

    /// <summary>Shows the open question again with a hint under it ("Didn't catch that · say yes or no"). False if none is open.</summary>
    public bool Remind(string hint)
    {
        lock (_lock)
        {
            if (_question is null) return false;
            var again = _question with { Detail = hint };
            if (_listening) _held = again;
            else Put(again);
            return true;
        }
    }

    /// <summary>The question was answered or gave up. What the notch shows next is up to the caller.</summary>
    public void EndQuestion()
    {
        lock (_lock)
        {
            if (_held is { Kind: NotchKind.Question }) _held = null;
            _question = null;
        }
    }
}
