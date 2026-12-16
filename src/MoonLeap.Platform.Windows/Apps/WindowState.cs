using System.Diagnostics;
using System.Runtime.InteropServices;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using MoonLeap.Platform.Windows.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>NoWindow: nothing to act on. Denied: the app runs as administrator. NoEffect: the app ignored the request.</summary>
public enum WindowOutcome { Done, AlreadyDone, NoWindow, Denied, NoEffect }

/// <summary>
/// Maximize, minimize ("hide"), restore and full screen. Minimize never uses SW_HIDE or cloaking: a minimised window keeps its taskbar button,
/// so it can always be brought back, even if MoonLeap never hears the "restore" command.
/// </summary>
public static class WindowState
{
    private const uint WmSysCommand = 0x0112;
    private const nuint ScMinimize = 0xF020, ScMaximize = 0xF030, ScRestore = 0xF120;
    private const int ErrorAccessDenied = 5;
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc" };

    public static Task<WindowOutcome> ApplyAsync(AppEntry app, CommandVerb verb) => Task.Run(() => Apply(AppWindows.Of(app.Id), verb));

    /// <summary>"minimize this window": the window in front, unless that is the desktop or taskbar.</summary>
    public static Task<WindowOutcome> ApplyToForegroundAsync(CommandVerb verb) => Task.Run(() =>
        ForegroundWindow() is { IsNull: false } hwnd ? Apply([hwnd], verb) : WindowOutcome.NoWindow);

    internal static HWND ForegroundWindow() => PInvoke.GetForegroundWindow() is { IsNull: false } h && !IsShell(h) ? h : HWND.Null;

    private static WindowOutcome Apply(List<HWND> windows, CommandVerb verb)
    {
        if (windows.Count == 0) return WindowOutcome.NoWindow;
        // Minimising covers every window of the app; the other changes are about the one in front.
        var targets = verb == CommandVerb.Minimize ? windows : windows.GetRange(0, 1);
        var outcomes = targets.Select(w => ApplyTo(w, verb)).ToList();
        if (outcomes.Contains(WindowOutcome.Done)) return WindowOutcome.Done;
        if (outcomes.Contains(WindowOutcome.Denied)) return WindowOutcome.Denied;
        if (outcomes.Contains(WindowOutcome.NoEffect)) return WindowOutcome.NoEffect;
        return WindowOutcome.AlreadyDone;
    }

    private static WindowOutcome ApplyTo(HWND h, CommandVerb verb) => verb switch
    {
        CommandVerb.Minimize => Minimize(h),
        CommandVerb.Maximize => Maximize(h),
        CommandVerb.Restore => Restore(h),
        CommandVerb.Shrink => PInvoke.IsZoomed(h) && !PInvoke.IsIconic(h) ? Restore(h) : Minimize(h), // "make it smaller"
        CommandVerb.FullScreen => FullScreen(h),
        _ => WindowOutcome.NoEffect,
    };

    private static WindowOutcome Minimize(HWND h)
    {
        if (PInvoke.IsIconic(h)) return WindowOutcome.AlreadyDone;
        // The window in front gives focus to the next one; a background window is minimised without taking focus.
        var cmd = PInvoke.IsHungAppWindow(h) ? SHOW_WINDOW_CMD.SW_FORCEMINIMIZE
            : PInvoke.GetForegroundWindow() == h ? SHOW_WINDOW_CMD.SW_MINIMIZE : SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE;
        return Change(h, cmd, ScMinimize, () => PInvoke.IsIconic(h));
    }

    private static WindowOutcome Maximize(HWND h)
    {
        if (PInvoke.IsZoomed(h) && !PInvoke.IsIconic(h)) return WindowOutcome.AlreadyDone;
        var result = Change(h, SHOW_WINDOW_CMD.SW_MAXIMIZE, ScMaximize, () => PInvoke.IsZoomed(h) && !PInvoke.IsIconic(h));
        if (result == WindowOutcome.Done) WindowFocuser.FocusWindow(h);
        return result;
    }

    private static WindowOutcome Restore(HWND h)
    {
        bool changes = PInvoke.IsIconic(h) || PInvoke.IsZoomed(h);
        // A maximised window that was minimised comes back maximised; "restore" on a normal window just brings it forward.
        var result = changes ? Change(h, SHOW_WINDOW_CMD.SW_RESTORE, ScRestore, () => !PInvoke.IsIconic(h)) : WindowOutcome.AlreadyDone;
        if (result is WindowOutcome.Done or WindowOutcome.AlreadyDone) WindowFocuser.FocusWindow(h);
        return result;
    }

    /// <summary>
    /// Windows has no full-screen show state. Browsers have F11, Store apps have Win+Shift+Enter, and everything else
    /// (games, editors) is maximised: stripping a window's frame by force would lose the user's window size.
    /// </summary>
    private static WindowOutcome FullScreen(HWND h)
    {
        if (CoversMonitor(h)) return WindowOutcome.AlreadyDone;
        if (!WindowFocuser.FocusWindow(h)) return WindowOutcome.NoEffect;
        Thread.Sleep(150);

        var process = ProcessNameOf(h);
        if (process is not null && Browsers.Contains(process) && KeyboardInjector.ForegroundProcessName() is { } front && Browsers.Contains(front))
            KeyboardInjector.Tap(VIRTUAL_KEY.VK_F11);
        else if (process is "ApplicationFrameHost" && PInvoke.GetForegroundWindow() == h)
            KeyboardInjector.WinShiftEnter();
        else
            return Maximize(h);

        return WaitFor(() => CoversMonitor(h), 1200) ? WindowOutcome.Done : WindowOutcome.NoEffect;
    }

    /// <summary>ShowWindow first; if the app ignores it, the same request as its caption button.</summary>
    private static WindowOutcome Change(HWND h, SHOW_WINDOW_CMD cmd, nuint syscommand, Func<bool> reached)
    {
        PInvoke.ShowWindow(h, cmd);
        if (WaitFor(reached, 350)) return WindowOutcome.Done;

        if (!PInvoke.PostMessage(h, WmSysCommand, syscommand, 0) && Marshal.GetLastWin32Error() == ErrorAccessDenied) return WindowOutcome.Denied;
        return WaitFor(reached, 700) ? WindowOutcome.Done : WindowOutcome.NoEffect;
    }

    private static bool WaitFor(Func<bool> condition, int milliseconds)
    {
        var deadline = Stopwatch.GetTimestamp() + milliseconds * Stopwatch.Frequency / 1000;
        do
        {
            if (condition()) return true;
            Thread.Sleep(40);
        } while (Stopwatch.GetTimestamp() < deadline);
        return condition();
    }

    /// <summary>True when the window fills the whole monitor, taskbar included. Compared with the monitor, not the work area, or maximised windows would count.</summary>
    private static unsafe bool CoversMonitor(HWND h)
    {
        if (PInvoke.IsIconic(h) || !PInvoke.GetWindowRect(h, out var r)) return false;
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(PInvoke.MonitorFromWindow(h, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST), ref info)) return false;
        return r.left <= info.rcMonitor.left && r.top <= info.rcMonitor.top && r.right >= info.rcMonitor.right && r.bottom >= info.rcMonitor.bottom;
    }

    private static unsafe string? ProcessNameOf(HWND h)
    {
        uint pid = 0;
        PInvoke.GetWindowThreadProcessId(h, &pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception) { return null; }
    }

    /// <summary>The desktop, taskbar and similar shell windows are not something a user means by "this window".</summary>
    private static unsafe bool IsShell(HWND h)
    {
        Span<char> name = stackalloc char[64];
        int length = PInvoke.GetClassName(h, name);
        return name[..length] is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }
}
