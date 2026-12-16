using System.Diagnostics;
using System.Runtime.InteropServices;
using MoonLeap.Core.Nlu;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace MoonLeap.Platform.Windows.Apps;

public static class SettingsLauncher
{
    private const uint WmClose = 0x0010;
    private const int ErrorAccessDenied = 5;

    /// <summary>Opens an allowlisted settings page or system tool through the shell.</summary>
    public static void Open(SettingsTarget target)
    {
        var psi = new ProcessStartInfo(target.FileName) { UseShellExecute = true };
        if (target.Arguments is not null) psi.Arguments = target.Arguments;
        Process.Start(psi)?.Dispose();
    }

    /// <param name="Found">Visible windows titled like the target.</param>
    /// <param name="Denied">Windows refused the close request (the tool runs as administrator and MoonLeap does not).</param>
    /// <param name="Remaining">Windows still open after asking.</param>
    public readonly record struct SettingsCloseResult(int Found, bool Denied, int Remaining);

    /// <summary>Asks every visible window titled like the target to close (WM_CLOSE, so nothing is killed), then checks they went away.</summary>
    public static Task<SettingsCloseResult> CloseAsync(SettingsTarget target) => CloseWindowsTitledAsync(target.WindowTitle);

    public static async Task<SettingsCloseResult> CloseWindowsTitledAsync(string title)
    {
        var windows = FindWindows(title);
        bool denied = false;
        foreach (var hwnd in windows)
            if (!PInvoke.PostMessage(hwnd, WmClose, 0, 0) && Marshal.GetLastWin32Error() == ErrorAccessDenied) denied = true;
        if (windows.Count == 0 || denied) return new(windows.Count, denied, windows.Count);

        int remaining = windows.Count;
        for (int i = 0; i < 15 && remaining > 0; i++)
        {
            await Task.Delay(100);
            remaining = FindWindows(title).Count;
        }
        return new(windows.Count, false, remaining);
    }

    private static List<HWND> FindWindows(string title)
    {
        var windows = new List<HWND>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            if (!PInvoke.IsWindowVisible(hwnd)) return true;
            Span<char> buffer = stackalloc char[256];
            int length = PInvoke.GetWindowText(hwnd, buffer);
            if (length > 0 && buffer[..length].Equals(title, StringComparison.OrdinalIgnoreCase)) windows.Add(hwnd);
            return true;
        }, 0);
        return windows;
    }
}
