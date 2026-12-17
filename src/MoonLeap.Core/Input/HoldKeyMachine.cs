namespace MoonLeap.Core.Input;

/// <summary>
/// A key event as the dictation hold key sees it. Ignore is for events that must not change anything, such as the fake
/// left Ctrl that Windows sends along with AltGr.
/// </summary>
public enum HoldKey { RightAlt, Ignore, Other }

/// <summary>
/// Pure state machine for "hold Right Alt to dictate". No OS dependencies, so it is unit-testable.
/// Rules: pressing Right Alt starts dictation only when no other key is held at that moment. Any other key pressed while
/// dictation is active aborts it (that is AltGr typing, such as AltGr+E for the euro sign, or an Alt shortcut, and it must
/// pass through). After an abort, or when Right Alt went down with another key already held, nothing starts again until
/// Right Alt has been released. Releasing Right Alt ends dictation normally.
/// </summary>
public sealed class HoldKeyMachine
{
    private readonly HashSet<uint> _othersHeld = [];
    private bool _altDown;
    private bool _active;
    private bool _tainted; // another key was involved; wait for Right Alt to come up

    public bool IsActive => _active;

    /// <summary>
    /// Forgets keys that are no longer down. A key-up can be missed (released while a secure desktop or an elevated window had the
    /// keyboard), and a key wrongly remembered as held would stop Right Alt from ever starting. The host calls this with the real
    /// key state just before Right Alt goes down.
    /// </summary>
    public void ForgetReleased(Func<uint, bool> isDown) => _othersHeld.RemoveWhere(vk => !isDown(vk));

    /// <param name="vk">The virtual-key code, used to track which other keys are held. Only matters for <see cref="HoldKey.Other"/>.</param>
    public ChordResult Process(HoldKey key, bool down, uint vk = 0)
    {
        switch (key)
        {
            case HoldKey.Ignore:
                return default;

            case HoldKey.Other:
                if (!down)
                {
                    _othersHeld.Remove(vk);
                    return default;
                }
                _othersHeld.Add(vk);
                if (_active)
                {
                    _active = false;
                    _tainted = true;
                    return new ChordResult(ChordSignal.Aborted);
                }
                if (_altDown) _tainted = true;
                return default;

            default: // RightAlt
                if (down)
                {
                    if (_altDown) return default; // auto-repeat
                    _altDown = true;
                    if (_othersHeld.Count > 0) { _tainted = true; return default; }
                    if (_tainted) return default;
                    _active = true;
                    return new ChordResult(ChordSignal.Started, InjectMask: true);
                }
                _altDown = false;
                _tainted = false;
                if (_active)
                {
                    _active = false;
                    return new ChordResult(ChordSignal.Released);
                }
                return default;
        }
    }
}
