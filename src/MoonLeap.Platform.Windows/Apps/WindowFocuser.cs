using MoonLeap.Core.Apps;
using MoonLeap.Platform.Windows.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>NoWindow: the app has nothing to bring forward. Blocked: it has a window but Windows would not put it in front.</summary>
public enum FocusResult { Done, NoWindow, Blocked }

public static class WindowFocuser
{
    /// <summary>Brings a running app's window to the front, restoring it if minimised. Done only when that window really is in front afterwards.</summary>
    public static FocusResult Focus(AppEntry running)
    {
        var windows = AppWindows.Of(running.Id);
        if (windows.Count == 0) return FocusResult.NoWindow;
        // A window on another virtual desktop is cloaked; try the ones on this desktop first, then fall back to the rest.
        foreach (var window in windows.OrderBy(w => IsCloaked(w) ? 1 : 0))
            if (FocusWindow(window)) return FocusResult.Done;
        return FocusResult.Blocked;
    }

    /// <summary>Brings one window (by handle) to the front, restoring it if minimised; true only when it is in front afterwards.</summary>
    public static bool FocusHandle(nint hwnd) => FocusWindow((HWND)hwnd);

    /// <summary>True only when the window is in front afterwards: SetForegroundWindow's own result says the call was accepted, not that focus moved.</summary>
    internal static bool FocusWindow(HWND target)
    {
        if (!PInvoke.IsWindow(target)) return false;
        if (PInvoke.IsIconic(target)) PInvoke.ShowWindow(target, SHOW_WINDOW_CMD.SW_RESTORE);

        if (PInvoke.SetForegroundWindow(target) && IsInFront(target, 250)) return true;

        // Windows only lets the process that owns the foreground window (or one that just sent input) change it.
        // Joining the foreground thread's input queue for a moment makes MoonLeap count as that process.
        if (TryWithAttachedInput(target) && IsInFront(target, 250)) return true;

        KeyboardInjector.TapAlt();
        PInvoke.SetForegroundWindow(target);
        return IsInFront(target, 400);
    }

    private static unsafe bool TryWithAttachedInput(HWND target)
    {
        var front = PInvoke.GetForegroundWindow();
        uint frontThread = front.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(front, null);
        uint targetThread = PInvoke.GetWindowThreadProcessId(target, null);
        uint ours = PInvoke.GetCurrentThreadId();

        var attached = new List<uint>();
        foreach (var thread in new[] { frontThread, targetThread }.Where(t => t != 0 && t != ours).Distinct())
            if (PInvoke.AttachThreadInput(ours, thread, true)) attached.Add(thread);
        try
        {
            PInvoke.BringWindowToTop(target);
            return PInvoke.SetForegroundWindow(target);
        }
        finally
        {
            foreach (var thread in attached) PInvoke.AttachThreadInput(ours, thread, false);
        }
    }

    /// <summary>Waits briefly: the switch is not instant, and a restored window takes a moment to be activated.</summary>
    private static bool IsInFront(HWND target, int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        do
        {
            if (SameWindow(PInvoke.GetForegroundWindow(), target)) return true;
            Thread.Sleep(25);
        } while (Environment.TickCount64 < deadline);
        return SameWindow(PInvoke.GetForegroundWindow(), target);
    }

    /// <summary>A pop-up owned by the app (a dialog, a menu) in front still means the app is in front.</summary>
    private static bool SameWindow(HWND front, HWND target) =>
        !front.IsNull && (front == target || PInvoke.GetAncestor(front, GET_ANCESTOR_FLAGS.GA_ROOTOWNER) == PInvoke.GetAncestor(target, GET_ANCESTOR_FLAGS.GA_ROOTOWNER));

    private static unsafe bool IsCloaked(HWND hwnd)
    {
        int cloaked = 0;
        PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
        return cloaked != 0;
    }
}
