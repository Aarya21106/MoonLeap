using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Dictation;

public static class DictationStyles
{
    /// <summary>
    /// The style for the app in front: the first <see cref="DictationSettings.AppStyles"/> entry whose app matches the process name
    /// (case-insensitive, spaces trimmed, a ".exe" ending ignored on either side), else <see cref="DictationSettings.Style"/>.
    /// </summary>
    public static DictationStyle For(DictationSettings settings, string? appProcessName)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var app = AppName(appProcessName);
        if (app.Length > 0 && settings.AppStyles is { } styles)
            foreach (var entry in styles)
                if (entry is not null && string.Equals(AppName(entry.App), app, StringComparison.OrdinalIgnoreCase)) return entry.Style;
        return settings.Style;
    }

    private static string AppName(string? name)
    {
        var s = (name ?? "").Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4].TrimEnd();
        return s;
    }
}
