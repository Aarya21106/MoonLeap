using System.Text.Json;
using Daxon.Core.Apps;
using Daxon.Core.Nlu;

namespace Daxon.Platform.Windows.Apps;

/// <summary>How often and how recently each app was opened, focused or closed through Daxon. Stored locally.</summary>
public sealed class UsageStore
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daxon", "usage.json");

    private readonly Dictionary<string, (int Count, DateTime Last)> _usage = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public static UsageStore Load()
    {
        var store = new UsageStore();
        try
        {
            if (!File.Exists(FilePath)) return store;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            foreach (var app in doc.RootElement.EnumerateObject())
                store._usage[app.Name] = (app.Value.GetProperty("count").GetInt32(), app.Value.GetProperty("last").GetDateTime());
        }
        catch (Exception) { /* damaged file: start fresh */ }
        return store;
    }

    public void Record(string appName)
    {
        lock (_gate)
        {
            _usage.TryGetValue(appName, out var u);
            _usage[appName] = (u.Count + 1, DateTime.UtcNow);
            Save();
        }
    }

    /// <summary>The apps used most through Daxon, most used first.</summary>
    public IReadOnlyList<string> Top(int count)
    {
        lock (_gate) return _usage.OrderByDescending(x => x.Value.Count).ThenByDescending(x => x.Value.Last).Take(count).Select(x => x.Key).ToList();
    }

    /// <summary>The preference for an app, for use as the matcher's prior.</summary>
    public double Prior(AppEntry app)
    {
        lock (_gate)
            return _usage.TryGetValue(app.DisplayName, out var u) ? UsagePrior.Compute(u.Count, DateTime.UtcNow - u.Last) : 0;
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var stream = File.Create(FilePath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        foreach (var (name, (count, last)) in _usage.OrderBy(x => x.Key))
        {
            w.WriteStartObject(name);
            w.WriteNumber("count", count);
            w.WriteString("last", last);
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }
}
