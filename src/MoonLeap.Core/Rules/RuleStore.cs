using System.Text.Json;

namespace MoonLeap.Core.Rules;

/// <summary>
/// The user's rules, in %APPDATA%\MoonLeap\rules.json (MOONLEAP_RULES_PATH overrides it, for tests and dry runs). Every rule is checked
/// again when the file is read, so a hand edit cannot smuggle in a path or a script; a damaged file is kept aside as rules.json.bad
/// and reads as no rules. Writes go to a temporary file first and then replace the old one, so a crash never leaves half a file.
/// </summary>
public sealed class RuleStore
{
    private readonly object _gate = new();
    private IReadOnlyList<Rule> _cached = [];
    private DateTime _cachedStamp = DateTime.MinValue;
    private long _cachedLength = -1;

    public RuleStore(string? path = null) => FilePath = path ?? DefaultPath;

    public string FilePath { get; }

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("MOONLEAP_RULES_PATH") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap", "rules.json");

    /// <summary>The rules, read again only when the file changed (cheap enough to call on every utterance).</summary>
    public IReadOnlyList<Rule> Current
    {
        get
        {
            lock (_gate)
            {
                var info = new FileInfo(FilePath);
                var stamp = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
                var length = info.Exists ? info.Length : -1;
                if (stamp != _cachedStamp || length != _cachedLength)
                {
                    _cached = Load();
                    _cachedStamp = stamp;
                    _cachedLength = length;
                }
                return _cached;
            }
        }
    }

    /// <summary>Reads the file. Rules that fail the check are dropped (and reported in <paramref name="dropped"/>).</summary>
    public IReadOnlyList<Rule> Load() => Load(out _);

    public IReadOnlyList<Rule> Load(out int dropped)
    {
        dropped = 0;
        string json;
        try
        {
            if (!File.Exists(FilePath)) return [];
            json = File.ReadAllText(FilePath);
        }
        catch (IOException) { return _cached; }
        catch (UnauthorizedAccessException) { return []; }
        return Parse(json, out dropped, onDamaged: KeepDamagedCopy);
    }

    /// <summary>The checked rules in a rules.json text. A file that is not JSON at all reads as none.</summary>
    public static IReadOnlyList<Rule> Parse(string json, out int dropped, Action? onDamaged = null)
    {
        dropped = 0;
        RuleFile? file;
        try { file = JsonSerializer.Deserialize(json, RuleJson.Default.RuleFile); }
        catch (JsonException) { onDamaged?.Invoke(); return []; }
        var rules = new List<Rule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in file?.Rules ?? [])
        {
            if (RuleSafety.Validate(rule, out _) is { } ok && rules.Count < RuleSafety.MaxRules)
            {
                if (!seen.Add(ok.Id)) ok.Id = Rule.NewId();
                rules.Add(ok);
            }
            else dropped++;
        }
        return rules;
    }

    public static string ToJson(IEnumerable<Rule> rules) =>
        JsonSerializer.Serialize(new RuleFile { Rules = rules.ToList() }, RuleJson.Default.RuleFile);

    /// <summary>Replaces the file with these rules (each checked again; one that fails is not written).</summary>
    public void Save(IEnumerable<Rule> rules)
    {
        var clean = rules.Select(r => RuleSafety.Validate(r, out _)).OfType<Rule>().Take(RuleSafety.MaxRules).ToList();
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, ToJson(clean));
            File.Move(temp, FilePath, overwrite: true);
            _cached = clean;
            var info = new FileInfo(FilePath);
            _cachedStamp = info.LastWriteTimeUtc;
            _cachedLength = info.Length;
        }
    }

    /// <summary>Adds the rule, replacing any rule that already uses one of its phrases (or the existing snap rule). Returns the saved copy.</summary>
    public Rule Add(Rule rule)
    {
        var clean = RuleSafety.Validate(rule, out var why) ?? throw new ArgumentException(why, nameof(rule));
        lock (_gate)
        {
            var rules = Load().Where(r => !Clashes(r, clean)).ToList();
            rules.Add(clean);
            Save(rules);
        }
        return clean;
    }

    /// <summary>The existing rules that <paramref name="rule"/> would replace (same phrase, or both are snap rules).</summary>
    public static IReadOnlyList<Rule> Replaced(Rule rule, IEnumerable<Rule> existing) => existing.Where(r => Clashes(r, rule)).ToList();

    private static bool Clashes(Rule a, Rule b) =>
        a.Id == b.Id
        || (a.TriggerKind == RuleTriggerKind.DoubleSnap && b.TriggerKind == RuleTriggerKind.DoubleSnap)
        || a.Triggers.Intersect(b.Triggers, StringComparer.Ordinal).Any();

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var rules = Load().ToList();
            if (rules.RemoveAll(r => r.Id == id) == 0) return false;
            Save(rules);
            return true;
        }
    }

    public bool SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            var rules = Load().ToList();
            var rule = rules.FirstOrDefault(r => r.Id == id);
            if (rule is null) return false;
            rule.Enabled = enabled;
            Save(rules);
            return true;
        }
    }

    private void KeepDamagedCopy()
    {
        try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
