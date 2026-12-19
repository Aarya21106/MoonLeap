using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>Lock, sleep, shut down, restart or sign out of Windows. All but Lock lose work if something is unsaved, so the host asks first.</summary>
public enum PowerAction { Lock, Sleep, ShutDown, Restart, SignOut }

/// <summary>"lock the computer", "shut down the pc", "sign out".</summary>
public sealed record PowerIntent(PowerAction Action) : Intent
{
    /// <summary>Whether the user must confirm before it happens (everything but locking).</summary>
    public bool NeedsConfirmation => Action != PowerAction.Lock;
}

/// <summary>"set volume to 40": the system volume as a percentage (0 to 100).</summary>
public sealed record VolumeSetIntent(int Percent) : Intent;

/// <summary>"what time is it", "what's the date today": answered on this PC, no brain and no search.</summary>
public sealed record TimeIntent(bool Date) : Intent;

/// <summary>"go to example.com", "open youtube" (when no YouTube app is installed): the page in the default browser.</summary>
public sealed record OpenSiteIntent(string Name, string Url) : Intent;

/// <summary>"search youtube for cat videos", "search amazon for headphones": the site's own search, in the default browser.</summary>
public sealed record SiteSearchIntent(string Site, string Query, string Url) : Intent;

/// <summary>
/// Everyday commands that are not app commands: power and lock, an exact volume, the time, and websites. Every pattern matches the whole
/// utterance, so "I locked the computer" or "should I restart" is never one.
/// </summary>
public static partial class EverydayIntents
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Machine = @"(?:(?:the|my|this|your)\s+)?(?:computer|pc|laptop|system|machine|device|workstation|windows)";

    [GeneratedRegex(@"^lock\s+(?:(?:the|my|this)\s+)?(?:computer|pc|laptop|system|machine|device|workstation|screen|windows)(?:\s+(?:now|please))?$|^lock\s+(?:it|everything)\s+up$", Opt)]
    private static partial Regex Lock();
    [GeneratedRegex(@"^(?:put|send)\s+" + Machine + @"\s+to\s+sleep$|^(?:sleep|hibernate)\s+" + Machine + @"$|^(?:go\s+to\s+)?sleep\s+mode$", Opt)]
    private static partial Regex Sleep();
    [GeneratedRegex(@"^(?:shut\s*down|power\s+(?:off|down)|turn\s+off|switch\s+off)\s+" + Machine + @"$|^(?:shut\s*down|power\s+off)$", Opt)]
    private static partial Regex ShutDown();
    [GeneratedRegex(@"^(?:restart|reboot)\s+" + Machine + @"$|^reboot$", Opt)]
    private static partial Regex Restart();
    [GeneratedRegex(@"^(?:sign|log)\s*(?:out|off)(?:\s+(?:of|from)\s+(?:windows|the\s+computer|my\s+account|this\s+account))?$", Opt)]
    private static partial Regex SignOut();

    [GeneratedRegex(@"^(?:set|change|put|turn)\s+(?:the\s+)?(?:volume|sound)\s+(?:to|at)\s+(?<n>\d{1,3})(?:\s*(?:%|percent))?$|^volume\s+(?:to\s+)?(?<n>\d{1,3})(?:\s*(?:%|percent))?$|^(?:set\s+)?(?<n>\d{1,3})\s*(?:%|percent)\s+volume$", Opt)]
    private static partial Regex VolumeTo();

    [GeneratedRegex(@"^(?:what(?:['’]?s|\s+is)\s+the\s+time(?:\s+(?:now|right\s+now))?|what\s+time\s+is\s+it(?:\s+(?:now|right\s+now))?|(?:tell\s+me\s+)?the\s+time(?:\s+please)?|time\s+(?:now|please)|current\s+time|what\s+time\s+it\s+is)$", Opt)]
    private static partial Regex TimeAsk();
    [GeneratedRegex(@"^(?:what(?:['’]?s|\s+is)\s+(?:the\s+|today['’]?s\s+)?(?:date|day)(?:\s+today)?|what\s+(?:day|date)\s+is\s+(?:it|today)(?:\s+today)?|today['’]?s\s+date|(?:tell\s+me\s+)?the\s+date|what\s+is\s+today)$", Opt)]
    private static partial Regex DateAsk();

    [GeneratedRegex(@"^(?:(?:hey|ok|okay)[\s,]+)?(?:(?:moon\s?leap|moon)[\s,]+)?(?:(?:please|pls|just)[\s,]+)*")] private static partial Regex Lead();
    [GeneratedRegex(@"[\s.!?,]+$")] private static partial Regex EndPunctuation();
    [GeneratedRegex(@"(?:[\s,]+(?:please|pls|now|for\s+me|thanks|thank\s+you))+$", Opt)] private static partial Regex Tail();

    private static string Plain(string s) => Tail().Replace(Lead().Replace(EndPunctuation().Replace(s.Trim().Replace('’', '\''), ""), ""), "").Trim();

    /// <summary>The power or lock command, the exact volume or the time question in these words, or null.</summary>
    public static Intent? Parse(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length > 120) return null;
        var s = Plain(transcript);
        if (Lock().IsMatch(s)) return new PowerIntent(PowerAction.Lock);
        if (Sleep().IsMatch(s)) return new PowerIntent(PowerAction.Sleep);
        if (ShutDown().IsMatch(s)) return new PowerIntent(PowerAction.ShutDown);
        if (Restart().IsMatch(s)) return new PowerIntent(PowerAction.Restart);
        if (SignOut().IsMatch(s)) return new PowerIntent(PowerAction.SignOut);
        if (VolumeTo().Match(s) is { Success: true } v && int.TryParse(v.Groups["n"].Value, out var n) && n is >= 0 and <= 100) return new VolumeSetIntent(n);
        if (TimeAsk().IsMatch(s)) return new TimeIntent(Date: false);
        if (DateAsk().IsMatch(s)) return new TimeIntent(Date: true);
        return SiteSearch(s);
    }

    // ---- websites ----

    private sealed record Site(string Name, string Home, string? Search);

    private static readonly Dictionary<string, Site> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = new("YouTube", "https://www.youtube.com", "https://www.youtube.com/results?search_query="),
        ["amazon"] = new("Amazon", "https://www.amazon.in", "https://www.amazon.in/s?k="),
        ["flipkart"] = new("Flipkart", "https://www.flipkart.com", "https://www.flipkart.com/search?q="),
        ["wikipedia"] = new("Wikipedia", "https://www.wikipedia.org", "https://en.wikipedia.org/w/index.php?search="),
        ["github"] = new("GitHub", "https://github.com", "https://github.com/search?q="),
        ["reddit"] = new("Reddit", "https://www.reddit.com", "https://www.reddit.com/search/?q="),
        ["stack overflow"] = new("Stack Overflow", "https://stackoverflow.com", "https://stackoverflow.com/search?q="),
        ["google maps"] = new("Google Maps", "https://maps.google.com", "https://www.google.com/maps/search/"),
        ["maps"] = new("Google Maps", "https://maps.google.com", "https://www.google.com/maps/search/"),
        ["netflix"] = new("Netflix", "https://www.netflix.com", "https://www.netflix.com/search?q="),
        ["gmail"] = new("Gmail", "https://mail.google.com", null),
        ["google drive"] = new("Google Drive", "https://drive.google.com", null),
        ["facebook"] = new("Facebook", "https://www.facebook.com", null),
        ["instagram"] = new("Instagram", "https://www.instagram.com", null),
        ["linkedin"] = new("LinkedIn", "https://www.linkedin.com", null),
        ["chatgpt"] = new("ChatGPT", "https://chatgpt.com", null),
        ["chat gpt"] = new("ChatGPT", "https://chatgpt.com", null),
        ["twitter"] = new("X", "https://x.com", null),
    };

    private const string SiteNames = @"(?<site>you\s?tube|amazon|flipkart|wikipedia|git\s?hub|reddit|stack\s?overflow|google\s+maps|maps|netflix)";

    // "search youtube for cat videos", "search on amazon for headphones", "search for cats on youtube", "youtube search cat videos",
    // Tanglish "youtube la search pannu tamil songs", "youtube la tamil songs search pannu".
    [GeneratedRegex(@"^(?:search|look\s+up|find)\s+(?:on\s+|in\s+)?" + SiteNames + @"\s+(?:for\s+|about\s+)?(?!(?:on|in|using|with)\s)(?<q>\S.*)$"
        + @"|^(?:search|look\s+up|find)\s+(?:for\s+)?(?<q>\S.*?)\s+(?:on|in)\s+" + SiteNames + @"$"
        + @"|^" + SiteNames + @"\s+search\s+(?:for\s+)?(?<q>\S.*)$"
        + @"|^(?:on|in)\s+" + SiteNames + @"[\s,]+search\s+(?:for\s+)?(?<q>\S.*)$"
        + @"|^" + SiteNames + @"\s+(?:la|le|il|la\s+poi)\s+search\s+(?:pannu\w*|panni\s+\w+|podu)\s+(?<q>\S.*)$"
        + @"|^" + SiteNames + @"\s+(?:la|le|il)\s+(?<q>\S.*?)\s+(?:nu\s+)?search\s+(?:pannu\w*|panni\s+\w+|podu)$", Opt)]
    private static partial Regex SiteSearchPhrase();

    private static Intent? SiteSearch(string s)
    {
        if (SiteSearchPhrase().Match(s) is not { Success: true } m) return null;
        var key = Regex.Replace(m.Groups["site"].Value.ToLowerInvariant(), @"\s+", " ").Replace("you tube", "youtube").Replace("git hub", "github").Replace("stackoverflow", "stack overflow");
        if (!Sites.TryGetValue(key, out var site) || site.Search is null) return null;
        var q = m.Groups["q"].Value.Trim().Trim('"', '\'', ',');
        if (q.Length is 0 or > 200 || !q.Any(char.IsLetterOrDigit)) return null;
        var url = site.Search + Uri.EscapeDataString(q);
        return new SiteSearchIntent(site.Name, q, url);
    }

    /// <summary>
    /// The website an "open youtube" names, when the name is a known site ("youtube", "gmail", "amazon"); null otherwise. The host uses it
    /// only when no installed app answers to the name.
    /// </summary>
    public static OpenSiteIntent? SiteFor(ParsedCommand command)
    {
        if (command.Verb != CommandVerb.Open) return null;
        var name = CommandParser.CleanName(command.Target);
        name = Regex.Replace(name, @"\s+(?:website|site|web\s?site|dot\s+com|com)$", "").Replace("you tube", "youtube");
        return Sites.TryGetValue(name, out var site) ? new OpenSiteIntent(site.Name, site.Home) : null;
    }
}

/// <summary>
/// Talk that is not a request: questions ("should I open chrome", "did you close it"), the past and other people ("I opened chrome
/// yesterday", "my friend closed notepad"), feelings and statements ("I hate opening calculator", "the song was nice"). Never read as a
/// command, never guessed at, and never sent to a brain or the agent.
/// </summary>
public static partial class Talk
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:should|shall|did|does|do|is|are|was|were|why|how|what|when|where|who|whom|whose|which|have|has|had|am|isn['’]?t|aren['’]?t|wasn['’]?t|didn['’]?t|doesn['’]?t|haven['’]?t|won['’]?t|wouldn['’]?t|couldn['’]?t|shouldn['’]?t|may\s+i|might)\b", Opt)]
    private static partial Regex Question();

    // Somebody doing or feeling something: "I opened", "my friend closed", "we were", "he likes". Not "I want to ..." (a request).
    [GeneratedRegex(@"^(?:i|we|he|she|they|you|it|it['’]s|i['’]m|i['’]ve|i['’]d(?!\s+like)|i['’]ll|my|his|her|their|our|your|someone|somebody|everyone|nobody)\b", Opt)]
    private static partial Regex Someone();
    [GeneratedRegex(@"^(?:i|we)\s+(?:want|need|would\s+like|['’]d\s+like|wanna|wish)\b|^i['’]d\s+like\b|^(?:i|we)\s+(?:want|need)\s+(?:you|u)\s+to\b", Opt)]
    private static partial Regex Request();
    [GeneratedRegex(@"^(?:the|this|that|these|those)\s+(?:\S+\s+){0,3}(?:is|was|were|are|looks|looked|sounds|sounded|seems|seemed|feels|felt|has|had)\b", Opt)]
    private static partial Regex Statement();

    /// <summary>Whether the words are talk, not a request (see the class summary). Polite wrappers are taken off first ("can you open ...").</summary>
    public static bool IsTalk(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return false;
        var s = (SpokenCommand.Clean(transcript) ?? transcript).Trim().TrimStart(',', '.', ' ');
        s = Regex.Replace(s, @"^(?:(?:um+|uh+|er+m?|hmm+|ah+|so|well|oh|hey|ok|okay)\b[,.]?\s*)+", "", Opt);
        if (EverydayIntents.Parse(s) is TimeIntent) return false;
        if (Question().IsMatch(s)) return true;
        if (Someone().IsMatch(s) && !Request().IsMatch(s)) return true;
        return Statement().IsMatch(s);
    }
}
