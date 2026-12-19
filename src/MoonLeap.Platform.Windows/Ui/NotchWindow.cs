using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// The notch: a click-through, always-on-top layered window at the top centre of the screen, plus the tray icon.
/// Runs on its own message-loop thread. At rest it is a tiny pill and costs no CPU (no timers are running); while
/// something is happening it grows to fit the text, animates, and shrinks back when done.
/// </summary>
public sealed unsafe class NotchWindow : INotch, IDisposable
{
    private const uint WmState = PInvoke.WM_APP + 1, WmTray = PInvoke.WM_APP + 2, WmReconfigure = PInvoke.WM_APP + 3, WmPaused = PInvoke.WM_APP + 4;
    private const uint IdAnimate = 1, IdLinger = 2, FrameMs = 16;
    private const int CmdSettings = 1, CmdPause = 2, CmdQuit = 3, CmdGetStarted = 4;
    private const string ClassName = "MoonLeapNotchWindow";

    private readonly Func<MoonLeapSettings> _settings;
    private readonly object _lock = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly WNDPROC _wndProc;
    private Thread? _thread;
    private HWND _hwnd;
    private NotchStatus _pending = new(NotchKind.Idle);
    private volatile float _levelInput;
    private bool _paused;
    private bool _disposed;

    // UI-thread state
    private NotchRenderer? _renderer;
    private NotchStatus _status = new(NotchKind.Idle);
    private float _curW, _curH, _targetW, _targetH, _fade = 1, _level;
    private long _lastTick;
    private readonly long _startTick = Stopwatch.GetTimestamp();
    private HDC _memDc;
    private HBITMAP _dib, _oldBitmap;
    private byte* _bits;
    private int _bufW, _bufH;
    private float _bufScale;
    private bool _visible, _animTimerOn, _trayAdded;
    private nint _trayIcon;
    private uint _taskbarCreated;

    public NotchWindow(Func<MoonLeapSettings> settings)
    {
        _settings = settings;
        _wndProc = WindowProc;
    }

    public event Action? SettingsRequested;
    /// <summary>"Get started…" in the tray menu: opens Settings on the setup page. Shown while <see cref="ShowGetStarted"/> says setup is not complete.</summary>
    public event Action? GetStartedRequested;
    /// <summary>Asked each time the tray menu opens; true adds "Get started…" at the top.</summary>
    public Func<bool>? ShowGetStarted { get; set; }
    public event Action<bool>? PauseToggled;
    public event Action? QuitRequested;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "MoonLeap.Notch" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    public void Show(NotchKind kind, string title = "", string detail = "")
    {
        lock (_lock) _pending = new NotchStatus(kind, title, detail);
        Post(WmState, 0);
    }

    public void SetLevel(float level) => _levelInput = level;

    /// <summary>Re-reads the settings (size, display, visibility...) and redraws.</summary>
    public void Reconfigure() => Post(WmReconfigure, 0);

    /// <summary>Updates the tray menu when pause is toggled from somewhere else.</summary>
    public void SetPaused(bool paused) => Post(WmPaused, paused ? 1u : 0u);

    private void Post(uint message, nuint wParam)
    {
        var hwnd = _hwnd;
        if (!_disposed && hwnd != HWND.Null) PInvoke.PostMessage(hwnd, message, wParam, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var hwnd = _hwnd;
        if (hwnd != HWND.Null) PInvoke.PostMessage(hwnd, PInvoke.WM_CLOSE, 0, 0);
        _thread?.Join(1500);
    }

    private void Run()
    {
        try
        {
            PInvoke.SetProcessDpiAwarenessContext(new DPI_AWARENESS_CONTEXT(-4)); // PER_MONITOR_AWARE_V2
            _renderer = new NotchRenderer();
            var instance = PInvoke.GetModuleHandle((string?)null);
            fixed (char* className = ClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = 80, // sizeof(WNDCLASSEXW) on x64; the struct holds a managed delegate, so sizeof is not allowed
                    lpfnWndProc = _wndProc,
                    hInstance = new HINSTANCE(instance.DangerousGetHandle()),
                    lpszClassName = className,
                    hCursor = PInvoke.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW),
                };
                PInvoke.RegisterClassEx(in wc);
            }
            _hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TRANSPARENT,
                ClassName, ClassName, WINDOW_STYLE.WS_POPUP, 0, 0, 1, 1, HWND.Null, null, null, null);
            CaptureExclusion.Apply((nint)_hwnd.Value);
            _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
            AddTrayIcon();
            ApplyStatus(new NotchStatus(NotchKind.Idle));
        }
        finally { _ready.Set(); }

        while (PInvoke.GetMessage(out var msg, HWND.Null, 0, 0))
        {
            PInvoke.TranslateMessage(in msg);
            PInvoke.DispatchMessage(in msg);
        }

        ReleaseBuffer();
        _renderer?.Dispose();
    }

    private LRESULT WindowProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WmState:
                NotchStatus next;
                lock (_lock) next = _pending;
                ApplyStatus(next);
                return (LRESULT)0;

            case WmReconfigure:
                ApplyStatus(_status);
                return (LRESULT)0;

            case WmPaused:
                _paused = wParam != 0;
                return (LRESULT)0;

            case PInvoke.WM_TIMER:
                if (wParam == IdAnimate) Tick();
                else if (wParam == IdLinger) { PInvoke.KillTimer(hwnd, IdLinger); ApplyStatus(new NotchStatus(NotchKind.Idle)); }
                return (LRESULT)0;

            case WmTray:
                var mouse = (uint)(lParam.Value & 0xFFFF);
                if (mouse == PInvoke.WM_LBUTTONUP) SettingsRequested?.Invoke();
                else if (mouse is PInvoke.WM_RBUTTONUP or PInvoke.WM_CONTEXTMENU) ShowTrayMenu();
                return (LRESULT)0;

            case PInvoke.WM_CLOSE:
                PInvoke.DestroyWindow(hwnd);
                return (LRESULT)0;

            case PInvoke.WM_DESTROY:
                RemoveTrayIcon();
                PInvoke.KillTimer(hwnd, IdAnimate);
                PInvoke.KillTimer(hwnd, IdLinger);
                PInvoke.PostQuitMessage(0);
                return (LRESULT)0;
        }

        if (_taskbarCreated != 0 && message == _taskbarCreated) { _trayAdded = false; AddTrayIcon(); return (LRESULT)0; } // Explorer restarted
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    // ---- state and animation (UI thread) ----

    private void ApplyStatus(NotchStatus requested)
    {
        var settings = _settings();
        var status = Filter(requested, settings.Notch);
        var kindChanged = status.Kind != _status.Kind;
        _status = status;

        var scale = CurrentScale(settings.Notch, out _, out _);
        var hidden = !settings.Notch.Enabled || (status.Kind == NotchKind.Idle && settings.Notch.Idle == IdleStyle.Hidden);
        if (hidden) { _targetW = _targetH = 0; }
        else if (status.Kind == NotchKind.Idle) { _targetW = NotchRenderer.IdleWidth * scale; _targetH = NotchRenderer.IdleHeight * scale; }
        else { _targetW = _renderer!.PreferredWidth(status, scale); _targetH = NotchRenderer.PreferredHeight(status.Kind) * scale; }

        if (kindChanged && status.Kind != NotchKind.Idle) _fade = settings.Notch.Animations ? 0 : 1;
        if (_curW <= 0 && _targetW > 0) { _curW = Math.Min(_targetW, NotchRenderer.IdleWidth * scale); _curH = Math.Min(_targetH, NotchRenderer.IdleHeight * scale); }

        PInvoke.KillTimer(_hwnd, IdLinger);
        if (NotchPolicy.Linger(status.Kind, settings.Notch.ResultSeconds) is { } linger)
            PInvoke.SetTimer(_hwnd, IdLinger, (uint)linger.TotalMilliseconds, null);

        _lastTick = Stopwatch.GetTimestamp();
        EnsureAnimating();
        Tick();
    }

    // Keeps the notch within what the user chose to see.
    private static NotchStatus Filter(NotchStatus s, NotchSettings n)
    {
        switch (s.Kind)
        {
            case NotchKind.Listening:
                return new(NotchKind.Listening, n.ShowTranscript && s.Detail.Length > 0 ? NotchPolicy.TailForDisplay(s.Detail, 44) : "Listening…");
            case NotchKind.Working when !n.ShowActions:
                return new(NotchKind.Working, "Working…");
            case NotchKind.Success when !n.ShowActions:
                return new(NotchKind.Success, "Done");
            default:
                return s;
        }
    }

    private void EnsureAnimating()
    {
        if (_animTimerOn) return;
        PInvoke.SetTimer(_hwnd, IdAnimate, FrameMs, null);
        _animTimerOn = true;
    }

    private void Tick()
    {
        var settings = _settings();
        var now = Stopwatch.GetTimestamp();
        var dt = (float)Math.Min(0.1, (now - _lastTick) / (double)Stopwatch.Frequency);
        _lastTick = now;

        var animate = settings.Notch.Animations;
        var k = animate ? 1f - (float)Math.Exp(-dt * 17f) : 1f;
        _curW = Approach(_curW, _targetW, k);
        _curH = Approach(_curH, _targetH, k);
        _fade = animate ? Math.Min(1f, _fade + dt / 0.16f) : 1f;
        _level = Math.Max(_levelInput, _level - dt * 2.5f); // fast attack, slow release

        var settled = _curW == _targetW && _curH == _targetH && _fade >= 1f;
        var moving = NotchPolicy.IsAnimated(_status.Kind) && animate && _targetW > 0;

        if (_targetW <= 0 && _curW < 2) { Hide(); StopAnimating(); return; }
        Render(settings);
        if (settled && !moving) StopAnimating();
    }

    private static float Approach(float current, float target, float k)
    {
        var next = current + (target - current) * k;
        return Math.Abs(target - next) < 0.4f ? target : next;
    }

    private void StopAnimating()
    {
        if (!_animTimerOn) return;
        PInvoke.KillTimer(_hwnd, IdAnimate);
        _animTimerOn = false;
    }

    private float CurrentScale(NotchSettings n, out RECT monitor, out HMONITOR hmon)
    {
        Point point = default;
        if (n.Display == NotchDisplay.CursorDisplay) PInvoke.GetCursorPos(out point);
        hmon = PInvoke.MonitorFromPoint(point, n.Display == NotchDisplay.CursorDisplay ? MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST : MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(hmon, ref info);
        monitor = info.rcMonitor;
        uint dpi = 96;
        if (PInvoke.GetDpiForMonitor(hmon, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var dpiX, out _).Succeeded) dpi = dpiX;
        return dpi / 96f * (n.Size == NotchSize.Compact ? 0.85f : 1f);
    }

    // ---- drawing ----

    private void EnsureBuffer(float scale)
    {
        if (_dib != HBITMAP.Null && Math.Abs(_bufScale - scale) < 0.001f) return;
        ReleaseBuffer();
        _bufScale = scale;
        _bufW = (int)Math.Ceiling(NotchRenderer.MaxWidth * scale) + 4;
        _bufH = (int)Math.Ceiling(NotchRenderer.MaxHeight * scale) + 4;
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = _bufW;
        info.bmiHeader.biHeight = -_bufH; // top-down
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        void* bits;
        _dib = PInvoke.CreateDIBSection(HDC.Null, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        _bits = (byte*)bits;
        _memDc = PInvoke.CreateCompatibleDC(HDC.Null);
        _oldBitmap = new HBITMAP(PInvoke.SelectObject(_memDc, _dib).Value);
    }

    private void ReleaseBuffer()
    {
        if (_memDc != HDC.Null)
        {
            PInvoke.SelectObject(_memDc, _oldBitmap);
            PInvoke.DeleteDC(_memDc);
            _memDc = HDC.Null;
        }
        if (_dib != HBITMAP.Null) { PInvoke.DeleteObject(_dib); _dib = HBITMAP.Null; }
        _bits = null;
    }

    private void Render(MoonLeapSettings settings)
    {
        var scale = CurrentScale(settings.Notch, out var monitor, out _);
        EnsureBuffer(scale);

        var w = Math.Max(1, (int)Math.Round(_curW));
        var h = Math.Max(1, (int)Math.Round(_curH));
        var time = (Stopwatch.GetTimestamp() - _startTick) / (double)Stopwatch.Frequency;
        var frame = new NotchFrame(_status, w, h, scale, time, _level, _fade, settings.Notch.ShowMicLevel);
        _renderer!.Draw(_bits, _bufW * 4, _bufW, _bufH, in frame);

        if (!_visible)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            _visible = true;
        }
        PInvoke.SetWindowPos(_hwnd, HWND.HWND_TOPMOST, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

        var destination = new Point(monitor.left + (monitor.right - monitor.left - w) / 2, monitor.top);
        var size = new SIZE { cx = w, cy = h };
        var source = new Point();
        var blend = new BLENDFUNCTION { BlendOp = 0 /* AC_SRC_OVER */, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
        PInvoke.UpdateLayeredWindow(_hwnd, HDC.Null, destination, size, _memDc, source, default, blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
    }

    private void Hide()
    {
        if (!_visible) return;
        PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
        _visible = false;
    }

    // ---- tray icon ----

    private void AddTrayIcon()
    {
        if (_trayAdded) return;
        _trayIcon = _trayIcon != 0 ? _trayIcon : BrandIcon.CreateHIcon(32);
        var data = TrayData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = WmTray;
        data.hIcon = (HICON)_trayIcon;
        "MoonLeap".AsSpan().CopyTo(data.szTip.AsSpan());
        _trayAdded = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data);
    }

    private NOTIFYICONDATAW TrayData() => new() { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _hwnd, uID = 1 };

    private void RemoveTrayIcon()
    {
        if (_trayAdded) { var data = TrayData(); PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data); _trayAdded = false; }
        if (_trayIcon != 0) { PInvoke.DestroyIcon((HICON)_trayIcon); _trayIcon = 0; }
    }

    private static void AddMenuItem(HMENU menu, int id, string text)
    {
        fixed (char* p = text) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, (nuint)id, p);
    }

    private void ShowTrayMenu()
    {
        var menu = PInvoke.CreatePopupMenu();
        if (ShowGetStarted?.Invoke() == true) AddMenuItem(menu, CmdGetStarted, "Get started…");
        AddMenuItem(menu, CmdSettings, "Settings…");
        AddMenuItem(menu, CmdPause, _paused ? "Resume MoonLeap" : "Pause MoonLeap");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (PCWSTR)null);
        AddMenuItem(menu, CmdQuit, "Quit MoonLeap");
        PInvoke.GetCursorPos(out var at);
        PInvoke.SetForegroundWindow(_hwnd); // required, or the menu does not close when clicking elsewhere
        var command = (int)PInvoke.TrackPopupMenu(menu, TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON, at.X, at.Y, 0, _hwnd, null).Value;
        PInvoke.PostMessage(_hwnd, PInvoke.WM_NULL, 0, 0);
        PInvoke.DestroyMenu(menu);

        switch (command)
        {
            case CmdSettings: SettingsRequested?.Invoke(); break;
            case CmdGetStarted: GetStartedRequested?.Invoke(); break;
            case CmdPause: _paused = !_paused; PauseToggled?.Invoke(_paused); break;
            case CmdQuit: QuitRequested?.Invoke(); break;
        }
    }
}
