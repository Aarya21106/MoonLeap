using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace MoonLeap.Platform.Windows.Apps;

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

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> s_userModelIds = new();

    /// <summary>
    /// The on-screen frames of the Store apps whose package any of these processes run from. A Store app keeps a hidden (cloaked) window of its own,
    /// or none at all; what the user sees, and what can be focused, minimised or moved, is a frame owned by the frame host. Windows records which app
    /// a frame shows in its property store, and the process's package folder names the same package, so no title is compared.
    /// </summary>
    public static List<HWND> FramesOf(IEnumerable<string> packages)
    {
        var wanted = packages.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return [];
        return Enumerate().Where(f => PackageOf(f.Window) is { } package && wanted.Contains(package)).Select(f => f.Window).ToList();
    }

    /// <summary>"Microsoft.WindowsCalculator" for a frame whose app id is "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App".</summary>
    public static string? PackageOf(HWND frame) => UserModelId(frame) is { } id && id.IndexOf('_') is var cut and > 0 ? id[..cut] : null;

    /// <summary>The Application User Model ID of the app a frame window shows (the same id the app has in the Start menu), or null when Windows does not say.</summary>
    public static unsafe string? UserModelId(HWND frame)
    {
        long key = (long)frame.Value;
        if (s_userModelIds.TryGetValue(key, out var cached)) return cached;

        var id = Files.ShellInterop.OnShellThread<string>(() =>
        {
            var iidPropertyStore = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            nint store;
            if (Files.ShellInterop.SHGetPropertyStoreForWindow((nint)frame.Value, &iidPropertyStore, &store) < 0 || store == 0) return "";
            try
            {
                // PKEY_AppUserModel_ID: {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}, 5. IPropertyStore::GetValue is slot 5.
                Span<byte> propertyKey = stackalloc byte[20];
                new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3").TryWriteBytes(propertyKey);
                BitConverter.TryWriteBytes(propertyKey[16..], 5u);
                byte* value = stackalloc byte[24]; // PROPVARIANT
                new Span<byte>(value, 24).Clear();
                fixed (byte* pkey = propertyKey)
                {
                    if (((delegate* unmanaged[Stdcall]<nint, byte*, byte*, int>)Files.ShellInterop.Slot(store, 5))(store, pkey, value) < 0) return "";
                }
                try { return *(ushort*)value == 31 /* VT_LPWSTR */ ? System.Runtime.InteropServices.Marshal.PtrToStringUni(*(nint*)(value + 8)) ?? "" : ""; }
                finally { Files.ShellInterop.PropVariantClear(value); }
            }
            finally { Files.ShellInterop.Release(store); }
        });
        if (string.IsNullOrEmpty(id)) return null;
        s_userModelIds[key] = id;
        return id;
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
