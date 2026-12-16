using System.Diagnostics;
using System.Runtime.InteropServices;
using MoonLeap.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Apps;

/// <param name="WindowsLeft">Windows still open after asking nicely (the app may be asking to save, or be frozen).</param>
/// <param name="BackgroundProcesses">Processes still alive after every window closed (tray or background services).</param>
/// <param name="AccessDenied">The app runs with higher rights, so Windows blocked the close request.</param>
/// <param name="Hung">A window is not responding.</param>
/// <param name="NotFound">No running process matched the app, so nothing was asked to close.</param>
public readonly record struct CloseResult(int WindowsLeft, int BackgroundProcesses, bool AccessDenied, bool Hung, bool NotFound = false);

/// <param name="Supported">False for targets that must never be force closed (the Windows shell).</param>
/// <param name="Ended">Processes that were running and are gone now.</param>
/// <param name="Survivors">Processes still running after the attempt.</param>
/// <param name="AccessDenied">Windows refused to end a process (it runs with higher rights than MoonLeap).</param>
public readonly record struct ForceKillResult(bool Supported, int Ended, int Survivors, bool AccessDenied);

public static class WindowCloser
{
    private const uint WmClose = 0x0010;
    private const int ErrorAccessDenied = 5;

    /// <summary>Ids that start with this list several process names, separated by '|'.</summary>
    public const string GroupPrefix = "procs:";

    /// <summary>Windows tools whose catalog id is an app-model id, not a process name.</summary>
    internal static readonly Dictionary<string, string> ProcessHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Task Manager"] = "Taskmgr",
    };

    private static string[] NamesOf(string id) =>
        (id.StartsWith(GroupPrefix, StringComparison.Ordinal) ? id[GroupPrefix.Length..].Split('|') : [id])
            .Where(n => !SharedProcesses.IsShared(n)).ToArray();

    /// <summary>Step 1 of closing: ask every top-level window to close, so the app can save and exit by itself.</summary>
    public static async Task<CloseResult> CloseAsync(string id, TimeSpan wait, string? displayName = null)
    {
        if (id == ExplorerWindows.Id) return new(await CloseExplorerWindowsAsync(wait), 0, false, false);
        if (StoreWindows.TryParse(id, out var storeWindow)) return new(await CloseStoreWindowAsync(storeWindow, wait), 0, false, false);

        var names = NamesOf(id);
        using var procs = AppProcesses.OfNames(names);
        if (procs.IsEmpty && displayName is not null && ProcessHints.TryGetValue(displayName, out var hinted))
            return await CloseAsync(hinted, wait, null);
        if (procs.IsEmpty) return new(0, 0, false, false, NotFound: true);

        bool denied = false, hung = false;
        var pids = procs.Pids;
        foreach (var hwnd in Windows(pids, MainWindowsOnly))
        {
            hung |= PInvoke.IsHungAppWindow(hwnd);
            if (!PInvoke.PostMessage(hwnd, WmClose, 0, 0) && Marshal.GetLastWin32Error() == ErrorAccessDenied) denied = true;
        }

        int windowsLeft = await WaitForWindowsToCloseAsync(pids, wait);
        if (windowsLeft > 0) return new(windowsLeft, 0, denied, hung);

        return new(0, await procs.WaitForExitAsync(TimeSpan.FromSeconds(1.5)), denied, hung); // the process may need a moment after its last window
    }

    /// <summary>Step 2 for "quit": ask hidden windows (tray icons, message windows) to close too. Returns processes still alive.</summary>
    public static async Task<int> EndBackgroundAsync(string id, TimeSpan wait)
    {
        if (id == ExplorerWindows.Id) return 0; // nothing runs in the background except the shell itself, which must stay
        using var procs = AppProcesses.OfNames(NamesOf(id));
        foreach (var hwnd in Windows(procs.Pids, AnyWindow)) PInvoke.PostMessage(hwnd, WmClose, 0, 0);
        return await procs.WaitForExitAsync(wait);
    }

    /// <summary>
    /// Last resort: terminates the app without letting it save. Callers must confirm with the user first.
    /// Processes are held by handle, so a reused process id can never be hit, and the result says what is really gone.
    /// </summary>
    public static ForceKillResult ForceKill(string id)
    {
        if (id == ExplorerWindows.Id) return new(false, 0, 0, false); // Explorer is the shell: never end it

        // A Store app's window belongs to the shared frame host (never touched); the app itself is the process behind it.
        Func<AppProcesses> find;
        if (StoreWindows.TryParse(id, out var frame))
        {
            uint appPid = StoreWindows.AppProcessId(frame);
            if (appPid == 0) return new(true, 0, 0, false);
            find = () => AppProcesses.OfPid(appPid);
        }
        else
        {
            var names = NamesOf(id);
            find = () => AppProcesses.OfNames(names);
        }

        int ended = 0, denied = 0, survivors = 0;
        // A second pass catches anything the first round's processes started or restarted on their way out.
        for (int round = 0; round < 3; round++)
        {
            using var procs = find();
            int before = procs.Pids.Count;
            if (before == 0) break;
            denied = procs.Terminate();
            survivors = procs.WaitForExitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            ended += before - survivors;
            if (survivors > 0) break; // refused or stuck: retrying will not change that
        }
        return new(true, ended, survivors, denied > 0);
    }

    /// <summary>The processes of an app, by id (a Store app's frame is not one of them: it belongs to the frame host).</summary>
    internal static HashSet<uint> PidsOf(string id)
    {
        using var procs = AppProcesses.OfNames(NamesOf(id));
        return procs.Pids;
    }

    /// <summary>Top-level windows of the app (used to bring a running app to the front).</summary>
    internal static List<HWND> VisibleWindowsOf(string id)
    {
        if (id == ExplorerWindows.Id) return ExplorerWindows.Enumerate();
        using var procs = AppProcesses.OfNames(NamesOf(id));
        return Windows(procs.Pids, MainWindowsOnly);
    }

    private static async Task<int> CloseExplorerWindowsAsync(TimeSpan wait)
    {
        foreach (var hwnd in ExplorerWindows.Enumerate()) PInvoke.PostMessage(hwnd, WmClose, 0, 0);
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            if (ExplorerWindows.Enumerate().Count == 0) return 0;
            await Task.Delay(100);
        }
        return ExplorerWindows.Enumerate().Count;
    }

    private static async Task<int> CloseStoreWindowAsync(HWND window, TimeSpan wait)
    {
        PInvoke.PostMessage(window, WmClose, 0, 0);
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            if (!StoreWindows.IsOnScreen(window)) return 0;
            await Task.Delay(100);
        }
        return 1;
    }

    private static async Task<int> WaitForWindowsToCloseAsync(HashSet<uint> pids, TimeSpan wait)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            if (Windows(pids, MainWindowsOnly).Count == 0) return 0;
            await Task.Delay(100);
        }
        return Windows(pids, MainWindowsOnly).Count;
    }

    private static bool AnyWindow(HWND hwnd) => true;

    /// <summary>
    /// The windows a user would click the X on: visible, not a tool palette, and not a pop-up owned by another visible window
    /// (tooltips, menus and dialogs close with their owner, and must not be mistaken for an app that refused to close).
    /// </summary>
    private static bool MainWindowsOnly(HWND hwnd)
    {
        if (!PInvoke.IsWindowVisible(hwnd)) return false;
        var owner = PInvoke.GetWindow(hwnd, GET_WINDOW_CMD.GW_OWNER);
        if (!owner.IsNull && PInvoke.IsWindowVisible(owner)) return false;
        var style = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return (style & WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) == 0 || (style & WINDOW_EX_STYLE.WS_EX_APPWINDOW) != 0;
    }

    private static unsafe List<HWND> Windows(HashSet<uint> pids, Func<HWND, bool> accept)
    {
        var found = new List<HWND>();
        if (pids.Count == 0) return found;
        PInvoke.EnumWindows((hwnd, _) =>
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(hwnd, &pid);
            if (pids.Contains(pid) && accept(hwnd)) found.Add(hwnd);
            return true;
        }, 0);
        return found;
    }
}
