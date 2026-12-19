using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>
/// A WH_MOUSE_LL hook that only watches (it never swallows): reports moves, button presses and wheel turns with the record's
/// dwExtraInfo, so <see cref="MoonLeap.Core.Agent.TakeoverDetector"/> can tell the user's mouse from MoonLeap's own tagged input.
/// The callback does no work beyond the handler, which must be quick and must not block.
/// </summary>
public sealed class LowLevelMouseHook : IDisposable
{
    private const uint WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmRButtonDown = 0x0204, WmMButtonDown = 0x0207, WmMouseWheel = 0x020A, WmXButtonDown = 0x020B, WmMouseHWheel = 0x020E;

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct { public int X, Y; public uint MouseData, Flags, Time; public nuint ExtraInfo; }

    private readonly HOOKPROC _proc; // keep a reference so the delegate is not collected
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private Exception? _startError;

    /// <summary>A move to (x, y), in physical pixels; the extra info of the record.</summary>
    public Action<int, int, nuint>? Moved;
    /// <summary>A button press or a wheel turn; the extra info of the record.</summary>
    public Action<nuint>? Pressed;

    public LowLevelMouseHook() => _proc = HookCallback;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "MoonLeap.MouseHook", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
        if (_startError is not null) throw new InvalidOperationException("Could not install mouse hook.", _startError);
    }

    private void Run()
    {
        try
        {
            _threadId = PInvoke.GetCurrentThreadId();
            using var module = PInvoke.GetModuleHandle((string?)null);
            var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, _proc, new HINSTANCE(module.DangerousGetHandle()), 0);
            if (hook.IsNull) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            _ready.Set();
            try { while (PInvoke.GetMessage(out _, HWND.Null, 0, 0) > 0) { } }
            finally { PInvoke.UnhookWindowsHookEx(hook); }
        }
        catch (Exception ex)
        {
            _startError = ex;
            _ready.Set();
        }
    }

    private LRESULT HookCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                uint message = (uint)wParam.Value;
                if (message == WmMouseMove) Moved?.Invoke(info.X, info.Y, info.ExtraInfo);
                else if (message is WmLButtonDown or WmRButtonDown or WmMButtonDown or WmXButtonDown or WmMouseWheel or WmMouseHWheel) Pressed?.Invoke(info.ExtraInfo);
            }
            catch (Exception) { /* a watcher never breaks the user's mouse */ }
        }
        return PInvoke.CallNextHookEx(HHOOK.Null, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_threadId != 0) PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread?.Join(1000);
    }
}
