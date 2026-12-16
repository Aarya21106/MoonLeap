using System.Runtime.InteropServices;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Platform.Windows.Desktops;

/// <summary>
/// Raw COM calls by vtable slot (no ComImport, so it works in a Native AOT build). Slot numbers count from IUnknown (0-2);
/// they were read from MScholtes/VirtualDesktop (MIT) and checked against the shell on real builds.
/// </summary>
internal sealed unsafe class DesktopApi : IDisposable
{
    /// <summary>The internal manager's IID and where CreateDesktop and RemoveDesktop sit, which depends on the Windows build.</summary>
    internal readonly record struct Layout(Guid ManagerIid, int Create, int Remove)
    {
        private static readonly Guid Win11Early = new("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E");
        private static readonly Guid Win11Late = new("53F5CA0B-158F-4124-900C-057158060B27");

        /// <summary>Windows 11 22H2 and later. Windows 10 and 21H2 differ in how methods take their arguments and are not supported.</summary>
        public static Layout? For(Version v) =>
            v.Major != 10 ? null
            : v.Build >= 26100 ? new(Win11Late, 11, 13)                       // 24H2, 25H2 and newer: one more method before CreateDesktop
            : v.Build >= 22632 ? new(Win11Late, 10, 12)                       // 23H2 insider builds
            : v.Build == 22631 ? new(v.Revision >= 3085 ? Win11Late : Win11Early, 10, 12)
            : v.Build == 22621 && v.Revision >= 2215 ? new(Win11Early, 10, 12)
            : null;
    }

    private static readonly Guid ClsidImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    private static readonly Guid IidServiceProvider = new("6D5140C1-7436-11CE-8034-00AA006009FA");
    private static readonly Guid ServiceManagerInternal = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    private static readonly Guid ServiceViewCollection = new("1841C6D7-4F9D-42C0-AF41-8747538F10E5");
    private static readonly Guid ClsidManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
    private static readonly Guid IidManager = new("A5CD92FF-29BE-454C-8D04-D82879FB3F1B");
    private static readonly Guid IidDesktop = new("3F07F4BE-B107-441A-AF0F-39D82529072C");

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);

    private readonly Layout _layout;
    private nint _manager, _views, _documented;

    private DesktopApi(Layout layout) => _layout = layout;

    /// <summary>Null when this Windows build is not supported or the shell does not answer.</summary>
    public static DesktopApi? Open()
    {
        if (Layout.For(Environment.OSVersion.Version) is not { } layout) return null;
        var api = new DesktopApi(layout);
        try
        {
            nint shell;
            var clsid = ClsidImmersiveShell; var iidProvider = IidServiceProvider;
            if (CoCreateInstance(&clsid, 0, 0x17, &iidProvider, &shell) < 0) { api.Dispose(); return null; }
            try
            {
                var managerService = ServiceManagerInternal; var managerIid = layout.ManagerIid;
                var viewService = ServiceViewCollection;
                // IServiceProvider::QueryService is slot 3.
                var query = (delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(shell, 3);
                nint manager, views;
                if (query(shell, &managerService, &managerIid, &manager) < 0) { api.Dispose(); return null; }
                api._manager = manager;
                if (query(shell, &viewService, &viewService, &views) < 0) { api.Dispose(); return null; }
                api._views = views;
            }
            finally { Marshal.Release(shell); }

            var clsidDocumented = ClsidManager; var iidDocumented = IidManager; nint documented;
            api._documented = CoCreateInstance(&clsidDocumented, 0, 0x17, &iidDocumented, &documented) >= 0 ? documented : 0;
            return api;
        }
        catch { api.Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var p in new[] { _manager, _views, _documented }) if (p != 0) Marshal.Release(p);
        _manager = _views = _documented = 0;
    }

    private static nint Slot(nint obj, int index) => ((nint*)*(nint*)obj)[index];

    // ---- IVirtualDesktopManagerInternal ----
    private int Count()
    {
        int count = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(_manager, 3))(_manager, &count), "GetCount");
        return count;
    }

    private nint Current()
    {
        nint desktop;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_manager, 6))(_manager, &desktop), "GetCurrentDesktop");
        return Verified(desktop);
    }

    /// <summary>The desktops in order. The caller releases each.</summary>
    private List<nint> Desktops()
    {
        nint array;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_manager, 7))(_manager, &array), "GetDesktops");
        try
        {
            uint count = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(array, 3))(array, &count), "IObjectArray.GetCount");
            var list = new List<nint>();
            var iid = IidDesktop;
            for (uint i = 0; i < count; i++)
            {
                nint desktop;
                Check(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(array, 4))(array, i, &iid, &desktop), "IObjectArray.GetAt");
                list.Add(desktop);
            }
            return list;
        }
        finally { Marshal.Release(array); }
    }

    private nint Create()
    {
        nint desktop;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_manager, _layout.Create))(_manager, &desktop), "CreateDesktop");
        return Verified(desktop);
    }

    private void Switch(nint desktop) => Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_manager, 9))(_manager, desktop), "SwitchDesktop");

    private void RemoveDesktop(nint desktop, nint fallback) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(_manager, _layout.Remove))(_manager, desktop, fallback), "RemoveDesktop");

    private void MoveView(nint view, nint desktop) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(_manager, 4))(_manager, view, desktop), "MoveViewToDesktop");

    // ---- IVirtualDesktop ----
    private static Guid IdOf(nint desktop)
    {
        Guid id;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Slot(desktop, 4))(desktop, &id), "IVirtualDesktop.GetId");
        return id;
    }

    /// <summary>An object the shell handed back is only used if it really answers as a desktop; a changed layout would fail here, not corrupt anything.</summary>
    private static nint Verified(nint desktop)
    {
        if (desktop == 0) throw new InvalidOperationException("the shell returned no desktop");
        var iid = IidDesktop; nint checkedPtr;
        if (Marshal.QueryInterface(desktop, in iid, out checkedPtr) < 0 || IdOf(desktop) == Guid.Empty)
        {
            Marshal.Release(desktop);
            throw new InvalidOperationException("this Windows build's virtual desktop interface does not match what MoonLeap expects");
        }
        Marshal.Release(checkedPtr);
        return desktop;
    }

    private static void Check(int hr, string call)
    {
        if (hr < 0) throw new COMException($"{call} failed", hr);
    }

    private static void ReleaseAll(IEnumerable<nint> pointers) { foreach (var p in pointers) Marshal.Release(p); }

    private int IndexOf(List<nint> desktops, nint desktop)
    {
        var id = IdOf(desktop);
        return desktops.FindIndex(d => IdOf(d) == id);
    }

    // ---- operations ----

    /// <summary>The target desktop (a new reference the caller releases), the number of desktops, and whether it is the current one. Creates it for "new".</summary>
    private (nint Desktop, int Index, int Count, DesktopStatus? Failure) Resolve(DesktopTarget target, List<nint> desktops, int currentIndex, out bool created)
    {
        created = false;
        int count = desktops.Count;
        switch (target.Where)
        {
            case DesktopWhere.New:
            {
                var made = Create();
                created = true;
                var after = Desktops();
                try
                {
                    int index = IndexOf(after, made);
                    if (after.Count != count + 1 || index < 0) throw new InvalidOperationException("the new desktop did not appear");
                    return (made, index, after.Count, null);
                }
                finally { ReleaseAll(after); }
            }
            case DesktopWhere.Number:
                if (target.Number < 1 || target.Number > count) return (0, target.Number - 1, count, DesktopStatus.NoSuchDesktop);
                return Take(desktops, target.Number - 1);
            case DesktopWhere.Last:
                return Take(desktops, count - 1);
            case DesktopWhere.Other: // "the other desktop": with two it is the one you are not on; with more, the next one, wrapping round
                return count < 2 ? (0, currentIndex, count, DesktopStatus.AtEnd) : Take(desktops, (currentIndex + 1) % count);
            case DesktopWhere.Next:
                return currentIndex + 1 >= count ? (0, currentIndex, count, DesktopStatus.AtEnd) : Take(desktops, currentIndex + 1);
            default:
                return currentIndex <= 0 ? (0, currentIndex, count, DesktopStatus.AtEnd) : Take(desktops, currentIndex - 1);
        }

        static (nint, int, int, DesktopStatus?) Take(List<nint> list, int index)
        {
            Marshal.AddRef(list[index]);
            return (list[index], index, list.Count, null);
        }
    }

    public DesktopResult Go(DesktopTarget target)
    {
        var desktops = Desktops();
        nint current = Current();
        try
        {
            int currentIndex = IndexOf(desktops, current);
            var (desktop, index, count, failure) = Resolve(target, desktops, currentIndex, out _);
            if (failure is { } f) return new(f, index + 1, count);
            try
            {
                if (index == currentIndex) return new(DesktopStatus.AlreadyThere, index + 1, count);
                Switch(desktop);
                return new(DesktopStatus.Done, index + 1, count);
            }
            finally { Marshal.Release(desktop); }
        }
        finally { Marshal.Release(current); ReleaseAll(desktops); }
    }

    public DesktopResult Move(IReadOnlyList<nint> windows, DesktopTarget target)
    {
        var desktops = Desktops();
        nint current = Current();
        try
        {
            int currentIndex = IndexOf(desktops, current);
            var (desktop, index, count, failure) = Resolve(target, desktops, currentIndex, out bool created);
            if (failure is { } f) return new(f, index + 1, count);
            try
            {
                var targetId = IdOf(desktop);
                int moved = 0;
                foreach (var hwnd in windows)
                {
                    nint view;
                    if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(_views, 6))(_views, hwnd, &view) < 0 || view == 0) continue;
                    try { MoveView(view, desktop); } catch (COMException) { continue; } finally { Marshal.Release(view); }
                    if (WindowDesktop(hwnd) == targetId) moved++;
                }

                if (moved == 0)
                {
                    if (created) UndoCreate(desktop);
                    return new(DesktopStatus.Failed, index + 1, count, 0, "Windows would not move the window (it may be pinned to all desktops or run as administrator)");
                }
                if (index != currentIndex) Switch(desktop);
                return new(DesktopStatus.Done, index + 1, count, moved);
            }
            finally { Marshal.Release(desktop); }
        }
        finally { Marshal.Release(current); ReleaseAll(desktops); }
    }

    /// <summary>A desktop made for a move that then failed is removed, so a failed command leaves no empty desktop behind.</summary>
    private void UndoCreate(nint desktop)
    {
        nint current = Current();
        try { RemoveDesktop(desktop, current); }
        catch (COMException) { /* an empty extra desktop is harmless */ }
        finally { Marshal.Release(current); }
    }

    public DesktopResult Where(nint window)
    {
        var desktops = Desktops();
        try
        {
            var id = WindowDesktop(window);
            int index = desktops.FindIndex(d => IdOf(d) == id);
            return new(DesktopStatus.Done, index + 1, desktops.Count);
        }
        finally { ReleaseAll(desktops); }
    }

    /// <summary>Index is the number of the desktop that was removed; Count is how many remain.</summary>
    public DesktopResult Close(DesktopTarget target)
    {
        var desktops = Desktops();
        nint current = Current();
        try
        {
            if (desktops.Count < 2) return new(DesktopStatus.LastDesktop, 1, 1);
            int index = target.Where == DesktopWhere.Current ? IndexOf(desktops, current) : target.Where == DesktopWhere.Last ? desktops.Count - 1 : target.Number - 1;
            if (index < 0 || index >= desktops.Count) return new(DesktopStatus.NoSuchDesktop, target.Number, desktops.Count);
            RemoveDesktop(desktops[index], desktops[index == 0 ? 1 : index - 1]);
            return new(DesktopStatus.Done, index + 1, desktops.Count - 1);
        }
        finally { Marshal.Release(current); ReleaseAll(desktops); }
    }

    /// <summary>Documented IVirtualDesktopManager::GetWindowDesktopId (slot 4): the desktop a window is really on.</summary>
    private Guid WindowDesktop(nint hwnd)
    {
        if (_documented == 0) return Guid.Empty;
        Guid id;
        return ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int>)Slot(_documented, 4))(_documented, hwnd, &id) < 0 ? Guid.Empty : id;
    }
}
