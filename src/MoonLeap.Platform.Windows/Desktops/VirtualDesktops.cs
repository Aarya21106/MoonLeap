using System.Runtime.InteropServices;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Platform.Windows.Desktops;

public enum DesktopStatus { Done, AlreadyThere, Unsupported, NoSuchDesktop, AtEnd, LastDesktop, Failed }

/// <param name="Index">1-based number of the desktop that was reached or targeted.</param>
/// <param name="Moved">Windows confirmed on the target desktop (Move only).</param>
public readonly record struct DesktopResult(DesktopStatus Status, int Index = 0, int Count = 0, int Moved = 0, string? Detail = null);

/// <summary>
/// Virtual desktops through the shell's own service (the one Explorer uses), called in-process: no admin, no helper program, no Win+Ctrl keys.
/// The interface is undocumented and its layout changes between Windows builds, so <see cref="DesktopApi"/> picks the layout by build and every
/// returned object is checked before it is trusted. If the shell refuses, the answer is "Unsupported", never a guess.
/// </summary>
public static class VirtualDesktops
{
    /// <summary>Why this Windows build is not supported, or null if it is.</summary>
    public static string? UnsupportedReason => DesktopApi.Layout.For(Environment.OSVersion.Version) is null
        ? $"Windows build {Environment.OSVersion.Version.Build} is not supported" : null;

    /// <summary>Goes to a desktop; "new" creates one first. Windows opened afterwards land there.</summary>
    public static DesktopResult Go(DesktopTarget target) => OnSta(api => api.Go(target));

    /// <summary>Moves every window to a desktop (creating it for "new"), checks that they arrived, then switches there.</summary>
    public static DesktopResult Move(IReadOnlyList<nint> windows, DesktopTarget target) => OnSta(api => api.Move(windows, target));

    /// <summary>Which desktop the window is on and how many there are, 1-based; Index is 0 for a window pinned to all desktops.</summary>
    public static DesktopResult Where(nint window) => OnSta(api => api.Where(window));

    /// <summary>Removes a desktop. Its windows are not closed: they move to the desktop on its left (or on its right, for the first). The last desktop cannot be removed.</summary>
    public static DesktopResult Close(DesktopTarget target) => OnSta(api => api.Close(target));

    // The shell objects belong to an apartment and die when Explorer restarts, so each call opens them fresh on its own short-lived STA thread.
    private static DesktopResult OnSta(Func<DesktopApi, DesktopResult> action)
    {
        DesktopResult result = new(DesktopStatus.Failed, Detail: "timed out");
        var thread = new Thread(() =>
        {
            try
            {
                using var api = DesktopApi.Open();
                result = api is null
                    ? new(DesktopStatus.Unsupported, Detail: UnsupportedReason ?? "the Windows shell did not provide virtual desktops")
                    : action(api);
            }
            catch (Exception e) when (e is COMException or InvalidOperationException or InvalidCastException)
            {
                result = new(DesktopStatus.Failed, Detail: e.Message);
            }
        }) { IsBackground = true, Name = "MoonLeap virtual desktops" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(10)) ? result : new(DesktopStatus.Failed, Detail: "the Windows shell did not answer");
    }
}
