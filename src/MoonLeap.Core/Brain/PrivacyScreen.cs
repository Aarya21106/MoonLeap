using MoonLeap.Core.Agent;

namespace MoonLeap.Core.Brain;

/// <summary>
/// Password managers that show up inside another app (a browser extension's popup, an autofill list) rather than as their own
/// program. When the screen mentions one, the turn is routed as if that privacy app were in front: never to a cloud brain.
/// </summary>
public static class PrivacyScreen
{
    private static readonly (string Word, string App)[] Managers =
    [
        ("bitwarden", "bitwarden"), ("1password", "1password"), ("lastpass", "lastpass"), ("dashlane", "dashlane"),
        ("keepassxc", "keepassxc"), ("keepass", "keepass"), ("enpass", "enpass"),
    ];

    /// <summary>The privacy app name (as in the default Settings > Brains list) of a password manager the screen shows, or null.</summary>
    public static string? PasswordManagerOn(UiSnapshot? snapshot)
    {
        if (snapshot is null) return null;
        if (Mentions(snapshot.Title) is { } inTitle) return inTitle;
        foreach (var e in snapshot.Elements)
            if ((Mentions(e.Name) ?? Mentions(e.AutomationId)) is { } hit) return hit;
        return null;
    }

    /// <summary>The app a brain turn should be routed for: a password manager on screen wins over the app in front.</summary>
    public static string? RouteApp(UiSnapshot? snapshot, string? fallback) => PasswordManagerOn(snapshot) ?? (snapshot is { App.Length: > 0 } ? snapshot.App : fallback);

    private static string? Mentions(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var squashed = text.Replace(" ", "", StringComparison.Ordinal);
        foreach (var (word, app) in Managers)
            if (squashed.Contains(word, StringComparison.OrdinalIgnoreCase)) return app;
        return null;
    }
}
