using System.Diagnostics;
using MoonLeap.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Diagnostics.ToolHelp;

namespace MoonLeap.Platform.Windows.Apps;

internal static class ProcessInspector
{
    /// <summary>All processes with their parent, from a Toolhelp snapshot (fast, no per-process access needed).</summary>
    public static unsafe List<ProcessNode> Snapshot()
    {
        var list = new List<ProcessNode>();
        var snap = PInvoke.CreateToolhelp32Snapshot(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);
        if (snap.IsNull || snap.Value == (void*)-1) return list;
        using var owned = new Microsoft.Win32.SafeHandles.SafeFileHandle(snap, ownsHandle: true);
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (bool ok = PInvoke.Process32FirstW(owned, ref entry); ok; ok = PInvoke.Process32NextW(owned, ref entry))
            {
                var exe = entry.szExeFile.ToString();
                var name = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
                list.Add(new ProcessNode(entry.th32ProcessID, entry.th32ParentProcessID, name));
            }
        }
        return list;
    }

    /// <summary>Processes that own at least one visible, non-cloaked top-level window.</summary>
    public static unsafe HashSet<uint> PidsWithVisibleWindow()
    {
        var pids = new HashSet<uint>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            if (!PInvoke.IsWindowVisible(hwnd)) return true;
            int cloaked = 0;
            PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
            if (cloaked != 0) return true;
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(hwnd, &pid);
            pids.Add(pid);
            return true;
        }, 0);
        return pids;
    }

    public static string? ImagePath(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.MainModule?.FileName; }
        catch (Exception) { return null; }
    }
}
