using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace Daxon.Platform.Windows.Apps;

/// <summary>
/// Store (UWP) apps show their window through ApplicationFrameHost, and the app's own process has no window.
/// The visible, non-cloaked frame windows are the apps that are actually on screen.
/// </summary>
internal static class StoreWindows
{
    public const string IdPrefix = "uwp:";

    public static unsafe string IdFor(HWND hwnd) => IdPrefix + (nint)hwnd.Value;

    public static bool TryParse(string id, out HWND hwnd)
    {
        hwnd = HWND.Null;
        if (!id.StartsWith(IdPrefix, StringComparison.Ordinal) || !long.TryParse(id.AsSpan(IdPrefix.Length), out var raw)) return false;
        hwnd = new HWND((nint)raw);
        return true;
    }

    /// <summary>True while the window is actually on screen (a closed Store app leaves a cloaked frame window behind).</summary>
    public static unsafe bool IsOnScreen(HWND hwnd)
    {
        if (!PInvoke.IsWindow(hwnd) || !PInvoke.IsWindowVisible(hwnd)) return false;
        int cloaked = 0;
        PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
        return cloaked == 0;
    }

    /// <summary>The process that actually runs the app behind a frame window (its CoreWindow child), or 0 if it is not found.</summary>
    public static unsafe uint AppProcessId(HWND frame)
    {
        uint frameOwner = 0;
        PInvoke.GetWindowThreadProcessId(frame, &frameOwner);
        uint framePid = frameOwner, found = 0;
        PInvoke.EnumChildWindows(frame, (child, _) =>
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(child, &pid);
            if (pid == 0 || pid == framePid) return true;
            found = pid;
            return false;
        }, 0);
        return found;
    }

    public static unsafe List<(HWND Window, string Title)> Enumerate()
    {
        var frameHostPids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("ApplicationFrameHost")) { frameHostPids.Add((uint)p.Id); p.Dispose(); }

        var found = new List<(HWND, string)>();
        if (frameHostPids.Count == 0) return found;

        PInvoke.EnumWindows((hwnd, _) =>
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(hwnd, &pid);
            if (!frameHostPids.Contains(pid) || !PInvoke.IsWindowVisible(hwnd)) return true;

            int cloaked = 0;
            PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
            if (cloaked != 0) return true; // suspended apps stay "visible" but cloaked

            int length = PInvoke.GetWindowTextLength(hwnd);
            if (length == 0) return true;
            Span<char> buffer = stackalloc char[length + 1];
            int read = PInvoke.GetWindowText(hwnd, buffer);
            if (read > 0) found.Add((hwnd, new string(buffer[..read])));
            return true;
        }, 0);
        return found;
    }
}
