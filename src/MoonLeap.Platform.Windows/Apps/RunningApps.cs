using System.Diagnostics;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Apps that currently have a window, one entry per executable (Id = process name).</summary>
public static class RunningApps
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "dwm", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost",
        "TextInputHost", "LockApp", "MoonLeap.TrayHost", "dotnet", "csrss", "winlogon",
    };

    /// <param name="map">Processes MoonLeap has learned per app.</param>
    /// <param name="installed">Installed apps, used to give running processes their friendly names ("WhatsApp.Root" becomes "WhatsApp").</param>
    /// <param name="includeBackground">Also list apps that have processes but no window (tray apps), when MoonLeap knows them.</param>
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
                else // no window: only processes MoonLeap can attribute without reading their files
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

        // Apps launched by MoonLeap whose processes were learned but that Windows could not link to an installed app.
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
            apps.Add(new AppEntry(StoreAppName(window, title, packageToApp), StoreWindows.IdFor(window), []));
        if (ExplorerWindows.Enumerate().Count > 0)
            apps.Add(new AppEntry("File Explorer", ExplorerWindows.Id, ["explorer", "files", "file manager"]));
        return MergeSameName(apps);
    }

    /// <summary>
    /// The running entry that is this app. Matched by name first; failing that, a running process that lives in the app's own install folder
    /// counts too, because the program a launcher starts is often not the one that owns the window ("MoonLeap" starts the tray host, "MoonLeap Settings" shows the window).
    /// </summary>
    public static AppEntry? Find(IReadOnlyList<AppEntry> running, AppEntry app)
    {
        var named = running.FirstOrDefault(r => r.DisplayName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (named is not null || AppLauncher.DirectExecutable(app) is not { } exe || Path.GetDirectoryName(exe) is not { } folder || IsSharedFolder(folder))
            return named;

        foreach (var entry in running)
        {
            if (entry.Id.StartsWith("uwp:", StringComparison.Ordinal) || entry.Id == ExplorerWindows.Id) continue;
            var names = entry.Id.StartsWith(WindowCloser.GroupPrefix, StringComparison.Ordinal) ? entry.Id[WindowCloser.GroupPrefix.Length..].Split('|') : [entry.Id];
            foreach (var name in names)
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                        if (ProcessInspector.ImagePath((uint)p.Id) is { } image && string.Equals(Path.GetDirectoryName(image), folder, StringComparison.OrdinalIgnoreCase))
                            return entry;
        }
        return null;
    }

    /// <summary>Folders many unrelated programs live in: sharing one says nothing about being the same app.</summary>
    private static bool IsSharedFolder(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        foreach (var special in new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86, Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Desktop,
        })
        {
            var path = Environment.GetFolderPath(special);
            if (path.Length > 0 && string.Equals(Path.TrimEndingDirectorySeparator(path), folder, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return folder.Length <= 3 || folder.EndsWith("\\Programs", StringComparison.OrdinalIgnoreCase);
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

        if (PackageOf(path) is { } package && packageToApp.TryGetValue(package, out var packaged)) return packaged;
        return aliasToApp.GetValueOrDefault(p.ProcessName);
    }

    /// <summary>"5319275A.WhatsAppDesktop" for a program inside ...\WindowsApps\5319275A.WhatsAppDesktop_2.2644.101.0_x64__cv1g1gvanyjgm\, else null.</summary>
    internal static string? PackageOf(string? path)
    {
        const string marker = "\\WindowsApps\\";
        int at = path?.IndexOf(marker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (at < 0) return null;
        var folder = path![(at + marker.Length)..].Split('\\')[0];
        int underscore = folder.IndexOf('_');
        return underscore > 0 ? folder[..underscore] : null;
    }

    /// <summary>
    /// A Store window's title changes with its content ("Untitled - Notepad"), so the app is named by the package behind the window when that is known,
    /// the same name the app has in the catalog. The title is only the fallback.
    /// </summary>
    private static string StoreAppName(global::Windows.Win32.Foundation.HWND frame, string title, Dictionary<string, AppEntry> packageToApp)
    {
        return StoreWindows.PackageOf(frame) is { } package && packageToApp.TryGetValue(package, out var app) ? app.DisplayName : title;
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
