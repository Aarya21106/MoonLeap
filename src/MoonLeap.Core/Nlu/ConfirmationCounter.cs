namespace MoonLeap.Core.Nlu;

/// <summary>
/// Counts how often the user confirmed that a phrase meant a target. A nickname is only learned on the second confirmation, so one
/// mishearing that happens to get a "yes" (the recogniser heard "this file", the user said yes to Discord) does not become permanent.
/// </summary>
public sealed class ConfirmationCounter(IDictionary<string, int>? counts = null)
{
    public const int Required = 2;
    private readonly IDictionary<string, int> _counts = counts ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, int> Counts => (IReadOnlyDictionary<string, int>)_counts;

    /// <summary>Records one confirmation; true when it was the one that makes the nickname permanent.</summary>
    public bool Record(string spoken, string target)
    {
        var key = TextNormalizer.Squash(spoken) + "=>" + target;
        int n = _counts.TryGetValue(key, out var seen) ? seen + 1 : 1;
        if (n >= Required) { _counts.Remove(key); return true; }
        _counts[key] = n;
        return false;
    }
}
