namespace MoonLeap.Core.Apps;

/// <summary>An app the user can name: installed (Id = launch id) or running (Id = process name).</summary>
public sealed record AppEntry(string DisplayName, string Id, IReadOnlyList<string> Aliases, string? Publisher = null)
{
    public AppEntry(string displayName, string id) : this(displayName, id, []) { }
}

/// <summary>Spoken shorthands that do not resemble the app's display name.</summary>
public static class AppAliases
{
    private static readonly (string Alias, string NameContains)[] Table =
    [
        ("vs code", "visual studio code"), ("vscode", "visual studio code"), ("vsc", "visual studio code"), ("code", "visual studio code"),
        ("edge", "microsoft edge"), ("explorer", "file explorer"), ("files", "file explorer"),
        ("terminal", "terminal"), ("cmd", "command prompt"), ("command prompt", "command prompt"),
        ("chat gpt", "chatgpt"), ("gpt", "chatgpt"), ("store", "microsoft store"),
        ("ms word", "word"), ("ppt", "powerpoint"), ("power point", "powerpoint"),
        ("task manager", "task manager"), ("win ui", "winui"), ("win get", "winget"),
    ];

    public static AppEntry WithAliases(AppEntry entry)
    {
        var name = entry.DisplayName.ToLowerInvariant();
        var extra = Table.Where(t => name.Contains(t.NameContains)).Select(t => t.Alias).ToList();
        return extra.Count == 0 ? entry : entry with { Aliases = [.. entry.Aliases, .. extra] };
    }
}

/// <summary>Named sets of processes for "close all browsers" style commands.</summary>
public static class AppGroups
{
    private static readonly Dictionary<string, string[]> Groups = new()
    {
        ["browsers"] = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi"],
        ["browser"] = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi"],
        ["office apps"] = ["winword", "excel", "powerpnt", "outlook", "onenote"],
    };

    public static bool TryGet(string target, out IReadOnlySet<string> processNames)
    {
        if (Groups.TryGetValue(target, out var names))
        {
            processNames = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return true;
        }
        processNames = new HashSet<string>();
        return false;
    }
}
