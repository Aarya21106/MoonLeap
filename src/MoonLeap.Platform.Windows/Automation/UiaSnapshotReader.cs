using System.Diagnostics;
using System.Runtime.InteropServices;
using MoonLeap.Core.Agent;
using MoonLeap.Platform.Windows.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Automation;

/// <summary>How one capture went: elements seen before pruning, the time it took, and whether Chrome had to be woken.</summary>
public sealed record UiaCaptureInfo(int RawCount, double Milliseconds, bool ChromeNudged, bool Minimized = false);

/// <summary>
/// Reads the window in front as text (Phase 5): one UI Automation cache request fetches the whole control-view subtree with the
/// properties we need in a single cross-process call, the tree is walked in-process through the cached children, and
/// <see cref="TreePruner"/> keeps the useful elements. Raw vtable calls, as in <see cref="RawUia"/> (the AOT host has no built-in
/// COM); slot numbers are from UIAutomationClient.h, IUnknown taking 0-2. The Cached* getters sit 32 slots after the Current* ones.
/// The value of a password field is never asked for.
/// </summary>
public static unsafe class UiaSnapshotReader
{
    private static readonly Guid ClsidCUIAutomation8 = new("E22AD333-B25F-460C-83D0-0581107395C9");
    private static readonly Guid ClsidCUIAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidIUIAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    // UIA_*PropertyId
    private const int PropBoundingRectangle = 30001, PropControlType = 30003, PropName = 30005, PropHasKeyboardFocus = 30008,
        PropIsEnabled = 30010, PropAutomationId = 30011, PropIsPassword = 30019,
        PropIsOffscreen = 30022, PropValueValue = 30045;

    // IUIAutomation
    private const int SlotCompareElements = 3, SlotGetFocusedElement = 8, SlotElementFromHandleBuildCache = 10, SlotControlViewCondition = 18, SlotCreateCacheRequest = 20,
        SlotCreatePropertyCondition = 23, SlotCreateAndCondition = 25;
    // IUIAutomationCacheRequest
    private const int SlotAddProperty = 3, SlotPutTreeScope = 7, SlotPutTreeFilter = 9;
    // IUIAutomationElement
    private const int SlotGetCurrentPropertyValue = 10, SlotGetCachedChildren = 19, SlotCurrentName = 23,
        SlotCachedControlType = 53, SlotCachedName = 55, SlotCachedHasKeyboardFocus = 58, SlotCachedIsEnabled = 60,
        SlotCachedAutomationId = 61, SlotCachedIsPassword = 67, SlotCachedIsOffscreen = 70,
        SlotCachedBoundingRectangle = 75;
    // IUIAutomationElementArray
    private const int SlotLength = 3, SlotGetElement = 4;

    private const int ControlTypeScrollBar = 50014;
    private const int TreeScopeSubtree = 7; // Element | Children | Descendants
    private const ushort VtBstr = 8, VtBool = 11;
    private const int MaxRawElements = 6000, MaxDepth = 60;

    [StructLayout(LayoutKind.Sequential)]
    private struct Variant { public ushort Vt; public ushort R1, R2, R3; public nint Value; public nint Extra; }

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("oleaut32.dll")] private static extern void SysFreeString(nint bstr);
    [DllImport("oleaut32.dll")] private static extern int VariantClear(Variant* value);
    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, nint* result);

    /// <summary>How the last capture went (for the --uia-dump report and diagnostics).</summary>
    public static UiaCaptureInfo? LastCapture { get; private set; }

    /// <summary>The window in front, read as text; null when there is none or UI Automation cannot read it.</summary>
    public static UiSnapshot? CaptureForeground(int maxElements = UiSnapshot.MaxElements) => Capture(ForegroundNotOwn(), maxElements);

    // MoonLeap's own overlays are never the window to read: if one is in front, the next window down is.
    private static nint ForegroundNotOwn()
    {
        var hwnd = (nint)PInvoke.GetForegroundWindow().Value;
        for (int hops = 0; hwnd != 0 && hops < 8 && Ui.CaptureExclusion.IsOwnClass(ClassName(hwnd)); hops++)
            hwnd = (nint)PInvoke.GetWindow((HWND)hwnd, GET_WINDOW_CMD.GW_HWNDNEXT).Value;
        return hwnd;
    }

    /// <summary>Whether the window is minimized (its elements are then all off screen, so a read comes back empty).</summary>
    public static bool IsMinimized(nint hwnd) => hwnd != 0 && PInvoke.IsIconic((HWND)hwnd);

    /// <summary>One window (need not be in front), read as text; null when UI Automation cannot read it.</summary>
    public static UiSnapshot? Capture(nint hwnd, int maxElements)
    {
        if (hwnd == 0 || !PInvoke.IsWindow((HWND)hwnd) || Ui.CaptureExclusion.IsOwnClass(ClassName(hwnd))) return null;
        // The shared UI Automation object lives in the multithreaded apartment; a UI (STA) thread hands the work to the pool.
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return Task.Run(() => CaptureCore(hwnd, maxElements)).GetAwaiter().GetResult();
        return CaptureCore(hwnd, maxElements);
    }

    private static UiSnapshot? CaptureCore(nint hwnd, int maxElements)
    {
        var clock = Stopwatch.StartNew();
        // Physical pixels, the same coordinates SendInput and the Phase 6 clicker use.
        var previousDpi = PInvoke.SetThreadDpiAwarenessContext(new DPI_AWARENESS_CONTEXT(-4)); // PER_MONITOR_AWARE_V2
        try
        {
            CoInitializeEx(0, 0); // COINIT_MULTITHREADED; harmless when the thread already is
            var ui = SharedUi();
            if (ui == 0) return null;
            var request = SharedRequest(ui);
            if (request == 0) return null;

            var raw = ReadTree(ui, request, hwnd);
            if (raw is null) return null;

            bool nudged = false;
            if (IsChromium(hwnd) && !HasWebContent(raw))
            {
                // Chrome and Electron build the page's accessibility tree only once a client asks for it: wake the renderer
                // window, then read again (twice at most) while the tree fills in.
                nudged = NudgeChromium(hwnd);
                for (int attempt = 0; attempt < 3 && !HasWebContent(raw); attempt++)
                {
                    Thread.Sleep(120);
                    raw = ReadTree(ui, request, hwnd) ?? raw;
                }
            }

            PInvoke.GetWindowRect((HWND)hwnd, out var wr);
            var window = new UiRect(wr.left, wr.top, wr.right - wr.left, wr.bottom - wr.top);
            var elements = TreePruner.Prune(raw, maxElements, window);
            clock.Stop();
            LastCapture = new UiaCaptureInfo(raw.Count, clock.Elapsed.TotalMilliseconds, nudged, PInvoke.IsIconic((HWND)hwnd));
            return new UiSnapshot(AppName(hwnd), WindowTitle(hwnd), hwnd, elements, DateTimeOffset.Now);
        }
        catch (Exception) { return null; }
        finally { PInvoke.SetThreadDpiAwarenessContext(previousDpi); }
    }

    /// <summary>Every control-view element under the window, in document order, with depths, Ref 0, values of non-password fields.</summary>
    private static List<UiElement>? ReadTree(nint ui, nint request, nint hwnd)
    {
        nint root;
        if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(ui, SlotElementFromHandleBuildCache))(ui, hwnd, request, &root) < 0 || root == 0)
            return null;
        var walk = new WalkState(ui);
        try
        {
            // XAML islands report HasKeyboardFocus on every island host, so a cached "focused" is only a candidate: the element
            // UI Automation names as focused is the one. A window in the background keeps its last (deepest) candidate.
            nint focus = 0;
            ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(ui, SlotGetFocusedElement))(ui, &focus);
            walk.Focused = focus;
            Walk(root, 0, walk);
            var list = walk.Into;
            int keepLast = walk.FocusMatched ? 0 : 1;
            foreach (var i in walk.Candidates.Take(walk.Candidates.Count - keepLast)) list[i] = list[i] with { Focused = false };
            return list;
        }
        finally { Release(walk.Focused); Release(root); }
    }

    private sealed class WalkState(nint ui)
    {
        public readonly nint Ui = ui;
        public nint Focused;
        public bool FocusMatched;
        public readonly List<int> Candidates = [];
        public readonly List<UiElement> Into = new(512);
        public readonly List<string> AncestorRoles = new(32);
    }

    private static bool IsTheFocus(WalkState walk, nint element)
    {
        if (walk.Focused == 0) return false;
        int same = 0;
        if (((delegate* unmanaged[Stdcall]<nint, nint, nint, int*, int>)Slot(walk.Ui, SlotCompareElements))(walk.Ui, element, walk.Focused, &same) < 0) return false;
        return same != 0;
    }

    /// <summary>"menu", "popup" (tooltips) or "dialog" for an element that opens a layer over the window; null for an ordinary one.</summary>
    private static string? LayerOf(int controlType, int parentType, int depth) => controlType switch
    {
        50009 => "menu",                                   // Menu
        50011 when parentType is 50009 or 50011 => "menu", // MenuItem whose parent is a menu (or a submenu item)
        50022 => "popup",                                  // ToolTip
        50032 when depth > 0 => "dialog",                  // a Window inside the window: a modal dialog or a popup window
        _ => null,
    };

    private static void Walk(nint element, int depth, WalkState walk, string? layer = null, int parentType = 0)
    {
        var into = walk.Into;
        var ancestorRoles = walk.AncestorRoles;
        if (into.Count >= MaxRawElements) return;
        int controlType = CachedInt(element, SlotCachedControlType);
        // Open layers (listed first, marked "in open menu"): a menu, a tooltip, a window nested in the window, and a menu item under a menu.
        layer = LayerOf(controlType, parentType, depth) ?? layer;
        var role = TreePruner.RoleOf(controlType);
        bool offscreen = CachedInt(element, SlotCachedIsOffscreen) != 0;
        RECT r;
        if (((delegate* unmanaged[Stdcall]<nint, RECT*, int>)Slot(element, SlotCachedBoundingRectangle))(element, &r) < 0) r = default;

        if (!offscreen && r.right > r.left && r.bottom > r.top)
        {
            var name = CachedString(element, SlotCachedName);
            var automationId = CachedString(element, SlotCachedAutomationId);
            bool password = CachedInt(element, SlotCachedIsPassword) != 0;
            // Only typing fields carry a value worth reading, and a password field's is never asked for.
            string? value = !password && role is "edit" or "combobox" ? CurrentValue(element) : null;
            value = MoonLeap.Core.Safety.SecretRedactor.Value(name + " " + automationId, value); // card numbers, tokens, OTPs: never kept
            bool focused = false;
            if (CachedInt(element, SlotCachedHasKeyboardFocus) != 0 && !walk.FocusMatched)
            {
                focused = true;
                if (IsTheFocus(walk, element)) walk.FocusMatched = true;
                else walk.Candidates.Add(into.Count); // provisional: see ReadTree
            }
            into.Add(new UiElement(0, role, TreePruner.Clip(name), value is null ? null : TreePruner.Clip(value),
                r.left, r.top, r.right - r.left, r.bottom - r.top,
                CachedInt(element, SlotCachedIsEnabled) != 0, focused, password,
                automationId, TreePruner.MakeSelector(ancestorRoles, role, automationId, name), depth) { Layer = layer });
        }
        else
        {
            // Not drawn: keep its place in the tree (depths stay right) without a row the pruner would drop anyway.
            into.Add(new UiElement(0, role, "", null, 0, 0, 0, 0, false, false, false, "", "", depth));
        }

        // Scroll bars' arrows and thumbs are noise to a brain: scrolling is its own command.
        if (depth >= MaxDepth || controlType == ControlTypeScrollBar) return;
        nint children;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(element, SlotGetCachedChildren))(element, &children) < 0 || children == 0) return;
        try
        {
            int count;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(children, SlotLength))(children, &count) < 0) return;
            ancestorRoles.Add(role);
            for (int i = 0; i < count && into.Count < MaxRawElements; i++)
            {
                nint child;
                if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(children, SlotGetElement))(children, i, &child) < 0 || child == 0) continue;
                try { Walk(child, depth + 1, walk, layer, controlType); }
                finally { Release(child); }
            }
            ancestorRoles.RemoveAt(ancestorRoles.Count - 1);
        }
        finally { Release(children); }
    }

    /// <summary>True once the tree holds a page: a document with something drawn under it.</summary>
    private static bool HasWebContent(List<UiElement> raw)
    {
        for (int i = 0; i < raw.Count; i++)
        {
            if (raw[i].Role != "document" || raw[i].Width == 0) continue;
            int drawn = 0;
            for (int j = i + 1; j < raw.Count && raw[j].Depth > raw[i].Depth; j++)
                if (raw[j].Width > 0 && ++drawn >= 3) return true;
        }
        return false;
    }

    private static bool IsChromium(nint hwnd) => ClassName(hwnd).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);

    private static bool NudgeChromium(nint hwnd)
    {
        const uint WmGetObject = 0x003D, SmtoAbortIfHung = 0x0002;
        bool sent = false;
        // Every renderer of the window (the page, and any side panel) gets asked once.
        for (nint render = 0; (render = FindRenderWidget(hwnd, render)) != 0;)
        {
            nint result;
            SendMessageTimeout(render, WmGetObject, 0, -4, SmtoAbortIfHung, 200, &result);  // OBJID_CLIENT (MSAA)
            SendMessageTimeout(render, WmGetObject, 0, -25, SmtoAbortIfHung, 200, &result); // UiaRootObjectId
            sent = true;
        }
        return sent;
    }

    // Chrome_RenderWidgetHostHWND sits one or two levels down (under Intermediate D3D Window in some builds).
    private static nint FindRenderWidget(nint top, nint after)
    {
        var direct = FindWindowEx(top, after, "Chrome_RenderWidgetHostHWND", null);
        if (direct != 0 || after != 0) return direct;
        for (nint child = 0; (child = FindWindowEx(top, child, null, null)) != 0;)
        {
            var nested = FindWindowEx(child, 0, "Chrome_RenderWidgetHostHWND", null);
            if (nested != 0) return nested;
        }
        return 0;
    }

    private static string AppName(nint hwnd)
    {
        uint pid = 0;
        PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            var name = process.ProcessName;
            if (name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) && StoreWindows.AppProcessId((HWND)hwnd) is var app and not 0)
            {
                using var inner = Process.GetProcessById((int)app);
                name = inner.ProcessName;
            }
            return name.ToLowerInvariant();
        }
        catch (Exception) { return ""; }
    }

    private static string WindowTitle(nint hwnd)
    {
        var buffer = stackalloc char[512];
        int length = PInvoke.GetWindowText((HWND)hwnd, buffer, 512);
        return length <= 0 ? "" : new string(buffer, 0, length);
    }

    private static string ClassName(nint hwnd)
    {
        var buffer = stackalloc char[256];
        int length = PInvoke.GetClassName((HWND)hwnd, buffer, 256);
        return length <= 0 ? "" : new string(buffer, 0, length);
    }

    private static string? CurrentValue(nint element)
    {
        Variant value = default;
        if (((delegate* unmanaged[Stdcall]<nint, int, Variant*, int>)Slot(element, SlotGetCurrentPropertyValue))(element, PropValueValue, &value) < 0) return null;
        try { return value.Vt == VtBstr && value.Value != 0 ? Marshal.PtrToStringBSTR(value.Value) : null; }
        finally { VariantClear(&value); } // also releases the "not supported" object
    }

    private static int CachedInt(nint element, int slot)
    {
        int value = 0;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, slot))(element, &value) < 0 ? 0 : value;
    }

    private static string CachedString(nint element, int slot)
    {
        nint bstr = 0;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(element, slot))(element, &bstr) < 0 || bstr == 0) return "";
        try { return Marshal.PtrToStringBSTR(bstr) ?? ""; }
        finally { SysFreeString(bstr); }
    }

    // One UI Automation object and one cache request for the whole process (multithreaded apartment), made on first use.
    private static nint _ui, _request;
    private static readonly object Gate = new();

    private static nint SharedUi()
    {
        if (Volatile.Read(ref _ui) is var ui and not 0) return ui;
        lock (Gate)
        {
            if (_ui != 0) return _ui;
            var iid = IidIUIAutomation;
            var clsid = ClsidCUIAutomation8; // Windows 8+: better behaved with slow providers
            if (CoCreateInstance(&clsid, 0, 0x17, &iid, &ui) < 0 || ui == 0)
            {
                clsid = ClsidCUIAutomation;
                if (CoCreateInstance(&clsid, 0, 0x17, &iid, &ui) < 0) return 0;
            }
            Volatile.Write(ref _ui, ui);
            return ui;
        }
    }

    private static nint SharedRequest(nint ui)
    {
        if (Volatile.Read(ref _request) is var request and not 0) return request;
        lock (Gate)
        {
            if (_request != 0) return _request;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(ui, SlotCreateCacheRequest))(ui, &request) < 0 || request == 0) return 0;
            foreach (var property in (ReadOnlySpan<int>)[PropControlType, PropName, PropAutomationId, PropBoundingRectangle, PropIsEnabled,
                         PropHasKeyboardFocus, PropIsPassword, PropIsOffscreen])
                ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(request, SlotAddProperty))(request, property);
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(request, SlotPutTreeScope))(request, TreeScopeSubtree);
            nint controlView;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(ui, SlotControlViewCondition))(ui, &controlView) >= 0 && controlView != 0)
            {
                // Control view, and only what is drawn: offscreen elements (scrolled-away rows, hidden panels) are never fetched.
                // The filter skips a node but still returns its matching descendants, so nothing on screen goes missing.
                nint onscreen = 0, both = 0;
                var notOffscreen = new Variant { Vt = VtBool, Value = 0 };
                if (((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(ui, SlotCreatePropertyCondition))(ui, PropIsOffscreen, notOffscreen, &onscreen) >= 0 && onscreen != 0
                    && ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(ui, SlotCreateAndCondition))(ui, controlView, onscreen, &both) >= 0 && both != 0)
                    ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(request, SlotPutTreeFilter))(request, both);
                else
                    ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(request, SlotPutTreeFilter))(request, controlView);
                Release(both); Release(onscreen); Release(controlView);
            }
            Volatile.Write(ref _request, request);
            return request;
        }
    }

    /// <summary>Self-check for the vtable slot numbers: the window's cached name (one cache request) must equal its current name.</summary>
    public static bool SelfCheck(nint hwnd)
    {
        var ui = SharedUi();
        var request = ui == 0 ? 0 : SharedRequest(ui);
        if (request == 0) return false;
        nint root;
        if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(ui, SlotElementFromHandleBuildCache))(ui, hwnd, request, &root) < 0 || root == 0) return false;
        try { return CachedString(root, SlotCachedName) == CachedString(root, SlotCurrentName); }
        finally { Release(root); }
    }

    private static void* Slot(nint com, int index) => (*(void***)com)[index];

    private static void Release(nint com)
    {
        if (com != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(com, 2))(com);
    }
}
