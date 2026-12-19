using System.Text.RegularExpressions;

namespace MoonLeap.Core.Rules;

/// <summary>Sites people name by voice ("chatgpt", "ai studio") and the browsers they name ("brave", "edge").</summary>
public static partial class RuleSites
{
    /// <summary>Spoken site name (normalized, as said) to its address. Longer names are tried first.</summary>
    public static readonly IReadOnlyDictionary<string, string> Known = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["chatgpt"] = "https://chatgpt.com/",
        ["chat gpt"] = "https://chatgpt.com/",
        ["chat gbt"] = "https://chatgpt.com/",
        ["chatgbt"] = "https://chatgpt.com/",
        ["chat gpd"] = "https://chatgpt.com/",
        ["gpt"] = "https://chatgpt.com/",
        ["open ai"] = "https://chatgpt.com/",
        ["claude"] = "https://claude.ai/",
        ["claude ai"] = "https://claude.ai/",
        ["cloud ai"] = "https://claude.ai/",
        ["clod"] = "https://claude.ai/",
        ["google ai studio"] = "https://aistudio.google.com/",
        ["ai studio"] = "https://aistudio.google.com/",
        ["aistudio"] = "https://aistudio.google.com/",
        ["gemini"] = "https://gemini.google.com/",
        ["google gemini"] = "https://gemini.google.com/",
        ["perplexity"] = "https://www.perplexity.ai/",
        ["copilot"] = "https://copilot.microsoft.com/",
        ["deepseek"] = "https://chat.deepseek.com/",
        ["grok"] = "https://grok.com/",
        ["wikipedia"] = "https://www.wikipedia.org/",
        ["wiki"] = "https://www.wikipedia.org/",
        ["youtube"] = "https://www.youtube.com/",
        ["you tube"] = "https://www.youtube.com/",
        ["youtube music"] = "https://music.youtube.com/",
        ["gmail"] = "https://mail.google.com/",
        ["g mail"] = "https://mail.google.com/",
        ["google mail"] = "https://mail.google.com/",
        ["google"] = "https://www.google.com/",
        ["google drive"] = "https://drive.google.com/",
        ["drive"] = "https://drive.google.com/",
        ["google docs"] = "https://docs.google.com/",
        ["google sheets"] = "https://sheets.google.com/",
        ["google calendar"] = "https://calendar.google.com/",
        ["google maps"] = "https://maps.google.com/",
        ["google photos"] = "https://photos.google.com/",
        ["google meet"] = "https://meet.google.com/",
        ["aniwatch"] = "https://aniwatch.com/",
        ["ani watch"] = "https://aniwatch.com/",
        ["anime watch"] = "https://aniwatch.com/",
        ["crunchyroll"] = "https://www.crunchyroll.com/",
        ["netflix"] = "https://www.netflix.com/",
        ["prime video"] = "https://www.primevideo.com/",
        ["amazon prime"] = "https://www.primevideo.com/",
        ["hotstar"] = "https://www.hotstar.com/",
        ["jiohotstar"] = "https://www.hotstar.com/",
        ["jio hotstar"] = "https://www.hotstar.com/",
        ["amazon"] = "https://www.amazon.in/",
        ["flipkart"] = "https://www.flipkart.com/",
        ["github"] = "https://github.com/",
        ["git hub"] = "https://github.com/",
        ["stack overflow"] = "https://stackoverflow.com/",
        ["stackoverflow"] = "https://stackoverflow.com/",
        ["reddit"] = "https://www.reddit.com/",
        ["twitter"] = "https://x.com/",
        ["x"] = "https://x.com/",
        ["instagram"] = "https://www.instagram.com/",
        ["insta"] = "https://www.instagram.com/",
        ["facebook"] = "https://www.facebook.com/",
        ["linkedin"] = "https://www.linkedin.com/",
        ["linked in"] = "https://www.linkedin.com/",
        ["outlook"] = "https://outlook.live.com/",
        ["hacker news"] = "https://news.ycombinator.com/",
        ["notion"] = "https://www.notion.so/",
        ["figma"] = "https://www.figma.com/",
        ["canva"] = "https://www.canva.com/",
        ["leetcode"] = "https://leetcode.com/",
        ["leet code"] = "https://leetcode.com/",
        ["hugging face"] = "https://huggingface.co/",
        ["huggingface"] = "https://huggingface.co/",
        ["twitch"] = "https://www.twitch.tv/",
        ["spotify web"] = "https://open.spotify.com/",
        ["whatsapp web"] = "https://web.whatsapp.com/",
        ["discord web"] = "https://discord.com/app",
    };

    /// <summary>Spoken site names that are ALSO the names of desktop apps: without a browser or "website" they mean the app.</summary>
    private static readonly HashSet<string> AlsoApps = new(StringComparer.Ordinal) { "outlook", "spotify web", "copilot", "netflix", "whatsapp web", "discord web", "notion", "figma" };

    /// <summary>True when the bare name should open the app, not the site, unless a browser or "site" was said.</summary>
    public static bool PrefersApp(string name) => AlsoApps.Contains(name);

    public static string? Lookup(string normalizedName)
    {
        var key = normalizedName.Trim();
        if (Known.TryGetValue(key, out var url)) return url;
        var squashed = key.Replace(" ", "");
        foreach (var (name, address) in Known)
            if (name.Replace(" ", "") == squashed) return address;
        return null;
    }

    /// <summary>True for an address that a known site name maps to (same host).</summary>
    public static bool IsKnownHost(string host)
    {
        foreach (var address in Known.Values)
            if (Uri.TryCreate(address, UriKind.Absolute, out var u) && string.Equals(u.Host, host, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>"brave", "brave browser", "google chrome", "microsoft edge", "mozilla firefox", "fire fox" to the browser.</summary>
    public static RuleBrowser? Browser(string normalized) => BrowserWord().Match(normalized) is { Success: true } m ? FromWord(m.Groups["b"].Value) : null;

    public static RuleBrowser FromWord(string word) => word.Replace(" ", "") switch
    {
        "chrome" or "googlechrome" or "crome" => RuleBrowser.Chrome,
        "edge" or "microsoftedge" or "msedge" => RuleBrowser.Edge,
        "brave" or "bravebrowser" => RuleBrowser.Brave,
        "firefox" or "mozillafirefox" or "mozilla" or "foxfire" => RuleBrowser.Firefox,
        _ => RuleBrowser.Default,
    };

    public static string BrowserName(RuleBrowser b) => b switch
    {
        RuleBrowser.Chrome => "Chrome",
        RuleBrowser.Edge => "Edge",
        RuleBrowser.Brave => "Brave",
        RuleBrowser.Firefox => "Firefox",
        _ => "your default browser",
    };

    /// <summary>The pattern for a browser name, for the parser.</summary>
    internal const string BrowserPattern = @"(?<b>google\s+chrome|chrome|crome|microsoft\s+edge|ms\s*edge|edge|brave(?:\s+browser)?|mozilla\s+firefox|mozilla|fire\s*fox|foxfire)";

    [GeneratedRegex(@"^\s*" + BrowserPattern + @"(?:\s+browser)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex BrowserWord();

    // ---- web addresses said or typed ----

    /// <summary>Common endings, so "notes dot txt" or "file.exe" is never taken for a web address.</summary>
    internal const string Tlds = "com|org|net|io|ai|co|in|dev|app|gg|tv|me|so|edu|gov|info|xyz|uk|us|ca|de|fr|jp|au|to|ly|fm|sh|site|online|tech|news|blog|wiki|page|live|watch|video|cc|biz";

    /// <summary>
    /// Turns spoken addresses into written ones before anything else reads the sentence: "aniwatch dot com" -> "aniwatch.com",
    /// "docs dot google dot com" -> "docs.google.com", "aniwatch com" -> "aniwatch.com" (only before a known ending).
    /// </summary>
    public static string JoinSpokenDots(string text)
    {
        var s = SpokenDot().Replace(text, m => DotWord().Replace(m.Value, "."));
        s = BareTld().Replace(s, m => m.Groups[1].Value + "." + m.Groups[2].Value);
        return s;
    }

    /// <summary>Every web address written in the text ("https://x.y/z", "www.example.com", "aniwatch.com/home") as an absolute https address, in order.</summary>
    public static IReadOnlyList<(int Index, int Length, string Url)> FindAddresses(string text)
    {
        var found = new List<(int, int, string)>();
        foreach (Match m in Address().Matches(text))
        {
            var raw = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '\'', '"');
            var candidate = raw.Contains("://", StringComparison.Ordinal) ? raw : "https://" + raw;
            if (RuleSafety.SafeUrl(candidate) is { } url) found.Add((m.Index, raw.Length, url));
        }
        return found;
    }

    /// <summary>"aniwatch.com" for "https://aniwatch.com/": how an address is read back.</summary>
    public static string Short(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        var path = u.PathAndQuery == "/" ? "" : u.PathAndQuery;
        return host + path;
    }

    /// <summary>A chain of words joined by "dot" that ends in a known ending: "docs dot google dot com".</summary>
    [GeneratedRegex(@"\b[a-z0-9][a-z0-9-]*(?:\s+dot\s+[a-z0-9][a-z0-9-]*)*\s+dot\s+(?:" + Tlds + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpokenDot();

    [GeneratedRegex(@"\s+dot\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DotWord();

    /// <summary>"aniwatch com": only the endings nobody says as a word ("watch tv", "sign in" stay as they are).</summary>
    [GeneratedRegex(@"\b([a-z0-9][a-z0-9-]{2,})\s+(com|org|net|io)\b(?!\s*\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareTld();

    [GeneratedRegex(@"(?:https?://[^\s""'<>]+|\b(?:www\.)?(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:" + Tlds + @")\b(?:/[^\s""'<>,]*)?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
