using System.Text.Json;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>What the user has confirmed: how they say an app's name ("room" means Zoom). Stored locally.</summary>
public sealed class LearnedAliases
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap", "learned-aliases.json");

    public static string DefaultPendingPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap", "learned-pending.json");

    private readonly Dictionary<string, string> _spokenToApp = new(StringComparer.OrdinalIgnoreCase);
    private string _filePath = FilePath;
    private string PendingPath = DefaultPendingPath;
    private readonly Dictionary<string, int> _pending = new(StringComparer.OrdinalIgnoreCase);
    private ConfirmationCounter? _counter;

    /// <summary>Another set of nicknames kept in its own files, such as the ones for contacts.</summary>
    public static LearnedAliases Load(string filePath, string pendingPath) => Load(new LearnedAliases { _filePath = filePath, PendingPath = pendingPath });

    public static LearnedAliases Load() => Load(new LearnedAliases());

    private static LearnedAliases Load(LearnedAliases learned)
    {
        var path = learned._filePath;
        try
        {
            if (!File.Exists(path)) return learned;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.GetString() is { Length: > 0 } app) learned._spokenToApp[p.Name] = app;
        }
        catch (Exception) { /* a damaged file just means nothing is learned yet */ }
        try
        {
            if (File.Exists(learned.PendingPath))
                foreach (var p in JsonDocument.Parse(File.ReadAllText(learned.PendingPath)).RootElement.EnumerateObject())
                    learned._pending[p.Name] = p.Value.GetInt32();
        }
        catch (Exception) { /* pending counts are only a convenience */ }
        return learned;
    }

    /// <summary>
    /// Counts one confirmation that <paramref name="spoken"/> means <paramref name="appDisplayName"/>; the nickname is stored when the same
    /// confirmation has happened twice. Returns true when it was stored now.
    /// </summary>
    public bool Learn(string spoken, string appDisplayName)
    {
        var key = TextNormalizer.Squash(spoken);
        if (key.Length < 2 || _spokenToApp.TryGetValue(key, out var existing) && existing == appDisplayName) return false;
        _counter ??= new ConfirmationCounter(_pending);
        bool permanent = _counter.Record(spoken, appDisplayName);
        Directory.CreateDirectory(Path.GetDirectoryName(PendingPath)!);
        using (var pendingStream = File.Create(PendingPath))
        using (var pw = new Utf8JsonWriter(pendingStream, new JsonWriterOptions { Indented = true }))
        {
            pw.WriteStartObject();
            foreach (var (k, v) in _pending.OrderBy(x => x.Key)) pw.WriteNumber(k, v);
            pw.WriteEndObject();
        }
        if (!permanent) return false;
        _spokenToApp[key] = appDisplayName;
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        using var stream = File.Create(_filePath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        foreach (var (k, v) in _spokenToApp.OrderBy(x => x.Key)) w.WriteString(k, v);
        w.WriteEndObject();
        return true;
    }

    /// <summary>App names the user has taught MoonLeap an alias for.</summary>
    public IEnumerable<string> Targets() => _spokenToApp.Values.Distinct(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AppEntry> Apply(IReadOnlyList<AppEntry> apps)
    {
        if (_spokenToApp.Count == 0) return apps;
        return apps.Select(a =>
        {
            var extra = _spokenToApp.Where(kv => kv.Value.Equals(a.DisplayName, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
            return extra.Count == 0 ? a : a with { Aliases = [.. a.Aliases, .. extra] };
        }).ToList();
    }
}
