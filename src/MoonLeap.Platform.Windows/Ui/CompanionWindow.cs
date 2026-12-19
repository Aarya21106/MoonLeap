using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// The Moon companion: a click-through, never-focused, topmost layered window that rests beside the mouse pointer (or in a
/// corner) and shows what MoonLeap is doing. It flies to points it is sent to (<see cref="FlyTo"/>), along Clicky-style arcs.
/// Runs on its own thread. Hidden (and costing no CPU) while MoonLeap is idle; while shown it polls the pointer at about 30 Hz
/// and draws at 60 fps only while something moves. Stays out of full-screen games and presentations.
/// </summary>
public sealed unsafe partial class CompanionWindow : IDisposable
{
    private const uint WmState = PInvoke.WM_APP + 11, WmFly = PInvoke.WM_APP + 12, WmRest = PInvoke.WM_APP + 13, WmReconfigure = PInvoke.WM_APP + 14;
    private const uint IdFrame = 1, IdFollow = 2, FrameMs = 16, FollowMs = 33;
    private const double TypeCharsPerSecond = 45, FadeSeconds = 0.25, DoneLingerSeconds = 1.6;
    private const string ClassName = "MoonLeapCompanionWindow";

    private readonly Func<MoonLeapSettings> _settings;
    private readonly object _lock = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly WNDPROC _wndProc;
    private readonly long _startTick = Stopwatch.GetTimestamp();
    private Thread? _thread;
    private HWND _hwnd;
    private bool _disposed;

    // Posted from other threads, read on the UI thread.
    private NotchKind _pendingKind = NotchKind.Idle;
    private string _pendingTitle = "";
    private volatile bool _paused;
    private volatile float _levelInput;
    private Vec2 _pendingFlyTo;
    private string _pendingFlyLabel = "";

    // UI-thread state.
    private CompanionRenderer? _renderer;
    private readonly CompanionDirector _director = new();
    private string _label = "";
    private double _labelSince;
    private CompanionFlight? _flight;
    private bool _holding;            // arrived somewhere it was sent; stays there until told to rest
    private Vec2 _pos;                // centre of the moon, screen pixels
    private bool _hasPos;
    private float _alpha;             // 0..1 window fade
    private float _level;
    private double _lastTime;
    private bool _visible, _frameTimerOn, _followTimerOn, _hiddenForFullScreen;
    private int _fullScreenCheck;
    private HDC _memDc;
    private HBITMAP _dib, _oldBitmap;
    private byte* _bits;
    private int _bufW, _bufH;
    private float _bufScale;
    private Vec2 _published;          // _pos as last drawn, for MoonPosition (read from other threads under _lock)

    public CompanionWindow(Func<MoonLeapSettings> settings)
    {
        _settings = settings;
        _wndProc = WindowProc;
    }

    /// <summary>The window handle (for checks such as "clicks pass through it").</summary>
    public nint Handle => (nint)_hwnd.Value;

    /// <summary>The centre of the moon on screen, in pixels (for checks and for agent pointing).</summary>
    public (double X, double Y) MoonPosition { get { lock (_lock) return (_published.X, _published.Y); } }

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "MoonLeap.Companion" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>Follows the notch: the state (and the label in the bubble) comes from what the notch shows.</summary>
    public void Show(NotchKind kind, string title = "")
    {
        lock (_lock) { _pendingKind = kind; _pendingTitle = title; }
        Post(WmState);
    }

    public void SetLevel(float level) => _levelInput = level;

    public void SetPaused(bool paused) { _paused = paused; Post(WmState); }

    /// <summary>Flies the moon to a point on screen (pixels) and keeps it there, with a label, until <see cref="Rest"/>.</summary>
    public void FlyTo(int x, int y, string label = "")
    {
        lock (_lock) { _pendingFlyTo = new Vec2(x, y); _pendingFlyLabel = label; }
        Post(WmFly);
    }

    /// <summary>Lets the moon fly back to its resting place beside the pointer.</summary>
    public void Rest() => Post(WmRest);

    /// <summary>Re-reads the settings (on/off, size, placement, motion).</summary>
    public void Reconfigure() => Post(WmReconfigure);

    private void Post(uint message)
    {
        var hwnd = _hwnd;
        if (!_disposed && hwnd != HWND.Null) PInvoke.PostMessage(hwnd, message, 0, 0);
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
            // Per-monitor DPI on this thread, whatever the rest of the process does.
            PInvoke.SetThreadDpiAwarenessContext(new DPI_AWARENESS_CONTEXT(-4)); // PER_MONITOR_AWARE_V2
            _renderer = new CompanionRenderer();
            var instance = PInvoke.GetModuleHandle((string?)null);
            fixed (char* className = ClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = 80, // sizeof(WNDCLASSEXW) on x64; the struct holds a managed delegate, so sizeof is not allowed
                    lpfnWndProc = _wndProc,
                    hInstance = new HINSTANCE(instance.DangerousGetHandle()),
                    lpszClassName = className,
                };
                PInvoke.RegisterClassEx(in wc);
            }
            _hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TRANSPARENT,
                ClassName, "MoonLeap Moon", WINDOW_STYLE.WS_POPUP, 0, 0, 1, 1, HWND.Null, null, null, null);
            CaptureExclusion.Apply((nint)_hwnd.Value);
            _lastTime = Now();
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

    private double Now() => (Stopwatch.GetTimestamp() - _startTick) / (double)Stopwatch.Frequency;

    private LRESULT WindowProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WmState:
            {
                NotchKind kind; string title;
                lock (_lock) { kind = _pendingKind; title = _pendingTitle; }
                if (_director.Update(kind, _paused, Now(), title) && !_holding) { _label = _director.Label; _labelSince = Now(); }
                if (_director.State == CompanionState.Idle && _holding) _holding = false; // the job is over: come back
                Wake();
                return (LRESULT)0;
            }
            case WmFly:
            {
                Vec2 to; string label;
                lock (_lock) { to = _pendingFlyTo; label = _pendingFlyLabel; }
                var now = Now();
                if (!_hasPos) { _pos = RestTarget(out _); _hasPos = true; }
                _flight = CompanionFlight.Start(_pos, to, now, _settings().Companion.Motion);
                _holding = true;
                _label = CompanionDirector.Shorten(label);
                _labelSince = now;
                Wake();
                return (LRESULT)0;
            }
            case WmRest:
                if (_holding) { _holding = false; _flight = CompanionFlight.Start(_pos, RestTarget(out _), Now(), _settings().Companion.Motion); _label = _director.Label; _labelSince = Now(); }
                Wake();
                return (LRESULT)0;

            case WmReconfigure:
                Wake();
                return (LRESULT)0;

            case PInvoke.WM_TIMER:
                Tick();
                return (LRESULT)0;

            case PInvoke.WM_CLOSE:
                PInvoke.DestroyWindow(hwnd);
                return (LRESULT)0;

            case PInvoke.WM_DESTROY:
                PInvoke.KillTimer(hwnd, IdFrame);
                PInvoke.KillTimer(hwnd, IdFollow);
                PInvoke.PostQuitMessage(0);
                return (LRESULT)0;
        }
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    // ---- behaviour (UI thread) ----

    private bool WantsVisible(CompanionSettings c, double now) =>
        c.Enabled && !_hiddenForFullScreen && (_holding || _flight is not null && !_flight.IsDoneAt(now) || _director.State switch
        {
            CompanionState.Idle => false,
            CompanionState.Done => now - _director.EnteredAt < DoneLingerSeconds,
            _ => true,
        });

    private void Wake()
    {
        _lastTime = Now();
        Tick();
    }

    private void Tick()
    {
        var settings = _settings();
        var c = settings.Companion;
        var now = Now();
        var dt = Math.Clamp(now - _lastTime, 0, 0.1);
        _lastTime = now;

        if (++_fullScreenCheck >= 30 || !_visible) { _fullScreenCheck = 0; _hiddenForFullScreen = FullScreenAppInFront(); }

        var show = WantsVisible(c, now);
        _alpha = c.Motion ? (float)Math.Clamp(_alpha + (show ? dt : -dt) / FadeSeconds, 0, 1) : show ? 1 : 0;
        if (!show && _alpha <= 0)
        {
            Hide();
            _flight = null;
            _holding = false;
            _hasPos = false; // next time it appears right beside the pointer instead of flying in from where it was
            SetTimers(frame: false, follow: false);
            return;
        }

        // Where it is: in flight, held at a target, or easing towards its resting place.
        var rest = RestTarget(out var restScale);
        if (!_hasPos) { _pos = rest; _hasPos = true; }
        double? heading = null;
        var pulse = 1f;
        var flying = _flight is not null && !_flight.IsDoneAt(now);
        if (_flight is not null)
        {
            _pos = _flight.PositionAt(now);
            if (flying) { heading = _flight.AngleAt(now); pulse = (float)_flight.ScaleAt(now); }
            else if (!_holding) _flight = null;
        }
        else if (!_holding)
        {
            var k = c.Motion ? 1 - Math.Exp(-dt * 18) : 1;
            _pos = new Vec2(_pos.X + (rest.X - _pos.X) * k, _pos.Y + (rest.Y - _pos.Y) * k);
        }

        _level = Math.Max(_levelInput, _level - (float)dt * 2.5f);
        var state = _director.State;
        if (state == CompanionState.Listening && c.Motion) pulse *= 1 + 0.10f * Math.Clamp(_level, 0, 1);
        else if (state == CompanionState.Idle) pulse *= (float)CompanionMotion.BreathScale(now, state, c.Motion);
        var shake = state == CompanionState.Error ? (float)CompanionMotion.ShakeOffset(now - _director.EnteredAt, c.Motion) : 0f;
        var typed = _label.Length == 0 ? 0 : c.Motion ? (int)Math.Min(_label.Length, (now - _labelSince) * TypeCharsPerSecond + 1) : _label.Length;

        var scale = restScale * SizeFactor(c.Size);
        Render(new CompanionFrame(state, scale, now, _level, heading, pulse, shake, _label, typed, false, c.Motion));

        var moving = Math.Abs(rest.X - _pos.X) > 0.5 || Math.Abs(rest.Y - _pos.Y) > 0.5;
        var frames = flying || (!_holding && moving) || typed < _label.Length || _alpha < 1 && show
            || CompanionMotion.NeedsFrames(state, flying, c.Motion, now - _director.EnteredAt)
            || state == CompanionState.Done; // runs out after the linger, then hides
        SetTimers(frame: frames, follow: !frames);
    }

    private void SetTimers(bool frame, bool follow)
    {
        if (frame != _frameTimerOn) { if (frame) PInvoke.SetTimer(_hwnd, IdFrame, FrameMs, null); else PInvoke.KillTimer(_hwnd, IdFrame); _frameTimerOn = frame; }
        if (follow != _followTimerOn) { if (follow) PInvoke.SetTimer(_hwnd, IdFollow, FollowMs, null); else PInvoke.KillTimer(_hwnd, IdFollow); _followTimerOn = follow; }
    }

    private static float SizeFactor(CompanionSize size) => size switch { CompanionSize.Small => 0.8f, CompanionSize.Large => 1.3f, _ => 1f };

    /// <summary>The resting place (centre of the moon) for the current placement, and the display scale there.</summary>
    private Vec2 RestTarget(out float displayScale)
    {
        PInvoke.GetCursorPos(out var cursor);
        var monitor = PInvoke.MonitorFromPoint(cursor, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(monitor, ref info);
        uint dpi = 96;
        if (PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var dpiX, out _).Succeeded) dpi = dpiX;
        displayScale = dpi / 96f;
        if (_settings().Companion.Placement == CompanionPlacement.Corner)
        {
            var box = CompanionRenderer.MoonBox * displayScale;
            var w = info.rcWork;
            var corner = CompanionMotion.CornerTarget(w.left, w.top, w.right, w.bottom, box);
            return new Vec2(corner.X + box / 2, corner.Y + box / 2);
        }
        return CompanionMotion.FollowTarget(new Vec2(cursor.X, cursor.Y), displayScale) + new Vec2(14 * displayScale, 14 * displayScale);
    }

    // Busy (full-screen app), a Direct3D game in full screen, or presentation mode: stay out of the way.
    private static bool FullScreenAppInFront() =>
        SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    // ---- drawing ----

    private void EnsureBuffer(float scale)
    {
        if (_dib != HBITMAP.Null && Math.Abs(_bufScale - scale) < 0.001f) return;
        ReleaseBuffer();
        _bufScale = scale;
        _bufW = (int)Math.Ceiling(CompanionRenderer.CanvasWidth * scale) + 2;
        _bufH = (int)Math.Ceiling(CompanionRenderer.CanvasHeight * scale) + 2;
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

    private void Render(CompanionFrame frame)
    {
        EnsureBuffer(frame.Scale);
        // The bubble goes left of the moon when there is no room on the right of this screen.
        var monitor = PInvoke.MonitorFromPoint(new Point((int)_pos.X, (int)_pos.Y), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(monitor, ref info);
        var bubbleLeft = _pos.X + (CompanionRenderer.CanvasWidth - CompanionRenderer.MoonBox / 2) * frame.Scale > info.rcMonitor.right;
        frame = frame with { BubbleLeft = bubbleLeft };

        new Span<byte>(_bits, _bufW * _bufH * 4).Clear();
        _renderer!.Draw(_bits, _bufW * 4, _bufW, _bufH, in frame);

        var (mx, my) = CompanionRenderer.MoonCentre(frame.Scale, bubbleLeft);
        var destination = new Point((int)Math.Round(_pos.X - mx), (int)Math.Round(_pos.Y - my));
        if (!_visible)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            _visible = true;
        }
        PInvoke.SetWindowPos(_hwnd, HWND.HWND_TOPMOST, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        var size = new SIZE { cx = _bufW, cy = _bufH };
        var source = new Point();
        var blend = new BLENDFUNCTION { BlendOp = 0 /* AC_SRC_OVER */, SourceConstantAlpha = (byte)Math.Round(255 * _alpha), AlphaFormat = 1 /* AC_SRC_ALPHA */ };
        PInvoke.UpdateLayeredWindow(_hwnd, HDC.Null, destination, size, _memDc, source, default, blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
        lock (_lock) _published = _pos;
    }

    private void Hide()
    {
        if (!_visible) return;
        PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
        _visible = false;
    }
}
