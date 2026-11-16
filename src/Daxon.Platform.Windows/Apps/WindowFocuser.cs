using Daxon.Core.Apps;
using Daxon.Platform.Windows.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Daxon.Platform.Windows.Apps;

public static class WindowFocuser
{
    /// <summary>Brings a running app's window to the front, restoring it if minimised. Returns false if it has no window.</summary>
    public static bool Focus(AppEntry running) => AppWindows.Of(running.Id) is { Count: > 0 } windows && FocusWindow(windows[0]);

    internal static bool FocusWindow(HWND target)
    {
        if (PInvoke.IsIconic(target)) PInvoke.ShowWindow(target, SHOW_WINDOW_CMD.SW_RESTORE);
        if (PInvoke.SetForegroundWindow(target)) return true;

        KeyboardInjector.TapAlt(); // Windows lets a process take focus right after it has sent input
        return PInvoke.SetForegroundWindow(target);
    }
}
