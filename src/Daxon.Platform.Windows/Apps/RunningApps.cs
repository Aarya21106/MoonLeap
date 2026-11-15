using System.Diagnostics;
using Daxon.Core.Apps;
using Daxon.Core.Nlu;

namespace Daxon.Platform.Windows.Apps;

/// <summary>Apps that currently have a window, one entry per executable (Id = process name).</summary>
public static class RunningApps
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "dwm", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost",
        "TextInputHost", "LockApp", "Daxon.TrayHost", "dotnet", "csrss", "winlogon",
    };

    /// <param name="map">Processes Daxon has learned per app.</param>
    /// <param name="installed">Installed apps, used to give running processes their friendly names ("WhatsApp.Root" becomes "WhatsApp").</param>
    /// <param name="includeBackground">Also list apps that have processes but no window (tray apps), when Daxon knows them.</param>
    public static IReadOnlyList<AppEntry> Snapshot(ProcessMap? map = null, IReadOnlyList<AppEntry>? installed = null, bool includeBackground = false)
    {
        var packageToApp = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        var aliasToApp = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in installed ?? [])
        {
            int bang = app.Id.IndexOf('!'), underscore = app.Id.IndexOf('_');
            if (bang > 0 && underscore > 0 && underscore < bang) packageToApp.TryAdd(app.Id[..underscore], app);
            foreach (var alias in app.Aliases) aliasToApp.TryAdd(alias, app);
        }

        var learnedEntries = map?.Entries() ?? [];
        var learnedProcessToApp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (appName, processes) in learnedEntries)
            foreach (var process in processes) learnedProcessToApp.TryAdd(process, appName);
        var installedByName = (installed ?? []).GroupBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Background processes are usually named after their app: "GeminiAppLauncher" belongs to "Gemini".
        var namePrefixes = (installed ?? [])
            .Select(a => (Key: TextNormalizer.Squash(a.DisplayName), App: a))
            .Where(x => x.Key.Length >= 4)
            .OrderByDescending(x => x.Key.Length)
            .ToList();

        var byName = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        var linked = new Dictionary<string, (AppEntry App, List<string> Processes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (Excluded.Contains(p.ProcessName) || p.Id == Environment.ProcessId) continue;
                bool hasWindow = p.MainWindowHandle != 0;
                if (!hasWindow && !includeBackground) continue;

                AppEntry? known;
                if (hasWindow) known = Link(p, packageToApp, aliasToApp);
                else // no window: only processes Daxon can attribute without reading their files
                    known = learnedProcessToApp.TryGetValue(p.ProcessName, out var owner)
                        ? installedByName.GetValueOrDefault(owner) ?? new AppEntry(owner, p.ProcessName)
                        : aliasToApp.GetValueOrDefault(p.ProcessName) ?? ByNamePrefix(p.ProcessName, namePrefixes);
                if (!hasWindow && known is null) continue;

                if (known is not null)
                {
                    if (!linked.TryGetValue(known.DisplayName, out var group)) linked[known.DisplayName] = group = (known, []);
                    if (!group.Processes.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) group.Processes.Add(p.ProcessName);
                }
                else if (!byName.ContainsKey(p.ProcessName))
                {
                    byName[p.ProcessName] = new AppEntry(Describe(p), p.ProcessName, [p.ProcessName]);
                }
            }
            catch (Exception) { /* process exited or access denied */ }
            finally { p.Dispose(); }
        }

        var learned = learnedEntries.ToDictionary(e => e.App, e => e.Processes, StringComparer.OrdinalIgnoreCase);
        var apps = new List<AppEntry>();

        // Running instances of installed apps, under the app's real name and covering all of its known processes.
        foreach (var (name, (app, processes)) in linked)
        {
            var all = processes.Concat(learned.GetValueOrDefault(name) ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            apps.Add(new AppEntry(app.DisplayName, GroupId(all), [.. all, .. app.Aliases], app.Publisher));
        }

        // Apps launched by Daxon whose processes were learned but that Windows could not link to an installed app.
        foreach (var (appName, processes) in learned)
        {
            if (linked.ContainsKey(appName)) continue;
            var live = processes.Where(byName.ContainsKey).ToList();
            if (live.Count == 0) continue;
            foreach (var name in live) byName.Remove(name);
            apps.Add(new AppEntry(appName, GroupId(processes), processes));
        }

        apps.AddRange(byName.Values);
        foreach (var (window, title) in StoreWindows.Enumerate())
            apps.Add(new AppEntry(title, StoreWindows.IdFor(window), []));
        if (ExplorerWindows.Enumerate().Count > 0)
            apps.Add(new AppEntry("File Explorer", ExplorerWindows.Id, ["explorer", "files", "file manager"]));
        return MergeSameName(apps);
    }

    private static AppEntry? ByNamePrefix(string processName, List<(string Key, AppEntry App)> prefixes)
    {
        var squashed = TextNormalizer.Squash(processName);
        foreach (var (key, app) in prefixes)
            if (squashed.StartsWith(key, StringComparison.Ordinal)) return app;
        return null;
    }

    /// <summary>One entry per app name: two entries called "Cursor" would otherwise both be closed, or tie in matching.</summary>
    private static IReadOnlyList<AppEntry> MergeSameName(List<AppEntry> apps)
    {
        var merged = new List<AppEntry>();
        foreach (var group in apps.GroupBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            var entries = group.ToList();
            if (entries.Count == 1) { merged.Add(entries[0]); continue; }

            var store = entries.FirstOrDefault(e => e.Id.StartsWith("uwp:", StringComparison.Ordinal));
            var processEntries = entries.Where(e => !e.Id.StartsWith("uwp:", StringComparison.Ordinal)).ToList();
            var names = processEntries
                .SelectMany(e => e.Id.StartsWith(WindowCloser.GroupPrefix, StringComparison.Ordinal)
                    ? e.Id[WindowCloser.GroupPrefix.Length..].Split('|') : [e.Id])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0)
                merged.Add(new AppEntry(entries[0].DisplayName, GroupId(names), entries.SelectMany(e => e.Aliases).Concat(names).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), entries[0].Publisher));
            else if (store is not null) merged.Add(store);
        }
        return merged;
    }

    private static string GroupId(IReadOnlyList<string> processes) =>
        processes.Count == 1 ? processes[0] : WindowCloser.GroupPrefix + string.Join('|', processes);

    /// <summary>Finds the installed app a running process belongs to: Store package folder first, then its program name.</summary>
    private static AppEntry? Link(Process p, Dictionary<string, AppEntry> packageToApp, Dictionary<string, AppEntry> aliasToApp)
    {
        string? path = null;
        try { path = p.MainModule?.FileName; } catch (Exception) { /* elevated or protected process */ }

        const string marker = "\\WindowsApps\\";
        int at = path?.IndexOf(marker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (at >= 0)
        {
            var folder = path![(at + marker.Length)..].Split('\\')[0]; // "5319275A.WhatsAppDesktop_2.2644.101.0_x64__cv1g1gvanyjgm"
            int underscore = folder.IndexOf('_');
            if (underscore > 0 && packageToApp.TryGetValue(folder[..underscore], out var packaged)) return packaged;
        }
        return aliasToApp.GetValueOrDefault(p.ProcessName);
    }

    private static string Describe(Process p)
    {
        try
        {
            var description = p.MainModule?.FileVersionInfo.FileDescription;
            if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
        }
        catch (Exception) { /* elevated process: fall back to the process name */ }
        return p.ProcessName;
    }
}
