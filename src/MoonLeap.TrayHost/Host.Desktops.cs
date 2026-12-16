using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

// Virtual desktops: new, go to, close, and move or open an app on one.
internal sealed partial class MoonLeapHost
{
    string DescribeDesktop(DesktopTarget t) => t.Where switch
    {
        DesktopWhere.New => "a new desktop",
        DesktopWhere.Next => "the next desktop",
        DesktopWhere.Previous => "the previous desktop",
        DesktopWhere.Current => "this desktop",
        _ => $"desktop {t.Number}",
    };

    /// <summary>New desktop, go to a desktop, and move or open an app on one. Opening an app that is already running moves its window instead of starting a second copy.</summary>
    async Task HandleDesktopAsync(DesktopIntent intent)
    {
        if (!Cfg().Commands.VirtualDesktops) { Blocked("Virtual desktops"); return; }
        var where = DescribeDesktop(intent.Target);
        Console.WriteLine($"  -> {intent.Action} {intent.App ?? (intent.Action == DesktopAction.Go ? "" : "this window")} {where}".Replace("  ", " "));
        if (VirtualDesktops.UnsupportedReason is { } unsupported)
        {
            Console.WriteLine($"  {unsupported}. Virtual desktop commands need Windows 11 22H2 or later.");
            notch.Show(NotchKind.Warning, "Desktops not supported", "Needs Windows 11 22H2 or later");
            return;
        }
        if (dry) return;

        if (intent.Action == DesktopAction.Close)
        {
            notch.Show(NotchKind.Working, "Closing desktop", where);
            ReportDesktop(await Task.Run(() => VirtualDesktops.Close(intent.Target)), intent.Target, null, closing: true);
            return;
        }

        if (intent.Action == DesktopAction.Go)
        {
            notch.Show(NotchKind.Working, intent.Target.Where == DesktopWhere.New ? "Creating desktop" : "Switching", where);
            ReportDesktop(await Task.Run(() => VirtualDesktops.Go(intent.Target)), intent.Target, null);
            return;
        }

        string name;
        List<nint> windows;
        if (intent.App is null)
        {
            if (AppWindows.Foreground() is not { } front) { notch.Show(NotchKind.Warning, "No window", "Nothing in front to move"); return; }
            name = "This window";
            windows = [front];
        }
        else if (intent.Action == DesktopAction.Move)
        {
            if (!Allowed(CommandVerb.Move)) { Blocked("Window control"); return; }
            if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Move, intent.App, false)) is not { } apps) return;
            name = apps[0].DisplayName;
            windows = apps.SelectMany(a => AppWindows.HandlesOf(a.Id)).ToList();
            if (windows.Count == 0) { notch.Show(NotchKind.Warning, "No window", $"{name} has no window to move"); return; }
        }
        else
        {
            if (!Allowed(CommandVerb.Open)) { Blocked("Opening apps"); return; }
            if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Open, intent.App, false)) is not { } apps) return;
            var app = apps[0];
            name = app.DisplayName;
            if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName);
            windows = RunningOf(app) is { } existing ? AppWindows.HandlesOf(existing.Id) : [];
            if (windows.Count == 0)
            {
                notch.Show(NotchKind.Working, "Opening", name);
                var tracker = AppTracker.Begin(app, catalog.Apps);
                tracker.Launched(AppLauncher.Launch(app));
                // Nothing launches straight onto a desktop: wait for the window, then move it.
                for (int i = 0; i < 40 && windows.Count == 0 && !OthersWaiting(); i++)
                {
                    await Task.Delay(400);
                    if (RunningOf(app) is { } started) windows = AppWindows.HandlesOf(started.Id);
                }
                _ = tracker.CompleteAsync(processMap, TimeSpan.FromSeconds(20));
                if (windows.Count == 0) { notch.Show(NotchKind.Warning, "Launched", $"{name} · no window yet, not moved"); return; }
                await Task.Delay(300); // let the window finish appearing before the shell moves it
            }
        }

        notch.Show(NotchKind.Working, "Moving", $"{name} to {where}");
        ReportDesktop(await Task.Run(() => VirtualDesktops.Move(windows, intent.Target)), intent.Target, name);
    }

    void ReportDesktop(DesktopResult r, DesktopTarget target, string? app, bool closing = false)
    {
        switch (r.Status)
        {
            case DesktopStatus.Done when closing:
                Console.WriteLine($"  closed desktop {r.Index}; its windows moved to a neighbouring desktop; {r.Count} left");
                notch.Show(NotchKind.Success, "Desktop closed", $"Desktop {r.Index} · {r.Count} left");
                break;
            case DesktopStatus.LastDesktop:
                Console.WriteLine("  this is the only desktop, so there is nothing to close.");
                notch.Show(NotchKind.Warning, "Only one desktop", "The last desktop can't be closed");
                break;
            case DesktopStatus.Done:
                Console.WriteLine(app is null ? $"  now on desktop {r.Index} of {r.Count}" : $"  moved {app} ({r.Moved} window(s)) to desktop {r.Index}; now on desktop {r.Index} of {r.Count}");
                notch.Show(NotchKind.Success, app is null ? (target.Where == DesktopWhere.New ? "New desktop" : "Desktop " + r.Index) : "Moved", app is null ? $"Desktop {r.Index} of {r.Count}" : $"{app} · desktop {r.Index}");
                break;
            case DesktopStatus.AlreadyThere:
                notch.Show(NotchKind.Success, "Already here", $"Desktop {r.Index} of {r.Count}");
                break;
            case DesktopStatus.NoSuchDesktop:
                Console.WriteLine($"  there is no desktop {r.Index}; you have {r.Count}.");
                notch.Show(NotchKind.Warning, $"No desktop {r.Index}", r.Count == 1 ? "You have one desktop" : $"You have {r.Count}");
                break;
            case DesktopStatus.AtEnd:
                notch.Show(NotchKind.Warning, target.Where == DesktopWhere.Next ? "Last desktop" : "First desktop", $"Desktop {r.Index} of {r.Count}");
                break;
            case DesktopStatus.Unsupported:
                Console.WriteLine($"  virtual desktops are not available: {r.Detail}");
                notch.Show(NotchKind.Warning, "Desktops not supported", "Needs Windows 11 22H2 or later");
                break;
            default:
                Console.WriteLine($"  virtual desktop command failed: {r.Detail}");
                notch.Show(NotchKind.Warning, "Desktop command failed", NotchPolicy.TailForDisplay(r.Detail ?? "", 44));
                break;
        }
    }
}
