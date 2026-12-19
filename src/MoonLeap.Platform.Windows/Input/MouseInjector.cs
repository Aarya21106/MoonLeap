using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>
/// Synthetic mouse clicks and wheel turns at a screen point (physical pixels). Every move, button and wheel event of one action goes in
/// a single SendInput batch, so Windows routes them in order and nothing the user does can land in between.
/// </summary>
public static unsafe class MouseInjector
{
    private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77, SmCxVirtualScreen = 78, SmCyVirtualScreen = 79;
    private const int WheelDelta = 120;

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    /// <summary>Moves the pointer to (x, y) and clicks there (left, right or double). The pointer stays where it clicked.</summary>
    public static void Click(int x, int y, bool right = false, bool twice = false)
    {
        var down = right ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN;
        var up = right ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTUP : MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP;
        var inputs = new List<INPUT> { MoveTo(x, y), Button(down), Button(up) };
        if (twice) { inputs.Add(Button(down)); inputs.Add(Button(up)); }
        Send([.. inputs]);
    }

    /// <summary>
    /// Turns the wheel <paramref name="notches"/> clicks at (x, y): the window under that point scrolls. Up and left are positive.
    /// The pointer goes back where it was in the same batch, so the user barely sees it move.
    /// </summary>
    public static void Wheel(int x, int y, int notches, bool horizontal = false)
    {
        if (notches == 0) return;
        PInvoke.GetCursorPos(out var was);
        var wheel = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        wheel.Anonymous.mi.dwFlags = horizontal ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_HWHEEL : MOUSE_EVENT_FLAGS.MOUSEEVENTF_WHEEL;
        // Horizontal wheel: positive is right, so the sign flips to keep "left is positive" for both.
        wheel.Anonymous.mi.mouseData = unchecked((uint)((horizontal ? -notches : notches) * WheelDelta));
        Send(MoveTo(x, y), wheel, MoveTo(was.X, was.Y));
    }

    private static INPUT MoveTo(int x, int y)
    {
        int left = GetSystemMetrics(SmXVirtualScreen), top = GetSystemMetrics(SmYVirtualScreen);
        int width = Math.Max(2, GetSystemMetrics(SmCxVirtualScreen)), height = Math.Max(2, GetSystemMetrics(SmCyVirtualScreen));
        var i = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        i.Anonymous.mi.dx = (int)Math.Round((x - left) * 65535.0 / (width - 1));
        i.Anonymous.mi.dy = (int)Math.Round((y - top) * 65535.0 / (height - 1));
        i.Anonymous.mi.dwFlags = MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE | MOUSE_EVENT_FLAGS.MOUSEEVENTF_ABSOLUTE | MOUSE_EVENT_FLAGS.MOUSEEVENTF_VIRTUALDESK;
        return i;
    }

    private static INPUT Button(MOUSE_EVENT_FLAGS flags)
    {
        var i = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        i.Anonymous.mi.dwFlags = flags;
        return i;
    }

    // Tagged with MoonLeap's marker so the hooks ignore it (see TakeoverDetector).
    private static void Send(params INPUT[] inputs)
    {
        for (int i = 0; i < inputs.Length; i++) inputs[i].Anonymous.mi.dwExtraInfo = MoonLeap.Core.Agent.TakeoverDetector.InputTag;
        PInvoke.SendInput(inputs, sizeof(INPUT));
    }
}
