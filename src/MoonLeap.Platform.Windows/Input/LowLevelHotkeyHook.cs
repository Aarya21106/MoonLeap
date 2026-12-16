using System.Runtime.InteropServices;
using System.Threading.Channels;
using MoonLeap.Core.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>
/// Global Ctrl+Win chord via WH_KEYBOARD_LL. The callback only updates the state machine and enqueues a signal;
/// it never blocks (Windows unhooks slow low-level hooks). A 0xE8 key tap is injected at chord start so
/// releasing Win does not open the Start menu.
/// </summary>
public sealed class LowLevelHotkeyHook : IDisposable
{
    private const byte MaskKey = 0xE8; // unassigned virtual key
    private const uint LlkhfInjected = 0x10;
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;

    private readonly HotkeyChordMachine _machine = new();
    private readonly Channel<ChordSignal> _signals = Channel.CreateUnbounded<ChordSignal>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly HOOKPROC _proc; // keep a reference so the delegate is not collected
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private Exception? _startError;

    private volatile Action<bool>? _answerSink; // non-null while a yes/no question is waiting
    private int _swallowedVk;                    // answer key whose key-up must also be swallowed

    public LowLevelHotkeyHook() => _proc = HookCallback;

    /// <summary>
    /// While a sink is set, a bare Y answers yes and a bare N or Esc answers no, whichever app has focus; the key is swallowed so it
    /// does not also type into that app. Pass null when the question is over.
    /// </summary>
    public void CaptureAnswers(Action<bool>? sink) => _answerSink = sink;

    public ChannelReader<ChordSignal> Signals => _signals.Reader;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "MoonLeap.KeyboardHook", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
        if (_startError is not null) throw new InvalidOperationException("Could not install keyboard hook.", _startError);
    }

    private void Run()
    {
        try
        {
            _threadId = PInvoke.GetCurrentThreadId();
            using var module = PInvoke.GetModuleHandle((string?)null);
            var hook = PInvoke.SetWindowsHookEx(
                WINDOWS_HOOK_ID.WH_KEYBOARD_LL, _proc, new HINSTANCE(module.DangerousGetHandle()), 0);
            if (hook.IsNull) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            _ready.Set();

            try
            {
                while (PInvoke.GetMessage(out _, HWND.Null, 0, 0) > 0)
                {
                    // The hook is driven by this thread's message queue; nothing to dispatch.
                }
            }
            finally
            {
                PInvoke.UnhookWindowsHookEx(hook);
            }
        }
        catch (Exception ex)
        {
            _startError = ex;
            _ready.Set();
        }
        finally
        {
            _signals.Writer.TryComplete();
        }
    }

    private LRESULT HookCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((info.flags & (KBDLLHOOKSTRUCT_FLAGS)LlkhfInjected) == 0) // ignore our own injected mask key
            {
                bool down = wParam == WmKeyDown || wParam == WmSysKeyDown;
                bool up = wParam == WmKeyUp || wParam == WmSysKeyUp;
                if (up && _swallowedVk == (int)info.vkCode) { _swallowedVk = 0; return new LRESULT(1); }
                if (down && TryAnswerKey(info.vkCode)) return new LRESULT(1);
                if (down || up)
                {
                    var result = _machine.Process(Classify(info.vkCode), down);
                    if (result.InjectMask) InjectMaskKey();
                    if (result.Signal != ChordSignal.None) _signals.Writer.TryWrite(result.Signal);
                }
            }
        }
        // Never swallow keys: Win+<key> system shortcuts must keep working.
        return PInvoke.CallNextHookEx(HHOOK.Null, nCode, wParam, lParam);
    }

    private bool TryAnswerKey(uint vk)
    {
        var sink = _answerSink;
        if (sink is null || _machine.IsActive) return false;
        bool? yes = vk switch { 0x59 => true, 0x4E or 0x1B => false, _ => null }; // Y, N, Esc
        if (yes is null) return false;
        // Ctrl/Alt/Win+Y is somebody's shortcut, not an answer.
        if (Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C)) return false;
        _swallowedVk = (int)vk;
        sink(yes.Value);
        return true;
    }

    private static bool Held(int vk) => (PInvoke.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static ChordKey Classify(uint vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => ChordKey.Ctrl, // VK_CONTROL, VK_LCONTROL, VK_RCONTROL
        0x5B or 0x5C => ChordKey.Win,          // VK_LWIN, VK_RWIN
        _ => ChordKey.Other,
    };

    private static unsafe void InjectMaskKey()
    {
        var inputs = stackalloc INPUT[2];
        for (int i = 0; i < 2; i++)
        {
            inputs[i].type = INPUT_TYPE.INPUT_KEYBOARD;
            inputs[i].Anonymous.ki.wVk = (VIRTUAL_KEY)MaskKey;
            inputs[i].Anonymous.ki.dwFlags = i == 0 ? 0 : KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP;
        }
        PInvoke.SendInput(new ReadOnlySpan<INPUT>(inputs, 2), sizeof(INPUT));
    }

    public void Dispose()
    {
        if (_threadId != 0) PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread?.Join(1000);
    }
}
