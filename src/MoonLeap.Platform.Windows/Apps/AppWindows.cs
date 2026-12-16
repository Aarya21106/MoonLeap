using Windows.Win32.Foundation;

namespace MoonLeap.Platform.Windows.Apps;

public static unsafe class AppWindows
{
    /// <summary>The app's top-level windows, topmost first. Includes windows on other virtual desktops and minimised ones.</summary>
    internal static List<HWND> Of(string appId)
    {
        if (StoreWindows.TryParse(appId, out var store)) return [store];
        var own = WindowCloser.VisibleWindowsOf(appId);
        // A Store app's own window is hidden behind the frame the user actually sees: act on the frame.
        var frames = StoreWindows.FramesOf(PackagesOf(WindowCloser.PidsOf(appId)));
        return frames.Count == 0 ? own : [.. frames, .. own.Where(w => !frames.Contains(w))];
    }

    private static IEnumerable<string> PackagesOf(IEnumerable<uint> pids) =>
        pids.Select(pid => RunningApps.PackageOf(ProcessInspector.ImagePath(pid))).OfType<string>().Distinct();

    /// <summary>Window handles of a running app, for moving between virtual desktops.</summary>
    public static List<nint> HandlesOf(string appId) => Of(appId).Select(h => (nint)h.Value).ToList();

    /// <summary>The window in front, or null when that is the desktop or taskbar.</summary>
    public static nint? Foreground() => WindowState.ForegroundWindow() is { IsNull: false } h ? (nint)h.Value : null;
}
