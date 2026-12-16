using Windows.Win32;
using Windows.Win32.Foundation;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// File Explorer windows. They belong to explorer.exe, which is also the taskbar and desktop, so the app is handled by
/// its windows (class CabinetWClass) and the process itself is never closed or killed.
/// </summary>
internal static class ExplorerWindows
{
    public const string Id = "explorerwin:";

    public static unsafe List<HWND> Enumerate()
    {
        var windows = new List<HWND>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            if (!PInvoke.IsWindowVisible(hwnd)) return true;
            Span<char> name = stackalloc char[32];
            int length = PInvoke.GetClassName(hwnd, name);
            if (length > 0 && name[..length] is "CabinetWClass" or "ExploreWClass") windows.Add(hwnd);
            return true;
        }, 0);
        return windows;
    }
}
