using System.Diagnostics;
using System.Runtime.InteropServices;
using Daxon.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Daxon.Platform.Windows.Apps;

/// <param name="WindowsLeft">Windows still open after asking nicely (the app may be asking to save, or be frozen).</param>
/// <param name="BackgroundProcesses">Processes still alive after every window closed (tray or background services).</param>
/// <param name="AccessDenied">The app runs with higher rights, so Windows blocked the close request.</param>
/// <param name="Hung">A window is not responding.</param>
/// <param name="NotFound">No running process matched the app, so nothing was asked to close.</param>
public readonly record struct CloseResult(int WindowsLeft, int BackgroundProcesses, bool AccessDenied, bool Hung, bool NotFound = false);

public static class WindowCloser
{
    private const uint WmClose = 0x0010;
    private const int ErrorAccessDenied = 5;

    /// <summary>Ids that start with this list several process names, separated by '|'.</summary>
    public const string GroupPrefix = "procs:";

    /// <summary>Windows tools whose catalog id is an app-model id, not a process name.</summary>
    private static readonly Dictionary<string, string> ProcessHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Task Manager"] = "Taskmgr",
    };

    private static string[] NamesOf(string id) =>
        (id.StartsWith(GroupPrefix, StringComparison.Ordinal) ? id[GroupPrefix.Length..].Split('|') : [id])
            .Where(n => !SharedProcesses.IsShared(n)).ToArray();

    /// <summary>Step 1 of closing: ask every visible window to close, so the app can save and exit by itself.</summary>
    public static async Task<CloseResult> CloseAsync(string id, TimeSpan wait, string? displayName = null)
    {
        if (id == ExplorerWindows.Id) return new(await CloseExplorerWindowsAsync(wait), 0, false, false);
        if (StoreWindows.TryParse(id, out var storeWindow)) return new(await CloseStoreWindowAsync(storeWindow, wait), 0, false, false);

        var names = NamesOf(id);
        var pids = AppPids(names);
        if (pids.Count == 0 && displayName is not null && ProcessHints.TryGetValue(displayName, out var hinted))
        {
            names = [hinted];
            pids = AppPids(names);
        }
        if (pids.Count == 0) return new(0, 0, false, false, NotFound: true);

        bool denied = false, hung = false;
        foreach (var hwnd in Windows(pids, visibleOnly: true))
        {
            hung |= PInvoke.IsHungAppWindow(hwnd);
            if (!PInvoke.PostMessage(hwnd, WmClose, 0, 0) && Marshal.GetLastWin32Error() == ErrorAccessDenied) denied = true;
        }

        int windowsLeft = await WaitForWindowsToCloseAsync(names, wait);
        if (windowsLeft > 0) return new(windowsLeft, 0, denied, hung);

        await Task.Delay(800); // let the process shut down after its last window closed
        return new(0, CountAlive(pids), denied, hung);
    }

    /// <summary>Step 2 for "quit": ask hidden windows (tray icons, message windows) to close too. Returns processes still alive.</summary>
    public static async Task<int> EndBackgroundAsync(string id, TimeSpan wait)
    {
        if (id == ExplorerWindows.Id) return 0; // nothing runs in the background except the shell itself, which must stay
        var names = NamesOf(id);
        var pids = AppPids(names);
        foreach (var hwnd in Windows(pids, visibleOnly: false)) PInvoke.PostMessage(hwnd, WmClose, 0, 0);

        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline && CountAlive(pids) > 0) await Task.Delay(150);
        return CountAlive(pids);
    }

    /// <summary>Last resort: terminates the app without letting it save. Callers must confirm with the user first.</summary>
    public static bool ForceKill(string id)
    {
        if (id == ExplorerWindows.Id || StoreWindows.TryParse(id, out _)) return false; // Explorer is the shell; Store apps share a frame host: the frame host is shared, so never kill it
        foreach (var name in NamesOf(id))
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(entireProcessTree: true); }
                catch (Exception) { /* already gone or access denied */ }
                finally { p.Dispose(); }
            }
        return true;
    }

    /// <summary>Visible top-level windows of the app (used to bring a running app to the front).</summary>
    internal static List<HWND> VisibleWindowsOf(string id) =>
        id == ExplorerWindows.Id ? ExplorerWindows.Enumerate() : Windows(AppPids(NamesOf(id)), visibleOnly: true);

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

    private static async Task<int> WaitForWindowsToCloseAsync(string[] names, TimeSpan wait)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            if (Windows(AppPids(names), visibleOnly: true).Count == 0) return 0;
            await Task.Delay(100);
        }
        return Windows(AppPids(names), visibleOnly: true).Count;
    }

    /// <summary>The app's known processes plus anything they started since (a launcher's game, for example).</summary>
    private static HashSet<uint> AppPids(IEnumerable<string> processNames)
    {
        var roots = PidsOf(processNames);
        return roots.Count == 0 ? roots : ProcessTree.WithDescendants(ProcessInspector.Snapshot(), roots);
    }

    private static HashSet<uint> PidsOf(IEnumerable<string> processNames)
    {
        var pids = new HashSet<uint>();
        foreach (var name in processNames)
            foreach (var p in Process.GetProcessesByName(name)) { pids.Add((uint)p.Id); p.Dispose(); }
        return pids;
    }

    private static int CountAlive(HashSet<uint> pids)
    {
        int alive = 0;
        foreach (var pid in pids)
        {
            try { using var p = Process.GetProcessById((int)pid); if (!p.HasExited) alive++; }
            catch (Exception) { /* gone */ }
        }
        return alive;
    }

    private static unsafe List<HWND> Windows(HashSet<uint> pids, bool visibleOnly)
    {
        var found = new List<HWND>();
        if (pids.Count == 0) return found;
        PInvoke.EnumWindows((hwnd, _) =>
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(hwnd, &pid);
            if (pids.Contains(pid) && (!visibleOnly || PInvoke.IsWindowVisible(hwnd))) found.Add(hwnd);
            return true;
        }, 0);
        return found;
    }
}
