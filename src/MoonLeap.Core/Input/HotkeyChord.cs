namespace MoonLeap.Core.Input;

public enum ChordKey { Ctrl, Win, Other }

public enum ChordSignal { None, Started, Released, Aborted }

/// <summary>Result of feeding one key event to the chord machine.</summary>
/// <param name="InjectMask">True when the host must inject the Start-menu mask key (once, at chord start).</param>
public readonly record struct ChordResult(ChordSignal Signal, bool InjectMask = false);

/// <summary>
/// Pure state machine for the Ctrl+Win push-to-talk chord. No OS dependencies, so it is unit-testable.
/// Rules: the chord starts only when Ctrl and Win are both down and no other key was pressed while either was held.
/// A third key while the chord is active aborts it; after that the chord cannot restart until both modifiers have been
/// released. Releasing either modifier ends it normally, and pressing that modifier again starts the next one, so someone
/// talking in quick bursts can keep Ctrl down and tap Win.
/// </summary>
public sealed class HotkeyChordMachine
{
    private bool _ctrl;
    private bool _win;
    private bool _active;
    private bool _tainted; // a foreign key was used; wait for full release

    public bool IsActive => _active;

    public ChordResult Process(ChordKey key, bool down)
    {
        switch (key)
        {
            case ChordKey.Ctrl: _ctrl = down; break;
            case ChordKey.Win: _win = down; break;
            case ChordKey.Other:
                if (!down) return default;
                if (_active)
                {
                    _active = false;
                    _tainted = true;
                    return new ChordResult(ChordSignal.Aborted);
                }
                if (_ctrl || _win) _tainted = true; // e.g. Win+E, Ctrl+C: not our chord
                return default;
        }

        if (!_ctrl && !_win)
        {
            _tainted = false;
            if (_active) { _active = false; return new ChordResult(ChordSignal.Released); }
            return default;
        }

        if (_active && !(_ctrl && _win))
        {
            _active = false;
            return new ChordResult(ChordSignal.Released);
        }

        if (!_active && !_tainted && _ctrl && _win)
        {
            _active = true;
            return new ChordResult(ChordSignal.Started, InjectMask: true);
        }

        return default;
    }
}
