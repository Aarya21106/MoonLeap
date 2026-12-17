using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Automation;
using MoonLeap.Platform.Windows.Settings;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// <c>MoonLeap.TrayHost --companion-demo</c>: shows every Moon state, flies to the four corners of the screen and to the Start
/// button, then checks that it never took the focus and that clicks pass through it. About 20 seconds; touches nothing.
/// Switches try the Settings → Companion choices without changing settings.json: <c>--off</c>, <c>--corner</c>,
/// <c>--small</c> / <c>--large</c> and <c>--no-motion</c>. With <c>--off</c> it checks the Moon never appears.
/// </summary>
public static class CompanionDemo
{
    public static async Task RunAsync(IReadOnlyCollection<string> args)
    {
        // Screen coordinates in physical pixels, the same as the Moon's own thread (the tray host sets this in NotchWindow).
        PInvoke.SetProcessDpiAwarenessContext(new DPI_AWARENESS_CONTEXT(-4)); // PER_MONITOR_AWARE_V2
        var settings = MoonLeapSettings.Parse(SettingsStore.LoadFromDisk().ToJson());
        var c = settings.Companion;
        c.Enabled = !args.Contains("--off");
        if (args.Contains("--corner")) c.Placement = CompanionPlacement.Corner;
        if (args.Contains("--small")) c.Size = CompanionSize.Small;
        if (args.Contains("--large")) c.Size = CompanionSize.Large;
        if (args.Contains("--no-motion")) c.Motion = false;
        Console.WriteLine($"Settings for this demo: enabled {c.Enabled}, size {c.Size}, placement {c.Placement}, motion {c.Motion}.");

        using var moon = new CompanionWindow(() => settings);
        moon.Start();
        var front = PInvoke.GetForegroundWindow();
        bool focusKept = true, clickThrough = true, everVisible = false;
        using var watch = new CancellationTokenSource();
        var watcher = Task.Run(async () =>
        {
            while (!watch.IsCancellationRequested)
            {
                if (PInvoke.IsWindowVisible((HWND)moon.Handle)) everVisible = true;
                await Task.Delay(20);
            }
        });
        void Check(string step)
        {
            var (x, y) = moon.MoonPosition;
            PInvoke.GetWindowRect((HWND)moon.Handle, out var box);
            var under = PInvoke.WindowFromPoint(new System.Drawing.Point((int)x, (int)y));
            if (under == (HWND)moon.Handle) clickThrough = false;
            if (PInvoke.GetForegroundWindow() != front) focusKept = false;
            Console.WriteLine($"  {step,-36} moon at ({x:0}, {y:0}), window {box.right - box.left}x{box.bottom - box.top}, visible {(bool)PInvoke.IsWindowVisible((HWND)moon.Handle)}");
        }

        async Task Step(string name, NotchKind kind, string title, int ms, bool voice = false)
        {
            moon.Show(kind, title);
            var until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until)
            {
                if (voice) moon.SetLevel((float)(0.5 + 0.5 * Math.Sin(Environment.TickCount64 / 180.0)));
                await Task.Delay(40);
            }
            Check(name);
        }

        Console.WriteLine("Moon companion demo (about 20 s). Move the mouse: at rest it follows the pointer.");
        await Step("Listening", NotchKind.Listening, "", 2500, voice: true);
        await Step("Thinking", NotchKind.Thinking, "Understanding", 1500);
        moon.Show(NotchKind.Working, "Working");

        var area = WorkArea();
        const int inset = 90;
        (string Label, int X, int Y)[] corners =
        [
            ("Top left", area.left + inset, area.top + inset), ("Top right", area.right - inset, area.top + inset),
            ("Bottom right", area.right - inset, area.bottom - inset), ("Bottom left", area.left + inset, area.bottom - inset),
        ];
        foreach (var (label, x, y) in corners) { moon.FlyTo(x, y, label); await Task.Delay(1700); Check($"Flew to {label.ToLowerInvariant()}"); }

        var (sx, sy, how) = StartButton(area);
        moon.FlyTo(sx, sy, "Start");
        await Task.Delay(1800);
        Check($"Flew to Start ({how})");

        moon.Rest();
        await Step("Done", NotchKind.Success, "Done", 1600);
        await Step("Error (one shake)", NotchKind.Error, "Not found", 1400);
        await Step("Waiting for yes / no", NotchKind.Question, "Close Notepad?", 1600);
        moon.SetPaused(true);
        await Step("Paused", NotchKind.Idle, "", 1200);
        moon.SetPaused(false);
        await Step("Idle (fades out)", NotchKind.Idle, "", 1000);

        watch.Cancel();
        await watcher;
        var area2 = WorkArea();
        Console.WriteLine($"Work area: ({area2.left}, {area2.top}) to ({area2.right}, {area2.bottom}).");
        if (!c.Enabled) Console.WriteLine(everVisible ? "PROBLEM: the Moon appeared although it is switched off." : "OK: switched off, the Moon never appeared.");
        else Console.WriteLine(everVisible ? "OK: the Moon was shown." : "PROBLEM: the Moon never appeared.");
        Console.WriteLine(focusKept ? "OK: the window in front never changed (the Moon never takes the focus)." : "PROBLEM: the window in front changed during the demo.");
        Console.WriteLine(clickThrough ? "OK: clicks pass through the Moon (the window under it receives them)." : "PROBLEM: the Moon caught the mouse at its own position.");
    }

    private static RECT WorkArea()
    {
        var monitor = PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        PInvoke.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    // The real Start button through UI Automation; if the taskbar does not say, the bottom-left of the screen.
    private static (int X, int Y, string How) StartButton(RECT area)
    {
        var taskbar = PInvoke.FindWindow("Shell_TrayWnd", null);
        if (!taskbar.IsNull && RawUia.ButtonBounds(taskbar, "Start") is { } r && r.right > r.left)
            return ((r.left + r.right) / 2, (r.top + r.bottom) / 2, "found on the taskbar");
        return (area.left + 40, area.bottom + 24, "estimated");
    }
}
