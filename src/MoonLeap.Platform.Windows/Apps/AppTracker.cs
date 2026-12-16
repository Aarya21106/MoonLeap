using MoonLeap.Core.Apps;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// Learns which processes belong to an app MoonLeap launched, so "close Valorant" can find the Riot client and the game even though no process is called "Valorant".
/// <para>
/// Attribution is by causality, never by timing alone. Windows tells MoonLeap which process it started (<see cref="Launched"/>); only that process and
/// the processes it goes on to start are the app's. A window the user happens to open while the app is starting up therefore cannot be claimed.
/// A Store app is additionally recognised by its package folder.
/// </para>
/// <para>
/// When Windows does not report a process (the Apps folder route), the first new window is used as the starting point instead, but never one that
/// already belongs to another installed app, and never while a second launch is also being watched.
/// </para>
/// </summary>
public sealed class AppTracker
{
    // System plumbing and shared runtimes that must never be attributed to an app (or closed on its behalf).
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "conhost", "WerFault", "svchost", "RuntimeBroker", "backgroundTaskHost", "dllhost", "smartscreen", "SearchHost",
        "ApplicationFrameHost", "explorer", "ctfmon", "sihost", "taskhostw", "fontdrvhost", "dwm", "msedgewebview2",
        "audiodg", "SystemSettingsBroker", "ShellExperienceHost", "StartMenuExperienceHost", "TextInputHost", "powershell",
        "pwsh", "cmd", "MoonLeap.TrayHost", "dotnet", "wermgr", "MoUsoCoreWorker", "TiWorker", "WmiPrvSE",
    };

    // Each launch gets a number. Without a reported process, two launches being watched at once cannot be told apart, so tracking stops
    // rather than recording another app's processes against this one.
    private static int s_launches;
    private readonly int _launch;
    private readonly AppEntry _app;
    private readonly HashSet<uint> _baseline;
    private readonly HashSet<string> _ownedByOthers;
    private readonly string? _packageName;
    private uint _root;

    private AppTracker(AppEntry app, HashSet<uint> baseline, HashSet<string> ownedByOthers)
    {
        _app = app;
        _baseline = baseline;
        _ownedByOthers = ownedByOthers;
        _launch = Interlocked.Increment(ref s_launches);
        // Store app ids look like "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"; the package name locates its files.
        int bang = app.Id.IndexOf('!'), underscore = app.Id.IndexOf('_');
        _packageName = bang > 0 && underscore > 0 && underscore < bang ? app.Id[..underscore] : null;
    }

    /// <summary>Call immediately before launching the app. <paramref name="installed"/> tells which processes already belong to other apps.</summary>
    public static AppTracker Begin(AppEntry app, IReadOnlyList<AppEntry> installed) =>
        new(app, ProcessInspector.Snapshot().Select(p => p.Pid).ToHashSet(), OwnedByOthers(app, installed));

    /// <summary>The process Windows started for the launch (<see cref="AppLauncher.Launch"/>'s result; 0 when it did not say).</summary>
    public void Launched(uint processId) => _root = processId;

    /// <summary>Names of programs that are the registered program of some other app: "chrome" is Google Chrome's, whoever is launched next to it.</summary>
    public static HashSet<string> OwnedByOthers(AppEntry app, IReadOnlyList<AppEntry> installed)
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var other in installed)
        {
            if (other.DisplayName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var alias in other.Aliases) owned.Add(alias);
        }
        foreach (var (appName, process) in WindowCloser.ProcessHints)
            if (!appName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase)) owned.Add(process);
        return owned;
    }

    /// <summary>Polls for new processes, then saves what belongs to the app. Returns the processes newly learned.</summary>
    public async Task<IReadOnlyList<string>> CompleteAsync(ProcessMap map, TimeSpan duration)
    {
        bool causal = _root != 0;
        var tracked = new HashSet<uint>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool haveFirstWindowedSeed = false;
        var deadline = DateTime.UtcNow + duration;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(500);
            if (!causal && Volatile.Read(ref s_launches) != _launch) return [];
            var snapshot = ProcessInspector.Snapshot();
            var fresh = snapshot.Where(p => !_baseline.Contains(p.Pid)).ToList();
            var windowed = ProcessInspector.PidsWithVisibleWindow();

            foreach (var p in fresh)
            {
                if (tracked.Contains(p.Pid)) continue;

                // Stored in the app's package folder: it is the app, whatever started it.
                bool belongsByPackage = _packageName is not null
                    && ProcessInspector.ImagePath(p.Pid)?.Contains($"\\WindowsApps\\{_packageName}_", StringComparison.OrdinalIgnoreCase) == true;
                // Started by the launch itself (or by something it started, even if that has since exited).
                bool descends = causal && (p.Pid == _root || p.ParentPid == _root || tracked.Contains(p.ParentPid)); // the launched process may already have exited (a launcher stub)
                // The first window to appear is the app itself. With a reported process it must come from that process's tree;
                // without one, it must not be a program some other app owns, or an unrelated app opened a moment later would be claimed.
                bool firstWindow = !haveFirstWindowedSeed && windowed.Contains(p.Pid) && !Ignored.Contains(p.Name)
                    && (causal ? descends : !_ownedByOthers.Contains(p.Name));
                bool legacyChild = !causal && tracked.Contains(p.ParentPid);

                bool isSeed = belongsByPackage || firstWindow;
                if (isSeed || descends || legacyChild)
                {
                    tracked.Add(p.Pid);
                    haveFirstWindowedSeed |= windowed.Contains(p.Pid) && !Ignored.Contains(p.Name);
                    // Only the app's own processes are remembered. Anything it starts (git, node, helpers) is found through
                    // the process tree when closing, and must never be recorded as if it belonged to this app.
                    if (isSeed && !Ignored.Contains(p.Name) && !SharedProcesses.IsShared(p.Name)) names.Add(p.Name);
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
