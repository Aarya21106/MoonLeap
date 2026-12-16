using System.Diagnostics;
using System.Text.Json;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using Microsoft.Win32;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// Everything installed on this PC, kept ready: loads from a disk cache in milliseconds, then refreshes from
/// the system in the background. Entries are enriched with program names and publishers from the registry
/// and with the aliases the user has taught MoonLeap.
/// </summary>
public sealed class AppCatalog
{
    public static string CachePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "apps-cache.json");

    private readonly LearnedAliases _learned = LearnedAliases.Load();
    private IReadOnlyList<AppEntry> _raw = [];
    private volatile IReadOnlyList<AppEntry> _apps = [];

    public IReadOnlyList<AppEntry> Apps => _apps;
    public bool HasCache { get; private set; }
    public DateTime? RefreshedAt { get; private set; }

    /// <summary>Instant: reads the cache from the last run, if any.</summary>
    public static AppCatalog LoadCached()
    {
        var catalog = new AppCatalog();
        try
        {
            if (File.Exists(CachePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(CachePath));
                var apps = new List<AppEntry>();
                foreach (var e in doc.RootElement.GetProperty("apps").EnumerateArray())
                    apps.Add(new AppEntry(
                        e.GetProperty("name").GetString()!, e.GetProperty("id").GetString()!,
                        e.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!).ToList(),
                        e.TryGetProperty("publisher", out var p) ? p.GetString() : null));
                catalog.Publish(apps);
                catalog.HasCache = apps.Count > 0;
            }
        }
        catch (Exception) { /* unreadable cache: a refresh will rebuild it */ }
        return catalog;
    }

    /// <summary>Rebuilds from the system (about a second) and saves the cache.</summary>
    public async Task RefreshAsync()
    {
        var startApps = await AppIndexer.LoadInstalledAsync();
        var enriched = await Task.Run(() => Enrich(startApps));
        Publish(enriched);
        RefreshedAt = DateTime.Now;
        HasCache = true;
        Save(enriched);
    }

    /// <summary>Counts a confirmation; true when the nickname became permanent with this one.</summary>
    public bool Learn(string spoken, string appDisplayName)
    {
        bool learned = _learned.Learn(spoken, appDisplayName);
        if (learned) _apps = _learned.Apply(_raw);
        return learned;
    }

    /// <summary>Adds the nicknames the user taught to other entries too (Windows settings pages).</summary>
    public IReadOnlyList<AppEntry> ApplyLearned(IReadOnlyList<AppEntry> entries) => _learned.Apply(entries);

    private void Publish(IReadOnlyList<AppEntry> raw)
    {
        _raw = raw;
        _apps = _learned.Apply(raw);
    }

    private static void Save(IReadOnlyList<AppEntry> apps)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        using var stream = File.Create(CachePath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WriteString("savedAt", DateTime.UtcNow);
        w.WriteStartArray("apps");
        foreach (var a in apps)
        {
            w.WriteStartObject();
            w.WriteString("name", a.DisplayName);
            w.WriteString("id", a.Id);
            if (a.Publisher is not null) w.WriteString("publisher", a.Publisher);
            w.WriteStartArray("aliases");
            foreach (var alias in a.Aliases) w.WriteStringValue(alias);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    // ---- enrichment from the registry -------------------------------------------------------------------------

    private static IReadOnlyList<AppEntry> Enrich(IReadOnlyList<AppEntry> startApps)
    {
        var programs = ReadAppPaths();       // "chrome" -> path
        var uninstall = ReadUninstallInfo(); // display name -> publisher

        return startApps.Select(app =>
        {
            var aliases = new List<string>(app.Aliases);
            var nameWords = TextNormalizer.Normalize(app.DisplayName).Split(' ');
            var squashedName = TextNormalizer.Squash(app.DisplayName);

            // Program names that appear in the display name: "chrome" for Google Chrome, "code" for Visual Studio Code.
            foreach (var program in programs)
                if (nameWords.Contains(program) || squashedName == program) aliases.Add(program);

            // Executable named in the launch id: ...\Code.exe, {GUID}\Foo\foo.exe
            var idExe = Path.GetFileNameWithoutExtension(app.Id.Split('\\', '/').LastOrDefault() ?? "");
            if (idExe.Length >= 2 && app.Id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) aliases.Add(idExe);

            string? publisher = uninstall.FirstOrDefault(u =>
            {
                var n = TextNormalizer.Squash(u.Name);
                return n.Length >= 3 && (n == squashedName || n.Contains(squashedName) || squashedName.Contains(n));
            }).Publisher;

            return app with { Aliases = aliases.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Publisher = publisher };
        }).ToList();
    }

    private static HashSet<string> ReadAppPaths()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            if (key is null) continue;
            foreach (var sub in key.GetSubKeyNames())
                if (sub.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    names.Add(sub[..^4].ToLowerInvariant());
        }
        return names;
    }

    private static List<(string Name, string? Publisher)> ReadUninstallInfo()
    {
        var list = new List<(string, string?)>();
        var roots = new (RegistryKey Hive, string Path)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in roots)
        {
            using var key = hive.OpenSubKey(path);
            if (key is null) continue;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(sub);
                if (item?.GetValue("DisplayName") is string name && name.Length > 0)
                    list.Add((name, item.GetValue("Publisher") as string));
            }
        }
        return list;
    }
}
