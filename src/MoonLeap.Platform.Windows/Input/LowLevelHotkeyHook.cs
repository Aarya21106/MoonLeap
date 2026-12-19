using System.Runtime.InteropServices;
using System.Threading.Channels;
using MoonLeap.Core.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>Which hotkey a signal came from: Ctrl+Win (talk to MoonLeap) or the held dictation key (Right Alt).</summary>
public enum HotkeySource { Talk, Dictate }

public readonly record struct HotkeySignal(HotkeySource Source, ChordSignal Signal);

/// <summary>
/// Global Ctrl+Win chord and the Right Alt dictation key via WH_KEYBOARD_LL. The callback only updates the state machines and
/// enqueues a signal; it never blocks (Windows unhooks slow low-level hooks). A 0xE8 key tap is injected when either starts, so
/// releasing Win does not open the Start menu and releasing Alt does not open the app's menu bar. Windows' fake left Ctrl that
/// comes with AltGr (non-US layouts) is ignored, and AltGr+key typing aborts dictation and passes through untouched.
/// </summary>
public sealed class LowLevelHotkeyHook : IDisposable
{
    private const byte MaskKey = 0xE8; // unassigned virtual key
    private const uint LlkhfInjected = 0x10;
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;

    private const uint AltGrFakeCtrlScan = 0x21D;

    private readonly HotkeyChordMachine _machine = new();
    private readonly HoldKeyMachine _hold = new();
    private readonly Channel<HotkeySignal> _signals = Channel.CreateUnbounded<HotkeySignal>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly HOOKPROC _proc; // keep a reference so the delegate is not collected
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private Exception? _startError;

    private volatile Action<bool>? _answerSink; // non-null while a yes/no question is waiting
    private int _swallowedVk;                    // answer key whose key-up must also be swallowed
    private long _lastOtherKeyDown;              // last real key press other than Y (typing in progress)

    /// <summary>A Y this soon after another key is typing, not an answer: it passes through to the app.</summary>
    public const int DeliberateYesMs = 800;

    public LowLevelHotkeyHook() => _proc = HookCallback;

    /// <summary>
    /// While a sink is set, a bare Y (with no other key pressed in the previous 800 ms) answers yes and a bare N or Esc answers no, whichever app has focus; the key is swallowed so it
    /// does not also type into that app. Pass null when the question is over.
    /// </summary>
    public void CaptureAnswers(Action<bool>? sink) => _answerSink = sink;

    /// <summary>
    /// Esc pressed twice within a second (the agent's stop key). Raised on a thread-pool thread, never on the hook thread; Esc itself is
    /// not swallowed. Auto-repeat while Esc is held does not count, and MoonLeap's own injected Esc never triggers it.
    /// </summary>
    public event Action? EscapeTwice;
    private long _lastEscDown;
    private bool _escHeld;

    private void TrackEscape(bool down, bool up)
    {
        if (up) { _escHeld = false; return; }
        if (!down || _escHeld) return; // auto-repeat
        _escHeld = true;
        long now = Environment.TickCount64;
        if (_lastEscDown != 0 && now - _lastEscDown <= 1000)
        {
            _lastEscDown = 0;
            if (EscapeTwice is { } handler) ThreadPool.QueueUserWorkItem(_ => handler());
        }
        else _lastEscDown = now;
    }

    /// <summary>Every real (not injected, not MoonLeap's own) key press and release: the vk and whether it went down. Called on the hook thread, so it must be quick.</summary>
    public Action<uint, bool>? KeyObserver;

    public ChannelReader<HotkeySignal> Signals => _signals.Reader;

    /// <summary>Whether holding Right Alt dictates (Settings → Dictation). Read on every key event.</summary>
    public bool DictationKeyEnabled { get => _dictationKeyEnabled; set => _dictationKeyEnabled = value; }
    private volatile bool _dictationKeyEnabled = true;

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
            if ((info.flags & (KBDLLHOOKSTRUCT_FLAGS)LlkhfInjected) == 0 && !MoonLeap.Core.Agent.TakeoverDetector.IsOurs(info.dwExtraInfo)) // ignore injected keys, ours above all
            {
                bool down = wParam == WmKeyDown || wParam == WmSysKeyDown;
                bool up = wParam == WmKeyUp || wParam == WmSysKeyUp;
                if (down || up) { try { KeyObserver?.Invoke(info.vkCode, down); } catch (Exception) { } }
                if (info.vkCode == 0x1B) TrackEscape(down, up); // before the answer keys, which may swallow Esc
                if (up && _swallowedVk == (int)info.vkCode) { _swallowedVk = 0; return new LRESULT(1); }
                if (down)
                {
                    bool answered = TryAnswerKey(info.vkCode);
                    if (info.vkCode != 0x59) _lastOtherKeyDown = Environment.TickCount64;
                    if (answered) return new LRESULT(1);
                }
                bool altGrCtrl = info.vkCode == 0xA2 && info.scanCode == AltGrFakeCtrlScan; // not a real Ctrl press
                if ((down || up) && !altGrCtrl)
                {
                    var result = _machine.Process(Classify(info.vkCode), down);
                    if (result.InjectMask) InjectMaskKey();
                    if (result.Signal != ChordSignal.None) _signals.Writer.TryWrite(new HotkeySignal(HotkeySource.Talk, result.Signal));
                }
                if (down || up)
                {
                    // Always fed, so it knows which keys are held even while dictation is switched off; a start is only
                    // reported (and the mask key only sent) while it is on. The host ignores an end it never saw start.
                    var key = altGrCtrl ? HoldKey.Ignore : info.vkCode == 0xA5 ? HoldKey.RightAlt : HoldKey.Other; // VK_RMENU
                    if (key == HoldKey.RightAlt && down && !_hold.IsActive) _hold.ForgetReleased(vk => Held((int)vk));
                    var result = _hold.Process(key, down, info.vkCode);
                    bool on = _dictationKeyEnabled;
                    if (result.InjectMask && on) InjectMaskKey();
                    if (result.Signal != ChordSignal.None && (on || result.Signal != ChordSignal.Started))
                        _signals.Writer.TryWrite(new HotkeySignal(HotkeySource.Dictate, result.Signal));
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
        // Yes must be deliberate: a Y in the middle of typing ("yesterday") is a letter, not consent. No and Esc always count.
        if (yes == true && Environment.TickCount64 - _lastOtherKeyDown < DeliberateYesMs) return false;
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
            inputs[i].Anonymous.ki.dwExtraInfo = MoonLeap.Core.Agent.TakeoverDetector.InputTag;
        }
        PInvoke.SendInput(new ReadOnlySpan<INPUT>(inputs, 2), sizeof(INPUT));
    }

    public void Dispose()
    {
        if (_threadId != 0) PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread?.Join(1000);
    }
}
