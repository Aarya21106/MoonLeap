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

    /// <summary>Ctrl+Alt+/ : WhatsApp Web's own shortcut for its chat search.</summary>
    public static void CtrlAltSlash() => Send(
        Key(VIRTUAL_KEY.VK_CONTROL, false), Key(VIRTUAL_KEY.VK_MENU, false), Key(VIRTUAL_KEY.VK_OEM_2, false),
        Key(VIRTUAL_KEY.VK_OEM_2, true), Key(VIRTUAL_KEY.VK_MENU, true), Key(VIRTUAL_KEY.VK_CONTROL, true));

    /// <summary>A bare Alt tap, used so Windows allows a focus change.</summary>
    public static void TapAlt() => Send(Key(VIRTUAL_KEY.VK_MENU, false), Key(VIRTUAL_KEY.VK_MENU, true));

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

    private static INPUT Key(VIRTUAL_KEY vk, bool up)
    {
        var i = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        i.Anonymous.ki.wVk = vk;
        i.Anonymous.ki.dwFlags = up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0;
        return i;
    }

    private static INPUT Unicode(char c, bool up)
    {
        var i = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        i.Anonymous.ki.wScan = c;
        i.Anonymous.ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_UNICODE | (up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0);
        return i;
    }

    private static unsafe void Send(params INPUT[] inputs) => PInvoke.SendInput(inputs, sizeof(INPUT));
}
