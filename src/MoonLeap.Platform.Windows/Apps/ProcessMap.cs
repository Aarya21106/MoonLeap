using System.Text.Json;
using MoonLeap.Core.Apps;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Which processes belong to which app (by display name), learned when MoonLeap launches apps. Stored locally.</summary>
public sealed class ProcessMap
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "process-map.json");

    private readonly Dictionary<string, SortedSet<string>> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    /// <summary>Stored as "_v". Version 2 maps are only written by causal learning (see <see cref="AppTracker"/>); older files may hold processes that were attributed by timing alone.</summary>
    private const int CurrentVersion = 2;
    private const string VersionKey = "_v";

    /// <summary>True for a map file written before version 2: it may hold wrong attributions and should be passed through <see cref="Migrate"/> once.</summary>
    public bool IsLegacy { get; private set; }

    public static ProcessMap Load()
    {
        var map = new ProcessMap();
        try
        {
            if (!File.Exists(FilePath)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            map.IsLegacy = !doc.RootElement.TryGetProperty(VersionKey, out _);
            foreach (var app in doc.RootElement.EnumerateObject().Where(a => a.Value.ValueKind == JsonValueKind.Array))
                map._map[app.Name] = new SortedSet<string>(
                    app.Value.EnumerateArray().Select(e => e.GetString()!).Where(s => s.Length > 0 && !SharedProcesses.IsShared(s)), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception) { /* damaged file: start empty */ }
        return map;
    }

    public IReadOnlyList<(string App, IReadOnlyList<string> Processes)> Entries()
    {
        lock (_gate) return _map.Select(kv => (kv.Key, (IReadOnlyList<string>)kv.Value.ToList())).ToList();
    }

    /// <summary>Adds the processes seen for an app. Returns the names that were new.</summary>
    public IReadOnlyList<string> Add(string appName, IEnumerable<string> processNames)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue(appName, out var set)) _map[appName] = set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var added = processNames.Where(n => !SharedProcesses.IsShared(n)).Where(set.Add).ToList();
            if (added.Count > 0) Save();
            return added;
        }
    }

    /// <summary>
    /// One-time clean-up of a legacy map: drops every process for which <paramref name="misattributed"/> says it belongs to some other app,
    /// then stamps the file so it never runs again. Dropped processes are simply learned again, correctly, the next time the app is launched.
    /// </summary>
    public IReadOnlyList<(string App, string Process)> Migrate(Func<string, string, bool> misattributed)
    {
        lock (_gate)
        {
            var removed = new List<(string, string)>();
            foreach (var (app, set) in _map.ToList())
            {
                foreach (var process in set.Where(p => misattributed(app, p)).ToList())
                {
                    set.Remove(process);
                    removed.Add((app, process));
                }
                if (set.Count == 0) _map.Remove(app);
            }
            IsLegacy = false;
            Save();
            return removed;
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var stream = File.Create(FilePath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        if (!IsLegacy) w.WriteNumber(VersionKey, CurrentVersion); // an unmigrated file must stay recognisable as legacy
        foreach (var (app, set) in _map.OrderBy(x => x.Key))
        {
            w.WriteStartArray(app);
            foreach (var p in set) w.WriteStringValue(p);
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }
}
