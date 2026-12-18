using System.Runtime.InteropServices;
using MoonLeap.Core.Agent;

namespace MoonLeap.Platform.Windows.Automation;

/// <summary>A live UI Automation element found again for a snapshot element: where it is now and what it says it is.</summary>
internal readonly record struct LiveElement(nint Pointer, string Name, int X, int Y, int Width, int Height, bool IsPassword, bool Enabled)
{
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

/// <summary>
/// The UI Automation calls the actor needs (Phase 6): find an element of a snapshot again in the live tree, and press it through its
/// patterns (Invoke, Toggle, Select, Expand/Collapse, the accessible default action), focus it, set its value or scroll it.
/// Raw vtable slots, as in <see cref="RawUia"/> (the Native AOT host has no built-in COM). Slot numbers, interface ids and pattern ids
/// come from the Windows metadata (Windows.Win32.winmd). Callers must <see cref="Release"/> what they get.
/// </summary>
internal static unsafe class UiaActions
{
    private static readonly Guid ClsidCUIAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidIUIAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");
    private static readonly Guid IidInvoke = new("FB377FBE-8EA6-46D5-9C73-6499642D3059");
    private static readonly Guid IidToggle = new("94CF8058-9B8D-4AB9-8BFD-4CD0A33C8C70");
    private static readonly Guid IidSelectionItem = new("A8EFA66A-0FDA-421A-9194-38021F3578EA");
    private static readonly Guid IidExpandCollapse = new("619BE086-1F4E-4EE4-BAFA-210128738730");
    private static readonly Guid IidValue = new("A94CD8B1-0844-4CD6-9D2D-640537AB39E9");
    private static readonly Guid IidScroll = new("88F4D42A-E881-459D-A77C-73BBBB7E02DC");
    private static readonly Guid IidLegacy = new("828055AD-355B-4435-86D5-3B51C14A9B1B");

    private const int PatternInvoke = 10000, PatternValue = 10002, PatternScroll = 10004, PatternExpandCollapse = 10005,
        PatternSelectionItem = 10010, PatternToggle = 10015, PatternLegacy = 10018;
    private const int PropertyName = 30005;
    private const int TreeScopeDescendants = 4;
    private const ushort VtBstr = 8;

    // IUIAutomation
    private const int SlotElementFromHandle = 6, SlotElementFromPoint = 7, SlotCreatePropertyCondition = 23;
    // IUIAutomationElement
    private const int SlotSetFocus = 3, SlotFindAll = 6, SlotGetCurrentPatternAs = 14, SlotName = 23, SlotIsEnabled = 28, SlotIsPassword = 35, SlotBounds = 43;
    // IUIAutomationElementArray
    private const int SlotLength = 3, SlotGetElement = 4;
    // Patterns: Invoke.Invoke, Toggle.Toggle, SelectionItem.Select, ExpandCollapse.Expand, Value.SetValue, Scroll.Scroll are all slot 3.
    private const int SlotFirst = 3, SlotCollapse = 4, SlotExpandState = 5, SlotLegacyDefaultAction = 4;

    [StructLayout(LayoutKind.Sequential)] private struct Variant { public ushort Vt; public ushort R1, R2, R3; public nint Value; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)] private static extern nint SysAllocString(string text);
    [DllImport("oleaut32.dll")] private static extern void SysFreeString(nint bstr);

    private static nint _ui;
    private static readonly object Gate = new();

    /// <summary>The process's UI Automation object (multithreaded apartment); call from a pool thread.</summary>
    private static nint Ui()
    {
        var ui = Volatile.Read(ref _ui);
        if (ui != 0) return ui;
        lock (Gate)
        {
            if (_ui != 0) return _ui;
            CoInitializeEx(0, 0);
            var clsid = ClsidCUIAutomation; var iid = IidIUIAutomation;
            if (CoCreateInstance(&clsid, 0, 0x17, &iid, &ui) < 0) return 0;
            Volatile.Write(ref _ui, ui);
            return ui;
        }
    }

    /// <summary>
    /// The live element that <paramref name="target"/> (from a snapshot of <paramref name="window"/>) still is: same name, about the
    /// same place. Tries the element under its centre first, then every element with its name. Null when nothing matches (stale).
    /// </summary>
    public static LiveElement? FindAgain(nint window, UiElement target)
    {
        try
        {
            CoInitializeEx(0, 0);
            var ui = Ui();
            if (ui == 0) return null;
            var name = target.Name.Trim();
            var at = new Point { X = target.X + target.Width / 2, Y = target.Y + target.Height / 2 };
            nint hit = 0;
            if (((delegate* unmanaged[Stdcall]<nint, Point, nint*, int>)Slot(ui, SlotElementFromPoint))(ui, at, &hit) >= 0 && hit != 0)
            {
                var live = Describe(hit);
                if (Matches(live, target, name, exact: name.Length == 0)) return live;
                Release(hit);
            }
            if (name.Length == 0) return null; // nothing else to go by
            nint root = 0, condition = 0, array = 0;
            try
            {
                if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(ui, SlotElementFromHandle))(ui, window, &root) < 0 || root == 0) return null;
                var bstr = SysAllocString(target.Name);
                try
                {
                    var v = new Variant { Vt = VtBstr, Value = bstr };
                    if (((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(ui, SlotCreatePropertyCondition))(ui, PropertyName, v, &condition) < 0 || condition == 0) return null;
                }
                finally { SysFreeString(bstr); }
                if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(root, SlotFindAll))(root, TreeScopeDescendants, condition, &array) < 0 || array == 0) return null;
                int count;
                if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(array, SlotLength))(array, &count) < 0) return null;
                LiveElement? best = null;
                long bestDistance = long.MaxValue;
                for (int i = 0; i < Math.Min(count, 200); i++)
                {
                    nint e;
                    if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(array, SlotGetElement))(array, i, &e) < 0 || e == 0) continue;
                    var live = Describe(e);
                    long dx = live.CenterX - at.X, dy = live.CenterY - at.Y, distance = dx * dx + dy * dy;
                    if (Matches(live, target, name, exact: false) && distance < bestDistance)
                    {
                        if (best is { } old) Release(old.Pointer);
                        best = live; bestDistance = distance;
                    }
                    else Release(e);
                }
                return best;
            }
            finally { Release(array); Release(condition); Release(root); }
        }
        catch (Exception) { return null; }
    }

    // Same name, and the centre has not moved by more than half the element (at least 24 px); for an unnamed element, the same box.
    private static bool Matches(LiveElement live, UiElement target, string name, bool exact)
    {
        if (!string.Equals(live.Name.Trim(), name, StringComparison.Ordinal)) return false;
        int dx = Math.Abs(live.CenterX - (target.X + target.Width / 2)), dy = Math.Abs(live.CenterY - (target.Y + target.Height / 2));
        if (exact) return dx <= 4 && dy <= 4 && Math.Abs(live.Width - target.Width) <= 8 && Math.Abs(live.Height - target.Height) <= 8;
        return dx <= Math.Max(24, target.Width / 2) && dy <= Math.Max(24, target.Height / 2);
    }

    private static LiveElement Describe(nint e)
    {
        Rect r = default;
        ((delegate* unmanaged[Stdcall]<nint, Rect*, int>)Slot(e, SlotBounds))(e, &r);
        int password = 0, enabled = 1;
        // Unknown counts as a password field: never type somewhere that could not be checked.
        if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(e, SlotIsPassword))(e, &password) < 0) password = 1;
        ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(e, SlotIsEnabled))(e, &enabled);
        return new LiveElement(e, NameOf(e), r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, password != 0, enabled != 0);
    }

    /// <summary>Presses the element without the mouse: Invoke, else Toggle, else Select, else Expand/Collapse, else the accessible default action. The pattern used, or null.</summary>
    public static string? Press(nint element)
    {
        try
        {
            if (Call(element, PatternInvoke, IidInvoke, SlotFirst)) return "invoke";
            if (Call(element, PatternToggle, IidToggle, SlotFirst)) return "toggle";
            if (Call(element, PatternSelectionItem, IidSelectionItem, SlotFirst)) return "select";
            if (WithPattern(element, PatternExpandCollapse, IidExpandCollapse, p =>
            {
                int state = 0;
                ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(p, SlotExpandState))(p, &state);
                int slot = state == 1 ? SlotCollapse : SlotFirst; // expanded: collapse it; otherwise expand
                return ((delegate* unmanaged[Stdcall]<nint, int>)Slot(p, slot))(p) >= 0;
            })) return "expand";
            if (Call(element, PatternLegacy, IidLegacy, SlotLegacyDefaultAction)) return "default action";
            return null;
        }
        catch (Exception) { return null; }
    }

    public static bool Focus(nint element)
    {
        try { return ((delegate* unmanaged[Stdcall]<nint, int>)Slot(element, SlotSetFocus))(element) >= 0; }
        catch (Exception) { return false; }
    }

    /// <summary>Sets the element's text through its Value pattern (no keys sent). False when it has none or refuses.</summary>
    public static bool SetValue(nint element, string text)
    {
        try
        {
            return WithPattern(element, PatternValue, IidValue, p =>
            {
                var bstr = SysAllocString(text);
                try { return ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(p, SlotFirst))(p, bstr) >= 0; }
                finally { SysFreeString(bstr); }
            });
        }
        catch (Exception) { return false; }
    }

    /// <summary>Scrolls the element through its Scroll pattern by small steps. False when it has none.</summary>
    public static bool Scroll(nint element, string direction, int steps)
    {
        const int SmallDecrement = 1, NoAmount = 2, SmallIncrement = 4;
        int h = NoAmount, v = NoAmount;
        switch (direction)
        {
            case "up": v = SmallDecrement; break;
            case "down": v = SmallIncrement; break;
            case "left": h = SmallDecrement; break;
            default: h = SmallIncrement; break;
        }
        try
        {
            return WithPattern(element, PatternScroll, IidScroll, p =>
            {
                for (int i = 0; i < steps; i++)
                    if (((delegate* unmanaged[Stdcall]<nint, int, int, int>)Slot(p, SlotFirst))(p, h, v) < 0) return i > 0;
                return true;
            });
        }
        catch (Exception) { return false; }
    }

    private static bool Call(nint element, int patternId, Guid iid, int slot) =>
        WithPattern(element, patternId, iid, p => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(p, slot))(p) >= 0);

    private static bool WithPattern(nint element, int patternId, Guid iid, Func<nint, bool> use)
    {
        nint pattern;
        if (((delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)Slot(element, SlotGetCurrentPatternAs))(element, patternId, &iid, &pattern) < 0 || pattern == 0) return false;
        try { return use(pattern); }
        finally { Release(pattern); }
    }

    private static string NameOf(nint element)
    {
        nint bstr;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(element, SlotName))(element, &bstr) < 0 || bstr == 0) return "";
        try { return Marshal.PtrToStringBSTR(bstr) ?? ""; }
        finally { SysFreeString(bstr); }
    }

    private static void* Slot(nint com, int index) => (*(void***)com)[index];

    public static void Release(nint com)
    {
        if (com != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(com, 2))(com);
    }
}
