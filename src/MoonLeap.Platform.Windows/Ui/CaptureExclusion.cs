using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// MoonLeap's own overlays (the notch, the companion) never show up in screenshots or screen recordings (WDA_EXCLUDEFROMCAPTURE,
/// Windows 10 2004+), so the screen a brain sees is the user's, and they are skipped when the screen is read.
/// </summary>
internal static class CaptureExclusion
{
    private const uint WdaExcludeFromCapture = 0x11;
    private static readonly HashSet<string> OwnClasses = new(StringComparer.Ordinal) { "MoonLeapNotchWindow", "MoonLeapCompanionWindow" };

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    public static void Apply(nint hwnd)
    {
        try { if (hwnd != 0) SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture); }
        catch (Exception) { /* an older Windows: the overlay is simply captured */ }
    }

    /// <summary>Whether a window class is one of MoonLeap's own overlays.</summary>
    public static bool IsOwnClass(string className) => OwnClasses.Contains(className);
}
