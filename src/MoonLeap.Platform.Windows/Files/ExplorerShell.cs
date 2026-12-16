using System.Runtime.InteropServices;
using MoonLeap.Platform.Windows.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using static MoonLeap.Platform.Windows.Files.ShellInterop;

namespace MoonLeap.Platform.Windows.Files;

/// <summary>One File Explorer window as the shell itself describes it.</summary>
/// <param name="Url">What the shell reports: file:///C:/Users/... for a real folder, ::{GUID} style for This PC, Quick access and the Recycle Bin.</param>
/// <param name="Path">The folder on disk, or null when the window shows a virtual place.</param>
/// <param name="Selected">The first selected item, or null when nothing is selected (focus alone does not count).</param>
internal sealed record ExplorerView(nint Window, string? Url, string? Path, string? Selected)
{
    public bool IsVirtual => Path is null;
}

/// <summary>Reads the open Explorer windows from IShellWindows, the list Explorer itself keeps. Nothing here clicks or types into a window.</summary>
internal static unsafe class ExplorerShell
{
    // CLSID_ShellWindows and IID_IShellWindows differ; IWebBrowser2, IServiceProvider and the shell browser/view chain follow.
    private static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid IidShellWindows = new("85CB6900-4D95-11CF-960C-0080C7F4EE85");
    private static readonly Guid IidWebBrowser2 = new("D30C1661-CDAF-11D0-8A3E-00C04FC9E26E");
    private static readonly Guid IidServiceProvider = new("6D5140C1-7436-11CE-8034-00AA006009FA");
    private static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static readonly Guid IidFolderView = new("CDE725B0-CCC9-4519-917E-325D72FAB4CE");
    private static readonly Guid IidShellItemArray = new("B63EA76D-1F85-456F-A19C-48159EFA858B");

    /// <summary>
    /// Explorer windows, front one first: the window in focus, then the rest in Z-order with windows on other desktops last.
    /// Empty when none is open; null when the shell did not answer in time.
    /// </summary>
    public static IReadOnlyList<ExplorerView>? Windows(bool withSelection) => OnShellThread(() => Read(withSelection));

    private static IReadOnlyList<ExplorerView> Read(bool withSelection)
    {
        var cabinets = ExplorerWindows.Enumerate();
        if (cabinets.Count == 0) return [];

        nint shell;
        var clsid = ClsidShellWindows; var iid = IidShellWindows;
        if (CoCreateInstance(&clsid, 0, ClsctxAll, &iid, &shell) < 0) return [];

        var open = cabinets.Select(c => (nint)c.Value).ToHashSet();
        var entries = new List<(nint Window, nint Browser, string? Url)>();
        try
        {
            int count = 0;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(shell, 7))(shell, &count) < 0) return [];
            for (int i = 0; i < count; i++)
            {
                var index = new Variant { Vt = VtI4, Data = i };
                nint dispatch;
                if (((delegate* unmanaged[Stdcall]<nint, Variant, nint*, int>)Slot(shell, 8))(shell, index, &dispatch) < 0 || dispatch == 0) continue;
                var browser = Query(dispatch, IidWebBrowser2);
                Release(dispatch);
                if (browser == 0) continue;

                long hwnd = 0;
                nint bstr = 0;
                bool ok = ((delegate* unmanaged[Stdcall]<nint, long*, int>)Slot(browser, 37))(browser, &hwnd) >= 0
                    && ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(browser, 30))(browser, &bstr) >= 0;
                string? url = null;
                if (bstr != 0) { url = Marshal.PtrToStringBSTR(bstr); SysFreeString(bstr); }
                nint owner = (nint)hwnd;
                if (!ok || !open.Contains(owner)) { Release(browser); continue; } // file dialogs and old browser windows
                entries.Add((owner, browser, url));
            }

            var views = new List<ExplorerView>();
            foreach (var window in Ordered(cabinets))
            {
                var tabs = entries.Where(e => e.Window == (nint)window.Value).ToList();
                if (tabs.Count == 0) continue;
                var shown = tabs.Count == 1 ? tabs[0] : tabs.FirstOrDefault(t => IsActiveTab(t.Browser)) is { Browser: not 0 } active ? active : tabs[0];
                string? path = PathOf(shown.Url);
                views.Add(new((nint)window.Value, shown.Url, path, withSelection ? SelectedPath(shown.Browser) : null));
            }
            return views;
        }
        finally
        {
            foreach (var e in entries) Release(e.Browser);
            Release(shell);
        }
    }

    private static IEnumerable<HWND> Ordered(List<HWND> inZOrder)
    {
        var front = PInvoke.GetForegroundWindow();
        return inZOrder.OrderBy(h => h == front ? 0 : StoreWindows.IsOnScreen(h) ? 1 : 2); // stable: Z-order is kept inside each group
    }

    /// <summary>With tabs, one top-level window has several browsers. The active one is the one whose tab window is showing.</summary>
    private static bool IsActiveTab(nint browser)
    {
        var sb = ShellBrowserOf(browser);
        if (sb == 0) return false;
        try
        {
            nint tab;
            // IOleWindow.GetWindow is slot 3.
            return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sb, 3))(sb, &tab) >= 0 && PInvoke.IsWindowVisible(new HWND(tab));
        }
        finally { Release(sb); }
    }

    private static nint ShellBrowserOf(nint browser)
    {
        var provider = Query(browser, IidServiceProvider);
        if (provider == 0) return 0;
        try
        {
            var sid = SidTopLevelBrowser; var iid = IidShellBrowser; nint sb;
            return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(provider, 3))(provider, &sid, &iid, &sb) >= 0 ? sb : 0;
        }
        finally { Release(provider); }
    }

    /// <summary>The first selected item. IFolderView.ItemCount with the selection flag says whether anything is really selected: Explorer often focuses the first row when nothing is.</summary>
    private static string? SelectedPath(nint browser)
    {
        var sb = ShellBrowserOf(browser);
        if (sb == 0) return null;
        nint view = 0, folderView = 0, array = 0, item = 0;
        try
        {
            // IShellBrowser.QueryActiveShellView is slot 15.
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sb, 15))(sb, &view) < 0 || view == 0) return null;
            folderView = Query(view, IidFolderView);
            if (folderView == 0) return null;

            int selected = 0;
            if (((delegate* unmanaged[Stdcall]<nint, uint, int*, int>)Slot(folderView, 7))(folderView, SvgioSelection, &selected) < 0 || selected <= 0) return null;
            var arrayIid = IidShellItemArray;
            if (((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(folderView, 8))(folderView, SvgioSelection, &arrayIid, &array) < 0 || array == 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(array, 8))(array, 0, &item) < 0 || item == 0) return null;

            nint name;
            return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(item, 5))(item, SigdnFileSysPath, &name) >= 0 ? TakeString(name) : null;
        }
        finally { Release(item); Release(array); Release(folderView); Release(view); Release(sb); }
    }

    /// <summary>A folder on disk from the shell's URL, or null for This PC, Quick access, the Recycle Bin and the like.</summary>
    internal static string? PathOf(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var path = new Uri(url).LocalPath;
            bool rooted = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' || path.StartsWith(@"\\", StringComparison.Ordinal);
            return rooted && Directory.Exists(path) ? path : null;
        }
        catch (UriFormatException) { return null; }
    }
}
