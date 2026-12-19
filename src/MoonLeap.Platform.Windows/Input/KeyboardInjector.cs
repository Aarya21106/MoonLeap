using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>Synthetic keystrokes. Only ever sent after checking that the intended app owns the foreground window.</summary>
public static class KeyboardInjector
{
    /// <summary>Process name of the window that currently has focus.</summary>
    public static unsafe string? ForegroundProcessName()
    {
        var hwnd = PInvoke.GetForegroundWindow();
        if (hwnd.IsNull) return null;
        uint pid = 0;
        PInvoke.GetWindowThreadProcessId(hwnd, &pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// The app in front for showing and for a brain: like <see cref="ForegroundProcessName"/>, but a Store app's frame
    /// ("ApplicationFrameHost") is resolved to the process behind its CoreWindow child ("CalculatorApp"). Safety checks keep the raw name.
    /// </summary>
    public static unsafe string? ForegroundAppName()
    {
        var name = ForegroundProcessName();
        if (!string.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return name;
        var pid = MoonLeap.Platform.Windows.Apps.StoreWindows.AppProcessId(PInvoke.GetForegroundWindow());
        if (pid == 0) return name;
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception) { return name; }
    }

    public static void CtrlPlus(char key)
    {
        var vk = (VIRTUAL_KEY)char.ToUpperInvariant(key);
        Send(Key(VIRTUAL_KEY.VK_CONTROL, false), Key(vk, false), Key(vk, true), Key(VIRTUAL_KEY.VK_CONTROL, true));
    }

    /// <summary>A single key press and release, such as F11.</summary>
    internal static void Tap(VIRTUAL_KEY key) => Send(Key(key, false), Key(key, true));

    /// <summary>Win+Shift+Enter: full screen for the Store app in front.</summary>
    public static void WinShiftEnter() => Send(
        Key(VIRTUAL_KEY.VK_LWIN, false), Key(VIRTUAL_KEY.VK_SHIFT, false), Key(VIRTUAL_KEY.VK_RETURN, false),
        Key(VIRTUAL_KEY.VK_RETURN, true), Key(VIRTUAL_KEY.VK_SHIFT, true), Key(VIRTUAL_KEY.VK_LWIN, true));

    /// <summary>Win+D: show the desktop, or bring the windows back if it was already shown.</summary>
    public static void WinD() => Send(
        Key(VIRTUAL_KEY.VK_LWIN, false), Key(VIRTUAL_KEY.VK_D, false), Key(VIRTUAL_KEY.VK_D, true), Key(VIRTUAL_KEY.VK_LWIN, true));

    public static void Enter() => Send(Key(VIRTUAL_KEY.VK_RETURN, false), Key(VIRTUAL_KEY.VK_RETURN, true));

    /// <summary>Shift+Enter: a new line that chat apps do not treat as "send".</summary>
    public static void ShiftEnter() => Send(
        Key(VIRTUAL_KEY.VK_SHIFT, false), Key(VIRTUAL_KEY.VK_RETURN, false), Key(VIRTUAL_KEY.VK_RETURN, true), Key(VIRTUAL_KEY.VK_SHIFT, true));

    public static void Backspace(int count)
    {
        var inputs = new INPUT[count * 2];
        for (int i = 0; i < count; i++) { inputs[2 * i] = Key(VIRTUAL_KEY.VK_BACK, false); inputs[2 * i + 1] = Key(VIRTUAL_KEY.VK_BACK, true); }
        Send(inputs);
    }

    /// <summary>A media key (play/pause, next, previous, stop): works with Spotify, browsers and most players, whichever is in front.</summary>
    public static void Media(MediaKey key) => Tap(key switch
    {
        MediaKey.PlayPause => VIRTUAL_KEY.VK_MEDIA_PLAY_PAUSE,
        MediaKey.Next => VIRTUAL_KEY.VK_MEDIA_NEXT_TRACK,
        MediaKey.Previous => VIRTUAL_KEY.VK_MEDIA_PREV_TRACK,
        MediaKey.Stop => VIRTUAL_KEY.VK_MEDIA_STOP,
        MediaKey.VolumeUp => VIRTUAL_KEY.VK_VOLUME_UP,
        MediaKey.VolumeDown => VIRTUAL_KEY.VK_VOLUME_DOWN,
        _ => VIRTUAL_KEY.VK_VOLUME_MUTE,
    });

    /// <summary>Ctrl+Alt+/ : WhatsApp Web's own shortcut for its chat search.</summary>
    public static void CtrlAltSlash() => Send(
        Key(VIRTUAL_KEY.VK_CONTROL, false), Key(VIRTUAL_KEY.VK_MENU, false), Key(VIRTUAL_KEY.VK_OEM_2, false),
        Key(VIRTUAL_KEY.VK_OEM_2, true), Key(VIRTUAL_KEY.VK_MENU, true), Key(VIRTUAL_KEY.VK_CONTROL, true));

    /// <summary>A bare Alt tap, used so Windows allows a focus change.</summary>
    public static void TapAlt() => Send(Key(VIRTUAL_KEY.VK_MENU, false), Key(VIRTUAL_KEY.VK_MENU, true));

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short VkKeyScanExW(char ch, nint layout);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int vk);

    /// <summary>
    /// Types one character as the real key that makes it on <paramref name="window"/>'s keyboard layout (Shift added, Caps Lock allowed
    /// for), or as a Unicode key event when no plain or shifted key makes it. Real keys are read reliably however fast they come;
    /// Windows 11 Notepad misreads a quick run of Unicode events ("phase six" came out "sssse xxx").
    /// </summary>
    public static unsafe void TypeCharAsKey(string character, nint window)
    {
        if (character.Length == 1 && character[0] is not ('\r' or '\n'))
        {
            uint thread = PInvoke.GetWindowThreadProcessId(new global::Windows.Win32.Foundation.HWND(window), null);
            short scan = VkKeyScanExW(character[0], GetKeyboardLayout(thread));
            int vk = scan & 0xFF, shifts = (scan >> 8) & 0xFF;
            if (scan != -1 && vk != 0xFF && (shifts & ~1) == 0)
            {
                bool shift = (shifts & 1) != 0;
                bool letter = char.IsLetter(character[0]) && char.ToUpperInvariant(character[0]) != char.ToLowerInvariant(character[0]);
                if (letter && (GetKeyState(0x14) & 1) != 0) shift = !shift; // Caps Lock on: Shift gives the lower case
                var key = (VIRTUAL_KEY)vk;
                if (shift) Send(Key(VIRTUAL_KEY.VK_SHIFT, false), Key(key, false), Key(key, true), Key(VIRTUAL_KEY.VK_SHIFT, true));
                else Send(Key(key, false), Key(key, true));
                return;
            }
        }
        TypeText(character);
    }

    public static void TypeText(string text)
    {
        var inputs = new List<INPUT>();
        foreach (char c in text)
        {
            inputs.Add(Unicode(c, false));
            inputs.Add(Unicode(c, true));
        }
        Send(inputs.ToArray());
    }

    /// <summary>
    /// Presses a key combination given by its canonical names ("ctrl+shift+t", "pagedown", "alt+left"; see
    /// <c>CommandGrammar.NormalizeKeys</c>): modifiers down in order, the key, then everything up in reverse. False (nothing sent) when a
    /// name is unknown.
    /// </summary>
    public static bool Press(string combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) return false;
        var keys = new List<VIRTUAL_KEY>();
        foreach (var part in combo.ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (VirtualKeyOf(part) is not { } vk) return false;
            keys.Add(vk);
        }
        if (keys.Count == 0) return false;
        var inputs = new INPUT[keys.Count * 2];
        for (int i = 0; i < keys.Count; i++)
        {
            inputs[i] = Key(keys[i], false);
            inputs[keys.Count * 2 - 1 - i] = Key(keys[i], true);
        }
        Send(inputs);
        return true;
    }

    /// <summary>The virtual key for one canonical key name, or null.</summary>
    internal static VIRTUAL_KEY? VirtualKeyOf(string name)
    {
        if (name.Length == 1 && name[0] is >= 'a' and <= 'z') return (VIRTUAL_KEY)char.ToUpperInvariant(name[0]);
        if (name.Length == 1 && name[0] is >= '0' and <= '9') return (VIRTUAL_KEY)name[0];
        if (name.Length is 2 or 3 && name[0] == 'f' && int.TryParse(name.AsSpan(1), out var f) && f is >= 1 and <= 24)
            return (VIRTUAL_KEY)((int)VIRTUAL_KEY.VK_F1 + f - 1);
        return name switch
        {
            "ctrl" => VIRTUAL_KEY.VK_CONTROL,
            "shift" => VIRTUAL_KEY.VK_SHIFT,
            "alt" => VIRTUAL_KEY.VK_MENU,
            "win" => VIRTUAL_KEY.VK_LWIN,
            "enter" => VIRTUAL_KEY.VK_RETURN,
            "esc" => VIRTUAL_KEY.VK_ESCAPE,
            "tab" => VIRTUAL_KEY.VK_TAB,
            "space" => VIRTUAL_KEY.VK_SPACE,
            "backspace" => VIRTUAL_KEY.VK_BACK,
            "delete" => VIRTUAL_KEY.VK_DELETE,
            "insert" => VIRTUAL_KEY.VK_INSERT,
            "home" => VIRTUAL_KEY.VK_HOME,
            "end" => VIRTUAL_KEY.VK_END,
            "pageup" => VIRTUAL_KEY.VK_PRIOR,
            "pagedown" => VIRTUAL_KEY.VK_NEXT,
            "up" => VIRTUAL_KEY.VK_UP,
            "down" => VIRTUAL_KEY.VK_DOWN,
            "left" => VIRTUAL_KEY.VK_LEFT,
            "right" => VIRTUAL_KEY.VK_RIGHT,
            "plus" => VIRTUAL_KEY.VK_OEM_PLUS,
            "minus" => VIRTUAL_KEY.VK_OEM_MINUS,
            "comma" => VIRTUAL_KEY.VK_OEM_COMMA,
            "period" => VIRTUAL_KEY.VK_OEM_PERIOD,
            "slash" => VIRTUAL_KEY.VK_OEM_2,
            "backtick" => VIRTUAL_KEY.VK_OEM_3,
            "bracketleft" => VIRTUAL_KEY.VK_OEM_4,
            "backslash" => VIRTUAL_KEY.VK_OEM_5,
            "bracketright" => VIRTUAL_KEY.VK_OEM_6,
            "quote" => VIRTUAL_KEY.VK_OEM_7,
            "semicolon" => VIRTUAL_KEY.VK_OEM_1,
            "capslock" => VIRTUAL_KEY.VK_CAPITAL,
            "apps" => VIRTUAL_KEY.VK_APPS,
            "printscreen" => VIRTUAL_KEY.VK_SNAPSHOT,
            _ => null,
        };
    }

    // Keys on the navigation block and the arrows: without the extended flag Windows reads them as the number pad's keys.
    private static bool IsExtended(VIRTUAL_KEY vk) => vk is VIRTUAL_KEY.VK_INSERT or VIRTUAL_KEY.VK_DELETE or VIRTUAL_KEY.VK_HOME or VIRTUAL_KEY.VK_END
        or VIRTUAL_KEY.VK_PRIOR or VIRTUAL_KEY.VK_NEXT or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN or VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT;

    private static INPUT Key(VIRTUAL_KEY vk, bool up)
    {
        var i = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        i.Anonymous.ki.wVk = vk;
        i.Anonymous.ki.dwFlags = (up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY : 0);
        return i;
    }

    private static INPUT Unicode(char c, bool up)
    {
        var i = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        i.Anonymous.ki.wScan = c;
        i.Anonymous.ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_UNICODE | (up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0);
        return i;
    }

    // Every record carries MoonLeap's marker, so the low-level hooks (Esc twice, takeover) can tell it from the user's own input.
    private static unsafe void Send(params INPUT[] inputs)
    {
        for (int i = 0; i < inputs.Length; i++) inputs[i].Anonymous.ki.dwExtraInfo = MoonLeap.Core.Agent.TakeoverDetector.InputTag;
        PInvoke.SendInput(inputs, sizeof(INPUT));
    }
}

public enum MediaKey { PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute }
