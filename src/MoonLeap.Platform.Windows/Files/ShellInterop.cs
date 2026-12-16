using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Files;

/// <summary>Plain Win32 and COM entry points for the files commands. COM objects are called by vtable slot, as in DesktopApi (no ComImport, so it works in a Native AOT build).</summary>
internal static unsafe class ShellInterop
{
    public const uint ClsctxAll = 0x17;
    public const uint CoinitApartmentThreaded = 2;
    public const uint SvgioSelection = 1;
    public const uint SigdnFileSysPath = 0x80058000;
    public const ushort VtI4 = 3;
    public const uint CfUnicodeText = 13;

    /// <summary>A VARIANT, passed by value (the x64 ABI hands a 16-byte struct over by pointer, which is what IShellWindows.Item expects).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Variant { public ushort Vt, R1, R2, R3; public long Data; }

    [DllImport("ole32.dll")] public static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32.dll")] public static extern void CoUninitialize();
    [DllImport("ole32.dll")] public static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);
    [DllImport("ole32.dll")] public static extern void CoTaskMemFree(nint memory);
    [DllImport("shell32.dll")] public static extern int SHGetKnownFolderPath(Guid* id, uint flags, nint token, nint* path);
    [DllImport("shell32.dll")] public static extern int SHParseDisplayName(char* name, nint bindContext, nint* pidl, uint attributesIn, uint* attributesOut);
    [DllImport("shell32.dll")] public static extern int SHOpenFolderAndSelectItems(nint pidlFolder, uint count, nint* items, uint flags);
    [DllImport("oleaut32.dll")] public static extern void SysFreeString(nint bstr);
    [DllImport("shell32.dll")] public static extern int SHGetPropertyStoreForWindow(nint window, Guid* iid, nint* store);
    [DllImport("ole32.dll")] public static extern int PropVariantClear(byte* value);

    [DllImport("user32.dll", SetLastError = true)] public static extern int OpenClipboard(nint owner);
    [DllImport("user32.dll")] public static extern int EmptyClipboard();
    [DllImport("user32.dll")] public static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll")] public static extern int CloseClipboard();
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW")]
    public static extern nint CreateWindowEx(uint exStyle, char* className, char* title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] public static extern int DestroyWindow(nint window);
    [DllImport("kernel32.dll")] public static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] public static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] public static extern int GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] public static extern nint GlobalFree(nint memory);

    public static nint Slot(nint obj, int index) => ((nint*)*(nint*)obj)[index];

    /// <summary>QueryInterface (slot 0). Zero when the object does not support it.</summary>
    public static nint Query(nint obj, Guid iid)
    {
        nint result;
        return ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(obj, 0))(obj, &iid, &result) >= 0 ? result : 0;
    }

    public static void Release(nint obj) { if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(obj, 2))(obj); }

    /// <summary>Runs <paramref name="work"/> on a fresh single-threaded-apartment thread with COM started, which the shell's objects expect. Null if it throws or takes longer than the limit.</summary>
    public static T? OnShellThread<T>(Func<T?> work, int timeoutMs = 5000) where T : class
    {
        T? result = null;
        var thread = new Thread(() =>
        {
            // A negative result (COM already started in another mode on this thread) is fine: the calls below work either way.
            bool started = CoInitializeEx(0, CoinitApartmentThreaded) >= 0;
            try { result = work(); }
            catch (Exception) { result = null; }
            finally { if (started) CoUninitialize(); }
        }) { IsBackground = true, Name = "MoonLeap shell" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(timeoutMs) ? result : null;
    }

    public static string? TakeString(nint text)
    {
        if (text == 0) return null;
        try { return Marshal.PtrToStringUni(text); }
        finally { CoTaskMemFree(text); }
    }
}
