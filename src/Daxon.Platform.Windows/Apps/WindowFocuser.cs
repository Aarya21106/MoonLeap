using Daxon.Core.Apps;
using Daxon.Platform.Windows.Input;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Daxon.Platform.Windows.Apps;

public static class WindowFocuser
{
    private const int SwRestore = 9;

    /// <summary>Brings a running app's window to the front, restoring it if minimised. Returns false if it has no window.</summary>
    public static bool Focus(AppEntry running)
    {
        HWND target;
        if (StoreWindows.TryParse(running.Id, out var store)) target = store;
        else if (WindowCloser.VisibleWindowsOf(running.Id) is { Count: > 0 } windows) target = windows[0];
        else return false;

        if (PInvoke.IsIconic(target)) PInvoke.ShowWindow(target, (global::Windows.Win32.UI.WindowsAndMessaging.SHOW_WINDOW_CMD)SwRestore);
        if (PInvoke.SetForegroundWindow(target)) return true;

        KeyboardInjector.TapAlt(); // Windows lets a process take focus right after it has sent input
        return PInvoke.SetForegroundWindow(target);
    }
}
