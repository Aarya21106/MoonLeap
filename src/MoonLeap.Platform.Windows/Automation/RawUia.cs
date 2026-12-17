using System.Runtime.InteropServices;
using global::Windows.Win32.Foundation;

namespace MoonLeap.Platform.Windows.Automation;

/// <summary>
/// The few UI Automation calls MoonLeap needs, made through raw vtable slots. The Native AOT host switches off .NET's built-in COM,
/// so the CsWin32 COM interfaces (IUIAutomation and friends) throw at run time; this is the same technique as
/// <c>DesktopApi</c> and <c>AppLauncher</c>. Slot numbers come from UIAutomationClient.h (IUnknown takes slots 0-2).
/// Every method catches its own failures and returns an empty or false result.
/// </summary>
internal static unsafe class RawUia
{
    private static readonly Guid ClsidCUIAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidIUIAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");
    private static readonly Guid IidSelectionItemPattern = new("A8EFA66A-0FDA-421A-9194-38021F3578EA");
    private static readonly Guid IidInvokePattern = new("FB377FBE-8EA6-46D5-9C73-6499642D3059");

    private const int PropertyControlType = 30003, PropertyName = 30005;
    private const int PatternInvoke = 10000, PatternSelectionItem = 10010;
    private const int ControlTypeTabItem = 50019, ControlTypeButton = 50000, ControlTypeEdit = 50004;
    private const int TreeScopeDescendants = 4;
    private const ushort VtI4 = 3, VtBstr = 8, VtBool = 11;
    private const int PropertyValueIsReadOnly = 30046, PropertyIsValuePatternAvailable = 30043;
    private const int SlotGetCurrentPropertyValue = 10, SlotIsPassword = 35, SlotClassName = 30, SlotFrameworkId = 40;

    // IUIAutomation
    private const int SlotElementFromHandle = 6, SlotGetFocusedElement = 8, SlotCreatePropertyCondition = 23, SlotCreateAndCondition = 25;
    // IUIAutomationElement
    private const int SlotBoundingRectangle = 43, SlotControlType = 21, SlotSetFocus = 3, SlotFindFirst = 5, SlotFindAll = 6, SlotGetCurrentPatternAs = 14, SlotCurrentName = 23;
    // IUIAutomationElementArray
    private const int SlotLength = 3, SlotGetElement = 4;
    // IUIAutomationSelectionItemPattern.Select and IUIAutomationInvokePattern.Invoke are both slot 3.
    private const int SlotFirstMethod = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Variant { public ushort Vt; public ushort R1, R2, R3; public nint Value; public nint Extra; }

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)] private static extern nint SysAllocString(string text);
    [DllImport("oleaut32.dll")] private static extern void SysFreeString(nint bstr);

    /// <summary>The names of the tab items under <paramref name="window"/> (Chrome's tab strip), in order. Page content is not walked.</summary>
    public static List<string> TabNames(HWND window)
    {
        var names = new List<string>();
        WithTabs(window, (array, count) =>
        {
            for (int i = 0; i < count; i++)
            {
                var element = Element(array, i);
                if (element == 0) { names.Add(""); continue; }
                names.Add(NameOf(element));
                Release(element);
            }
            return true;
        });
        return names;
    }

    /// <summary>Selects (switches to) the tab at <paramref name="index"/> of <see cref="TabNames"/>, if its name is still <paramref name="expectedName"/>.</summary>
    public static bool SelectTab(HWND window, int index, string expectedName) => WithTabs(window, (array, count) =>
    {
        if (index >= count) return false;
        var element = Element(array, index);
        if (element == 0) return false;
        try { return NameOf(element) == expectedName && CallPattern(element, PatternSelectionItem, IidSelectionItemPattern); }
        finally { Release(element); }
    });

    /// <summary>Presses (Invoke) the first button named <paramref name="name"/> inside <paramref name="window"/>, page content included.</summary>
    public static bool InvokeButton(HWND window, string name) => WithUia(ui =>
    {
        var root = ElementFromHandle(ui, window);
        if (root == 0) return false;
        nint byName = 0, isButton = 0, both = 0, button = 0;
        try
        {
            byName = StringCondition(ui, PropertyName, name);
            isButton = IntCondition(ui, PropertyControlType, ControlTypeButton);
            if (byName == 0 || isButton == 0) return false;
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(ui, SlotCreateAndCondition))(ui, byName, isButton, &both) < 0) return false;
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(root, SlotFindFirst))(root, TreeScopeDescendants, both, &button) < 0 || button == 0) return false;
            return CallPattern(button, PatternInvoke, IidInvokePattern);
        }
        finally { Release(button); Release(both); Release(isButton); Release(byName); Release(root); }
    });

    /// <summary>The names of the edit boxes under <paramref name="window"/>, page content included ("Search or start a new chat", "Type a message to Dad").</summary>
    public static List<string> EditNames(HWND window)
    {
        var names = new List<string>();
        WithEdits(window, (array, count) =>
        {
            for (int i = 0; i < count; i++)
            {
                var element = Element(array, i);
                if (element == 0) continue;
                names.Add(NameOf(element));
                Release(element);
            }
            return true;
        });
        return names;
    }

    /// <summary>Puts the keyboard focus in the edit box named exactly <paramref name="name"/>. True if it was found and focused.</summary>
    public static bool FocusEdit(HWND window, string name) => FocusEdit(window, n => n == name);

    /// <summary>Puts the keyboard focus in the first edit box whose name matches. True if one was found and focused.</summary>
    public static bool FocusEdit(HWND window, Func<string, bool> matches) => WithEdits(window, (array, count) =>
    {
        for (int i = 0; i < count; i++)
        {
            var element = Element(array, i);
            if (element == 0) continue;
            try
            {
                if (matches(NameOf(element)))
                    return ((delegate* unmanaged[Stdcall]<nint, int>)Slot(element, SlotSetFocus))(element) >= 0;
            }
            finally { Release(element); }
        }
        return false;
    });

    /// <summary>The name of the element that has the keyboard focus, or "" if none can be read.</summary>
    public static string FocusedName() => Focused().Name;

    /// <summary>The element with the keyboard focus: its name, and whether it is an edit box. ("", false) if it cannot be read.</summary>
    public static (string Name, bool IsEdit) Focused()
    {
        (string, bool) result = ("", false);
        WithUia(ui =>
        {
            nint element;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(ui, SlotGetFocusedElement))(ui, &element) < 0 || element == 0) return false;
            try
            {
                int type;
                bool edit = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, SlotControlType))(element, &type) >= 0 && type == ControlTypeEdit;
                result = (NameOf(element), edit);
                return true;
            }
            finally { Release(element); }
        });
        return result;
    }

    /// <summary>
    /// What kind of field has the keyboard focus, for deciding whether dictated text may be typed there. Reads properties only;
    /// the value of the field is never read. Null if UI Automation cannot tell.
    /// </summary>
    public static FocusedField? FocusedFieldInfo()
    {
        FocusedField? result = null;
        WithUia(ui =>
        {
            nint element;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(ui, SlotGetFocusedElement))(ui, &element) < 0 || element == 0) return false;
            try
            {
                int type = 0, password = 0;
                if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, SlotControlType))(element, &type) < 0) return false;
                // Unknown counts as a password field: never type somewhere we could not check.
                if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, SlotIsPassword))(element, &password) < 0) password = 1;
                result = new FocusedField(type, password != 0, BoolProperty(element, PropertyValueIsReadOnly), BoolProperty(element, PropertyIsValuePatternAvailable) == true,
                    StringOf(element, SlotFrameworkId), StringOf(element, SlotClassName));
                return true;
            }
            finally { Release(element); }
        });
        return result;
    }

    /// <summary>A boolean property of an element, or null when the element does not provide it.</summary>
    private static bool? BoolProperty(nint element, int property)
    {
        Variant value = default;
        if (((delegate* unmanaged[Stdcall]<nint, int, Variant*, int>)Slot(element, SlotGetCurrentPropertyValue))(element, property, &value) < 0) return null;
        return value.Vt == VtBool ? (short)value.Value != 0 : null; // anything else (empty, "not supported") is unknown; nothing to free
    }

    private static string StringOf(nint element, int slot)
    {
        nint bstr;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(element, slot))(element, &bstr) < 0 || bstr == 0) return "";
        try { return Marshal.PtrToStringBSTR(bstr) ?? ""; }
        finally { SysFreeString(bstr); }
    }

    /// <summary>
    /// Presses the button under <paramref name="window"/> that <paramref name="score"/> rates highest (0 or less: not a candidate; on
    /// a tie the first in document order wins). Returns its name, or null when none qualified or it could not be pressed.
    /// </summary>
    public static string? InvokeBestButton(HWND window, Func<string, int> score)
    {
        string? pressed = null;
        WithControls(window, ControlTypeButton, (array, count) =>
        {
            int bestIndex = -1, bestScore = 0;
            string bestName = "";
            for (int i = 0; i < count; i++)
            {
                var element = Element(array, i);
                if (element == 0) continue;
                try
                {
                    var name = NameOf(element);
                    var rating = score(name);
                    if (rating > bestScore) { bestScore = rating; bestIndex = i; bestName = name; }
                }
                finally { Release(element); }
            }
            if (bestIndex < 0) return false;
            var chosen = Element(array, bestIndex);
            if (chosen == 0) return false;
            try { if (CallPattern(chosen, PatternInvoke, IidInvokePattern)) pressed = bestName; }
            finally { Release(chosen); }
            return true;
        });
        return pressed;
    }

    /// <summary>Whether any button under <paramref name="window"/> has exactly this name.</summary>
    public static bool HasButton(HWND window, string name)
    {
        bool found = false;
        WithControls(window, ControlTypeButton, (array, count) =>
        {
            for (int i = 0; i < count && !found; i++)
            {
                var element = Element(array, i);
                if (element == 0) continue;
                try { found = NameOf(element) == name; }
                finally { Release(element); }
            }
            return true;
        });
        return found;
    }

    /// <summary>The screen rectangle of the first button named <paramref name="name"/> under <paramref name="window"/>, or null.</summary>
    public static RECT? ButtonBounds(HWND window, string name)
    {
        RECT? found = null;
        WithControls(window, ControlTypeButton, (array, count) =>
        {
            for (int i = 0; i < count && found is null; i++)
            {
                var element = Element(array, i);
                if (element == 0) continue;
                try
                {
                    RECT r;
                    if (NameOf(element) == name && ((delegate* unmanaged[Stdcall]<nint, RECT*, int>)Slot(element, SlotBoundingRectangle))(element, &r) >= 0) found = r;
                }
                finally { Release(element); }
            }
            return found is not null;
        });
        return found;
    }

    private static bool WithEdits(HWND window, Func<nint, int, bool> use) => WithControls(window, ControlTypeEdit, use);

    private static bool WithTabs(HWND window, Func<nint, int, bool> use) => WithControls(window, ControlTypeTabItem, use);

    private static bool WithControls(HWND window, int controlType, Func<nint, int, bool> use) => WithUia(ui =>
    {
        var root = ElementFromHandle(ui, window);
        if (root == 0) return false;
        nint isTab = 0, array = 0;
        try
        {
            isTab = IntCondition(ui, PropertyControlType, controlType);
            if (isTab == 0) return false;
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(root, SlotFindAll))(root, TreeScopeDescendants, isTab, &array) < 0 || array == 0) return false;
            int count;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(array, SlotLength))(array, &count) < 0) return false;
            return use(array, count);
        }
        finally { Release(array); Release(isTab); Release(root); }
    });

    // One UI Automation object for the whole process, created on first use: making one costs several milliseconds, and dictation
    // checks the focused field before every character. It lives in the multithreaded apartment, so any pool thread may use it.
    private static nint _sharedUi;
    private static readonly object UiGate = new();

    private static bool WithUia(Func<nint, bool> use)
    {
        try
        {
            CoInitializeEx(0, 0); // COINIT_MULTITHREADED; harmless when this thread is already initialised
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                // The shared object belongs to the multithreaded apartment and must not be called from here: use a private one.
                nint own;
                var clsid = ClsidCUIAutomation; var iid = IidIUIAutomation;
                if (CoCreateInstance(&clsid, 0, 0x17, &iid, &own) < 0 || own == 0) return false;
                try { return use(own); }
                finally { Release(own); }
            }
            var ui = SharedUi();
            return ui != 0 && use(ui);
        }
        catch (Exception) { return false; }
    }

    private static nint SharedUi()
    {
        var ui = Volatile.Read(ref _sharedUi);
        if (ui != 0) return ui;
        lock (UiGate)
        {
            if (_sharedUi != 0) return _sharedUi;
            var clsid = ClsidCUIAutomation; var iid = IidIUIAutomation;
            if (CoCreateInstance(&clsid, 0, 0x17, &iid, &ui) < 0) return 0;
            Volatile.Write(ref _sharedUi, ui); // kept for the life of the process
            return ui;
        }
    }

    private static nint ElementFromHandle(nint ui, HWND window)
    {
        nint element;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(ui, SlotElementFromHandle))(ui, (nint)window.Value, &element) < 0 ? 0 : element;
    }

    private static nint Element(nint array, int index)
    {
        nint element;
        return ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(array, SlotGetElement))(array, index, &element) < 0 ? 0 : element;
    }

    private static nint IntCondition(nint ui, int property, int value) =>
        Condition(ui, property, new Variant { Vt = VtI4, Value = value });

    private static nint StringCondition(nint ui, int property, string value)
    {
        var bstr = SysAllocString(value);
        try { return Condition(ui, property, new Variant { Vt = VtBstr, Value = bstr }); }
        finally { SysFreeString(bstr); }
    }

    private static nint Condition(nint ui, int property, Variant value)
    {
        nint condition;
        return ((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(ui, SlotCreatePropertyCondition))(ui, property, value, &condition) < 0 ? 0 : condition;
    }

    /// <summary>Gets the pattern and calls its first method (Select or Invoke).</summary>
    private static bool CallPattern(nint element, int patternId, Guid iid)
    {
        nint pattern;
        if (((delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)Slot(element, SlotGetCurrentPatternAs))(element, patternId, &iid, &pattern) < 0 || pattern == 0) return false;
        try { return ((delegate* unmanaged[Stdcall]<nint, int>)Slot(pattern, SlotFirstMethod))(pattern) >= 0; }
        finally { Release(pattern); }
    }

    private static string NameOf(nint element)
    {
        nint bstr;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(element, SlotCurrentName))(element, &bstr) < 0 || bstr == 0) return "";
        try { return (Marshal.PtrToStringBSTR(bstr) ?? "").Trim(); }
        finally { SysFreeString(bstr); }
    }

    public const int ControlTypeEditId = 50004, ControlTypeDocumentId = 50030;

    private static void* Slot(nint com, int index) => (*(void***)com)[index];

    private static void Release(nint com)
    {
        if (com != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(com, 2))(com);
    }
}

/// <summary>The focused element, as far as dictation needs to know it.</summary>
/// <param name="ValueReadOnly">Null when the element does not say.</param>
public sealed record FocusedField(int ControlType, bool IsPassword, bool? ValueReadOnly, bool HasValuePattern, string FrameworkId, string ClassName);
