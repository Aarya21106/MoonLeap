using System.Text.Json;
using Daxon.Core.Apps;

namespace Daxon.Platform.Windows.Apps;

/// <summary>Which processes belong to which app (by display name), learned when Daxon launches apps. Stored locally.</summary>
public sealed class ProcessMap
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daxon", "process-map.json");

    private readonly Dictionary<string, SortedSet<string>> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public static ProcessMap Load()
    {
        var map = new ProcessMap();
        try
        {
            if (!File.Exists(FilePath)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            foreach (var app in doc.RootElement.EnumerateObject())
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

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var stream = File.Create(FilePath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        foreach (var (app, set) in _map.OrderBy(x => x.Key))
        {
            w.WriteStartArray(app);
            foreach (var p in set) w.WriteStringValue(p);
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }
}
