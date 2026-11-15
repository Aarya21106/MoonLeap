using Daxon.Core.Apps;

namespace Daxon.Platform.Windows.Apps;

/// <summary>
/// Watches the processes that appear after Daxon launches an app and records them against that app,
/// so "close Valorant" can find RiotClientServices and the game even though no process is called "Valorant".
/// </summary>
public sealed class AppTracker
{
    // System plumbing and shared runtimes that must never be attributed to an app (or closed on its behalf).
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "conhost", "WerFault", "svchost", "RuntimeBroker", "backgroundTaskHost", "dllhost", "smartscreen", "SearchHost",
        "ApplicationFrameHost", "explorer", "ctfmon", "sihost", "taskhostw", "fontdrvhost", "dwm", "msedgewebview2",
        "audiodg", "SystemSettingsBroker", "ShellExperienceHost", "StartMenuExperienceHost", "TextInputHost", "powershell",
        "pwsh", "cmd", "Daxon.TrayHost", "dotnet", "wermgr", "MoUsoCoreWorker", "TiWorker", "WmiPrvSE",
    };

    // Each launch gets a number. If another launch starts while this one is still being watched, processes that appear can no
    // longer be told apart, so tracking stops rather than recording another app's processes against this one.
    private static int s_launches;
    private readonly int _launch;
    private readonly AppEntry _app;
    private readonly HashSet<uint> _baseline;
    private readonly string? _packageName;

    private AppTracker(AppEntry app, HashSet<uint> baseline)
    {
        _app = app;
        _baseline = baseline;
        _launch = Interlocked.Increment(ref s_launches);
        // Store app ids look like "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"; the package name locates its files.
        int bang = app.Id.IndexOf('!'), underscore = app.Id.IndexOf('_');
        _packageName = bang > 0 && underscore > 0 && underscore < bang ? app.Id[..underscore] : null;
    }

    /// <summary>Call immediately before launching the app.</summary>
    public static AppTracker Begin(AppEntry app) =>
        new(app, ProcessInspector.Snapshot().Select(p => p.Pid).ToHashSet());

    /// <summary>Polls for new processes, then saves what belongs to the app. Returns the processes newly learned.</summary>
    public async Task<IReadOnlyList<string>> CompleteAsync(ProcessMap map, TimeSpan duration)
    {
        var tracked = new HashSet<uint>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool haveFirstWindowedSeed = false;
        var deadline = DateTime.UtcNow + duration;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(500);
            if (Volatile.Read(ref s_launches) != _launch) return [];
            var snapshot = ProcessInspector.Snapshot();
            var fresh = snapshot.Where(p => !_baseline.Contains(p.Pid) && !Ignored.Contains(p.Name)).ToList();
            var windowed = ProcessInspector.PidsWithVisibleWindow();

            foreach (var p in fresh)
            {
                if (tracked.Contains(p.Pid)) continue;

                bool belongsByPackage = _packageName is not null
                    && ProcessInspector.ImagePath(p.Pid)?.Contains($"\\WindowsApps\\{_packageName}_", StringComparison.OrdinalIgnoreCase) == true;
                // The first window to appear is the app itself; after that, only things it started count,
                // so an unrelated app the user opens a moment later is not claimed.
                bool firstWindow = !haveFirstWindowedSeed && windowed.Contains(p.Pid);

                bool isSeed = belongsByPackage || firstWindow;
                if (isSeed || tracked.Contains(p.ParentPid))
                {
                    tracked.Add(p.Pid);
                    haveFirstWindowedSeed |= windowed.Contains(p.Pid);
                    // Only the app's own processes are remembered. Anything it starts (git, node, helpers) is found through
                    // the process tree when closing, and must never be recorded as if it belonged to this app.
                    if (isSeed && !SharedProcesses.IsShared(p.Name)) names.Add(p.Name);
                }
            }

            // Descendants of anything tracked (children can appear in the same snapshot as their parent).
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var p in fresh)
                    if (!tracked.Contains(p.Pid) && tracked.Contains(p.ParentPid)) { tracked.Add(p.Pid); grew = true; }
            }

        }

        return names.Count == 0 ? [] : map.Add(_app.DisplayName, names);
    }
}
