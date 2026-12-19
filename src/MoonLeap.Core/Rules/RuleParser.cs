using System.Text.RegularExpressions;

namespace MoonLeap.Core.Rules;

public enum RuleCommandKind { None, Define, DefineUnclear, List, Delete, DeleteAll, Enable, Disable }

/// <summary>What a sentence about rules asks for. <see cref="Rule"/> for Define; <see cref="Name"/> for Delete / Enable / Disable.</summary>
public sealed record RuleCommand(RuleCommandKind Kind, Rule? Rule = null, string? Name = null, string? Why = null)
{
    public static readonly RuleCommand None = new(RuleCommandKind.None);
}

/// <summary>
/// Deterministic reading of rule sentences, in casual English, flawed English and Tanglish:
/// "new rule: whenever I say anime time, open aniwatch.com in Brave", "when I say startup tabs open chatgpt, claude, and google ai studio",
/// "whenever I snap twice open chatgpt", "anime time sonna aniwatch brave la open pannu", "delete the anime time rule", "what rules do I have".
/// </summary>
public static partial class RuleParser
{
    public static RuleCommand Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 600) return RuleCommand.None;
        var plain = StripLead(RuleText.Clean(text));
        if (ListRules().IsMatch(plain)) return new(RuleCommandKind.List);
        if (DeleteAll().IsMatch(plain)) return new(RuleCommandKind.DeleteAll);
        if (DeleteRule().Match(plain) is { Success: true } d) return new(RuleCommandKind.Delete, Name: NameOf(d));
        if (ToggleRule().Match(plain) is { Success: true } t)
            return new(Off().IsMatch(t.Groups["v"].Value) ? RuleCommandKind.Disable : RuleCommandKind.Enable, Name: NameOf(t));
        if (!LooksLikeDefinition(text)) return RuleCommand.None;
        return ParseDefinition(text) is { } rule ? new(RuleCommandKind.Define, rule) : new(RuleCommandKind.DefineUnclear, Why: "I couldn't work out that rule");
    }

    /// <summary>True when the sentence sets up a rule (a cue such as "new rule", "whenever I say", "sonna"), parsed or not.</summary>
    public static bool LooksLikeDefinition(string text)
    {
        var s = StripLead(RuleText.Clean(text));
        return Cue().IsMatch(s) || WhenISay().IsMatch(s) || SnapCue().IsMatch(s) || TanglishCue().IsMatch(s);
    }

    private static string NameOf(Match m) => RuleText.NormalizeTrigger(m.Groups["n"].Value);

    /// <summary>The rule, checked by <see cref="RuleSafety"/>, or null.</summary>
    public static Rule? ParseDefinition(string text)
    {
        // Anything that names a file, a path or a non-web link is never a rule, whatever else the sentence says.
        if (Forbidden().IsMatch(text)) return null;
        // Addresses first, from the words as said ("aniwatch.com" loses its dot once cleaned): each becomes a placeholder word.
        var joined = RuleSites.JoinSpokenDots(text);
        var urls = new List<string>();
        foreach (var (index, length, url) in RuleSites.FindAddresses(joined).Reverse())
        {
            urls.Insert(0, url);
            joined = joined[..index] + " zzurl" + "abcdefghij"[0] + " " + joined[(index + length)..];
        }
        // Number the placeholders in order.
        int n = 0;
        joined = Placeholder().Replace(joined, _ => $" zzurl{(char)('a' + n++)} ");
        var s = StripLead(RuleText.Clean(joined, keepCommas: true));
        s = Cue().Replace(s, "").Trim(' ', ',');
        s = StripLead(s);

        string? trigger = null; string? acts = null; bool snap = false; bool tanglish = false;
        if (SnapDefinition().Match(s) is { Success: true } sm) { snap = true; acts = sm.Groups["a"].Value; }
        else if (SnapAfter().Match(s) is { Success: true } sa) { snap = true; acts = sa.Groups["a"].Value; }
        else if (English().Match(s) is { Success: true } em) { trigger = em.Groups["t"].Value; acts = em.Groups["a"].Value; }
        else if (Reversed().Match(s) is { Success: true } rm) { trigger = rm.Groups["t"].Value; acts = rm.Groups["a"].Value; }
        else if (Tanglish().Match(s) is { Success: true } tm) { trigger = tm.Groups["t"].Value; acts = tm.Groups["a"].Value; tanglish = true; }
        else if (Means().Match(s) is { Success: true } mm) { trigger = mm.Groups["t"].Value; acts = mm.Groups["a"].Value; }
        if (acts is null) return null;

        var actions = tanglish ? TanglishActions(acts, urls) : Actions(acts, urls);
        if (actions is null || actions.Count == 0) return null;
        var rule = new Rule { Actions = actions, TriggerKind = snap ? RuleTriggerKind.DoubleSnap : RuleTriggerKind.Phrase };
        if (!snap)
        {
            var t = RuleText.NormalizeTrigger(trigger!.Replace(",", " "));
            if (t.Contains("zzurl", StringComparison.Ordinal)) return null;
            rule.Triggers = [t];
        }
        return RuleSafety.Validate(rule, out _);
    }

    // ---- actions ----

    private static List<RuleAction>? Actions(string text, List<string> urls)
    {
        var result = new List<RuleAction>();
        string verb = "open";
        var a = text.Trim(' ', ',');
        // "say good morning" keeps all its words, up to a "then".
        foreach (var raw in Split().Split(a))
        {
            var seg = raw.Trim(' ', ',');
            seg = Filler().Replace(seg, "").Trim();
            if (seg.Length == 0) continue;
            if (SayVerb().Match(seg) is { Success: true } say) { result.Add(RuleAction.Say(say.Groups["x"].Value.Trim())); verb = "say"; continue; }
            if (DoVerb().Match(seg) is { Success: true } doo) { result.Add(RuleAction.Command(doo.Groups["x"].Value.Trim())); verb = "do"; continue; }
            if (OpenVerb().Match(seg) is { Success: true } open) { verb = "open"; seg = open.Groups["x"].Value.Trim(); }
            else if (CommandVerb().IsMatch(seg)) { result.Add(RuleAction.Command(seg)); verb = "do"; continue; }
            else if (verb == "say") { result[^1].Value += ", " + seg; continue; }
            else if (verb == "do") { result.Add(RuleAction.Command(seg)); continue; }
            if (seg.Length == 0) continue;
            if (!AddOpen(seg, urls, result)) return null;
        }
        ApplyTrailingBrowser(result);
        return result;
    }

    /// <summary>"anime time sonna aniwatch brave la open pannu", "chatgpt um claude um chrome la thora".</summary>
    private static List<RuleAction>? TanglishActions(string text, List<string> urls)
    {
        var s = TanglishVerb().Replace(text.Trim(' ', ','), "").Trim(' ', ',');
        RuleBrowser? browser = null;
        if (TanglishBrowser().Match(s) is { Success: true } b) { browser = RuleSites.FromWord(b.Groups["b"].Value); s = s.Remove(b.Index, b.Length).Trim(' ', ','); }
        var result = new List<RuleAction>();
        foreach (var part in TamilList().Split(s))
        {
            var p = part.Trim(' ', ',');
            if (p.Length == 0) continue;
            if (!AddOpen(p + (browser is { } br ? " in " + br.ToString().ToLowerInvariant() : ""), urls, result)) return null;
        }
        return result;
    }

    /// <summary>One "open" target: an address, a known site, or an app name; "in brave" / "on chrome" picks the browser.</summary>
    private static bool AddOpen(string seg, List<string> urls, List<RuleAction> result)
    {
        RuleBrowser? browser = null;
        bool site = false;
        if (InBrowser().Match(seg) is { Success: true } m)
        {
            browser = RuleSites.FromWord(m.Groups["b"].Value);
            seg = seg[..m.Index].Trim();
        }
        if (SiteWord().IsMatch(seg)) { site = true; seg = SiteWord().Replace(seg, "").Trim(); }
        seg = Article().Replace(seg, "").Trim();
        if (seg.Length == 0) return browser is not null && AddBrowserOnly(browser.Value, result);
        if (Placeholder().Match(seg) is { Success: true } ph && ph.Value.Trim() == seg)
        {
            int i = seg[^1] - 'a';
            if (i < 0 || i >= urls.Count) return false;
            result.Add(RuleAction.Url(urls[i], browser ?? RuleBrowser.Default));
            return true;
        }
        if (seg.Contains("zzurl", StringComparison.Ordinal)) return false;
        if (RuleSites.Lookup(seg) is { } known && (browser is not null || site || !RuleSites.PrefersApp(seg)))
        {
            result.Add(RuleAction.Url(known, browser ?? RuleBrowser.Default));
            return true;
        }
        if ((browser is not null || site) && Regex.IsMatch(seg, "^[a-z0-9]+( [a-z0-9]+)?$"))
        {
            // An unknown single site name with a browser: its .com (read back before saving, so the user can say no).
            result.Add(RuleAction.Url($"https://{seg.Replace(" ", "")}.com/", browser ?? RuleBrowser.Default));
            return true;
        }
        // "chatgpt claude": two known sites said without "and".
        if (SplitKnown(seg) is { Count: > 1 } sites)
        {
            foreach (var site1 in sites) result.Add(RuleAction.Url(site1, browser ?? RuleBrowser.Default));
            return true;
        }
        if (browser is not null) return false;
        if (!RuleSafety.IsSafeAppName(seg) || seg.Split(' ').Length > 5) return false;
        result.Add(RuleAction.App(seg));
        return true;
    }

    /// <summary>Words that are wholly a run of known site names, longest names first; null otherwise.</summary>
    private static List<string>? SplitKnown(string seg)
    {
        var words = seg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = new List<string>();
        int i = 0;
        while (i < words.Length)
        {
            int take = 0;
            for (int len = Math.Min(3, words.Length - i); len >= 1; len--)
                if (RuleSites.Lookup(string.Join(' ', words, i, len)) is { } url) { found.Add(url); take = len; break; }
            if (take == 0) return null;
            i += take;
        }
        return found;
    }

    /// <summary>"open chatgpt, claude and gemini in brave": a browser said once at the end applies to every address before it.</summary>
    private static void ApplyTrailingBrowser(List<RuleAction> actions)
    {
        var last = actions.LastOrDefault(a => a.Kind == RuleActionKind.OpenUrl && a.Browser != RuleBrowser.Default);
        if (last is null) return;
        int end = actions.IndexOf(last);
        for (int i = end - 1; i >= 0 && actions[i].Kind == RuleActionKind.OpenUrl && actions[i].Browser == RuleBrowser.Default; i--) actions[i].Browser = last.Browser;
    }

    private static bool AddBrowserOnly(RuleBrowser browser, List<RuleAction> result)
    {
        result.Add(RuleAction.App(browser switch { RuleBrowser.Edge => "microsoft edge", RuleBrowser.Default => "chrome", _ => browser.ToString().ToLowerInvariant() }));
        return true;
    }

    private static string StripLead(string s) => LeadIn().Replace(s, "").Trim(' ', ',');

    // ---- patterns (all on cleaned, lowercase text) ----

    private const string Say = @"(?:say|said|says|tell\s+you|speak|type|shout|go)";
    private const string When = @"(?:whenever|when\s*ever|when|if|every\s*time|each\s+time|any\s*time|once)";
    private const string ActStart = @"(?:open|opens|launch|start|load|visit|browse|navigate|go\s+to|goto|take\s+me|pull\s+up|bring\s+up|show|fire\s+up|run|do|execute|play|pause|resume|mute|unmute|volume|next|previous|skip|search|minimi[sz]e|maximi[sz]e|close|say|tell\s+me|speak|turn|lock|you|it\s+(?:should|will|must|can)|then|please|just|i\s+want|zzurl)";

    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay|yo)\s+)?(?:(?:moon\s*leap|moon)\s+)?(?:(?:please|pls|kindly)\s+)?(?:(?:can|could|would|will)\s+you\s+)?(?:please\s+)?", RegexOptions.CultureInvariant)]
    private static partial Regex LeadIn();

    [GeneratedRegex(@"^(?:(?:i\s+want\s+(?:to\s+)?|lets\s+|i\s+wanna\s+)?(?:create|make|add|set\s*up|set|save|new|define|remember)\s+(?:a\s+|an\s+|one\s+|me\s+a\s+)?(?:new\s+)?(?:rule|custom\s+command|shortcut|command|routine)(?:\s+(?:that|so\s+that|where|for\s+me|like\s+this|like))?\s*[,:]?\s*|^(?:new\s+)?rule\s*[,:]?\s+|^from\s+now\s+on\s*,?\s*|^remember\s+(?:that\s+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex Cue();

    [GeneratedRegex(@"\b" + When + @"\s+(?:i|we)\s+" + Say + @"\b", RegexOptions.CultureInvariant)]
    private static partial Regex WhenISay();

    [GeneratedRegex(@"\b" + When + @"\s+(?:i|we)\s+(?:snap|double\s+snap|clap)", RegexOptions.CultureInvariant)]
    private static partial Regex SnapCue();

    [GeneratedRegex(@"\b(?:sonna|sonnaa|sonnal|sonnaal|sonna\s+podhu|sollumbothu|sollum\s+pothu|sollum\s+bodhu|sollumpodhu|sollum\s+podhu|nu\s+sonna|bolun\s+to|bolu\s+toh?|bolunga\s+to)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TanglishCue();

    [GeneratedRegex(@"^" + When + @"\s+(?:i|we)\s+(?:snap(?:\s+my\s+fingers?)?(?:\s+(?:twice|two\s+times|2\s+times|double))?|double\s+snap|snap\s+snap)\s*,?\s*(?:then\s+)?(?<a>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SnapDefinition();

    [GeneratedRegex(@"^(?<a>.+?)\s*,?\s+" + When + @"\s+(?:i|we)\s+(?:snap|double\s+snap)(?:\s+my\s+fingers?)?(?:\s+(?:twice|two\s+times|2\s+times))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SnapAfter();

    [GeneratedRegex(@"^(?:.*?\b)?" + When + @"\s+(?:i|we)\s+" + Say + @"\s+(?:the\s+(?:words?|phrase)\s+)?(?<t>.+?)\s*,?\s+(?<a>" + ActStart + @"\b.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex English();

    [GeneratedRegex(@"^(?<a>(?:open|launch|start|load|visit|say|play|do|run)\b.+?)\s*,?\s+" + When + @"\s+(?:i|we)\s+" + Say + @"\s+(?<t>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Reversed();

    [GeneratedRegex(@"^(?:naan\s+|na\s+|main\s+)?(?<t>.+?)\s+(?:nu\s+)?(?:sonna|sonnaa|sonnal|sonnaal|sonna\s+podhu|sollumbothu|sollum\s+pothu|sollum\s+bodhu|sollumpodhu|sollum\s+podhu|bolun\s+to|bolu\s+toh?|bolunga\s+to)\s*,?\s+(?<a>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Tanglish();

    [GeneratedRegex(@"^(?<t>.+?)\s+(?:means|should|will|=)\s+(?<a>(?:open|launch|start|load|say|play)\b.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Means();

    [GeneratedRegex(@"\s*(?:,\s*and\s+then|,\s*then|\band\s+then\b|\bthen\b|,\s*and\b|,|;|\band\b|\balso\b|\bplus\b)\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Split();

    [GeneratedRegex(@"(?:\b(?!https?:)[a-z][a-z0-9+.-]{1,30}:(?!\s)|\\|\b[a-z]:/|\.(?:exe|bat|cmd|ps1|vbs|js|lnk|msi|scr|reg|hta)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"^(?:(?:you|it)\s+(?:should\s+|will\s+|must\s+|can\s+|need\s+to\s+|have\s+to\s+)?|(?:should|will|must|can|need\s+to|have\s+to)\s+|please\s+|just\s+|go\s+ahead\s+and\s+|i\s+want\s+you\s+to\s+|automatically\s+|also\s+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Filler();

    [GeneratedRegex(@"^(?:say|tell\s+me|speak|reply|respond\s+with)\s+(?<x>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SayVerb();

    [GeneratedRegex(@"^(?:do|run|execute)\s+(?:the\s+)?(?:command\s+)?(?<x>(?!zzurl).{2,})$", RegexOptions.CultureInvariant)]
    private static partial Regex DoVerb();

    [GeneratedRegex(@"^(?:open(?:s)?(?:\s+up)?|launch|start(?:\s+up)?|load|visit|browse(?:\s+to)?|navigate\s+to|go\s+to|goto|take\s+me\s+to|pull\s+up|bring\s+up|show(?:\s+me)?|fire\s+up)\b\s*(?<x>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex OpenVerb();

    [GeneratedRegex(@"^(?:play|pause|resume|mute|unmute|volume|next|previous|skip|search|minimi[sz]e|maximi[sz]e|close|turn|lock|go\s+to\s+desktop|show\s+desktop)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CommandVerb();

    [GeneratedRegex(@"\s+(?:in|on|using|with|via|through)\s+(?:a\s+new\s+tab\s+(?:of|in|on)\s+|the\s+)?" + RuleSites.BrowserPattern + @"(?:\s+browser)?(?:\s+(?:in\s+)?(?:a\s+)?new\s+tab)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex InBrowser();

    [GeneratedRegex(@"(?:\s+in\s+(?:a\s+)?new\s+tab|\s+(?:website|web\s+site|site|page|webpage|dot\s+com))+\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SiteWord();

    [GeneratedRegex(@"^(?:the|a|an|my)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Article();

    [GeneratedRegex(@"\s*zzurl[a-j]\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s*\b(?:open|thora|thiranthu|thira|thirakku|start|launch|podu|poodu)?\s*(?:pannu|panu|pannunga|pannidu|panniru|pannu\s+da|da|kar\s+do|karo|kardo)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TanglishVerb();

    [GeneratedRegex(@"\b" + RuleSites.BrowserPattern + @"(?:\s+browser)?\s*(?:la|le|il|lla|ile|mein|me)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TanglishBrowser();

    [GeneratedRegex(@"\s*(?:\bum\b|\bmm\b|\band\b|,|\baur\b)\s*", RegexOptions.CultureInvariant)]
    private static partial Regex TamilList();

    // ---- managing rules ----

    [GeneratedRegex(@"^(?:what|which)\s+(?:are\s+)?(?:all\s+)?(?:the\s+)?(?:my\s+)?rules(?:\s+(?:do\s+i\s+have|have\s+i\s+(?:got|made|set)|are\s+there|did\s+i\s+make|i\s+have))?$|^(?:list|show|read|tell\s+me)\s+(?:me\s+)?(?:all\s+)?(?:of\s+)?(?:my|the|all)?\s*(?:rules|saved\s+rules)(?:\s+(?:please|i\s+have))?$|^(?:my\s+rules|rules\s+list|enna\s+rules\s+irukku|en\s+rules)$", RegexOptions.CultureInvariant)]
    private static partial Regex ListRules();

    [GeneratedRegex(@"^(?:delete|remove|clear|erase|forget|wipe)\s+(?:all|every|each)\s+(?:of\s+)?(?:my\s+|the\s+)?rules?$", RegexOptions.CultureInvariant)]
    private static partial Regex DeleteAll();

    [GeneratedRegex(@"^(?:delete|remove|forget|drop|erase|get\s+rid\s+of|cancel)\s+(?:the\s+|my\s+|that\s+)?(?:(?:rule|shortcut)\s+(?:for\s+|called\s+|named\s+|about\s+)?(?<n>.+?)|(?<n>.+?)\s+(?:rule|shortcut))$", RegexOptions.CultureInvariant)]
    private static partial Regex DeleteRule();

    [GeneratedRegex(@"^(?<v>disable|enable|turn\s+off|turn\s+on|switch\s+off|switch\s+on|pause|resume|stop)\s+(?:the\s+|my\s+)?(?:(?:rule|shortcut)\s+(?:for\s+|called\s+|named\s+)?(?<n>.+?)|(?<n>.+?)\s+(?:rule|shortcut))$", RegexOptions.CultureInvariant)]
    private static partial Regex ToggleRule();

    [GeneratedRegex(@"^(?:disable|turn\s+off|switch\s+off|pause|stop)$", RegexOptions.CultureInvariant)]
    private static partial Regex Off();

    // ---- brain fallback ----

    private const string BrainPrompt =
        "You turn a sentence that sets up a voice rule into ONE line, or the single word NONE. Format:\n"
        + "RULE | <trigger phrase, or SNAP for two finger snaps> | <action>; <action>\n"
        + "Actions: url <https address> [in chrome|edge|brave|firefox]  |  app <app name>  |  say <words>  |  do <short command>\n"
        + "Use the trigger words exactly as the user said them. Never invent sites, apps or words that are not in the sentence. "
        + "Example: \"whenever i say anime time open aniwatch.com in brave\" -> RULE | anime time | url https://aniwatch.com in brave";

    public static Brain.BrainRequest BuildBrainRequest(string sentence)
    {
        var s = string.Join(' ', sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (s.Length > 400) s = s[..400];
        return new Brain.BrainRequest([new Brain.BrainMessage("system", BrainPrompt), new Brain.BrainMessage("user", "Sentence: " + s)], MaxTokens: 80, Temperature: 0, Stop: ["\n"]);
    }

    /// <summary>The brain's one line as a checked rule, or null (fail closed): the trigger must be words from the sentence, every
    /// address a known site or one named in the sentence, nothing destructive.</summary>
    public static Rule? ParseBrainReply(string? reply, string sentence)
    {
        if (string.IsNullOrWhiteSpace(reply)) return null;
        var line = reply.Trim().Trim('`', '*', '"').Split('\n')[0].Trim();
        if (line.Length > 400 || line.Any(char.IsControl)) return null;
        var parts = line.Split('|');
        if (parts.Length != 3 || !parts[0].Trim().Equals("RULE", StringComparison.OrdinalIgnoreCase)) return null;
        var saidWords = RuleText.Clean(RuleSites.JoinSpokenDots(sentence)).Split(' ').ToHashSet(StringComparer.Ordinal);
        var squashedSaid = RuleText.Clean(sentence).Replace(" ", "");
        var rule = new Rule();
        var trig = parts[1].Trim();
        if (trig.Equals("SNAP", StringComparison.OrdinalIgnoreCase))
        {
            if (!sentence.Contains("snap", StringComparison.OrdinalIgnoreCase)) return null;
            rule.TriggerKind = RuleTriggerKind.DoubleSnap;
        }
        else
        {
            var t = RuleText.NormalizeTrigger(trig);
            if (t.Length == 0 || !t.Split(' ').All(saidWords.Contains)) return null;
            rule.Triggers = [t];
        }
        foreach (var raw in parts[2].Split(';'))
        {
            var a = raw.Trim();
            if (a.Length == 0) continue;
            var sp = a.IndexOf(' ');
            if (sp < 0) return null;
            var kind = a[..sp].ToLowerInvariant();
            var value = a[(sp + 1)..].Trim();
            switch (kind)
            {
                case "url":
                    var browser = RuleBrowser.Default;
                    if (BrainBrowser().Match(value) is { Success: true } bm) { browser = RuleSites.FromWord(bm.Groups["b"].Value); value = value[..bm.Index].Trim(); }
                    if (RuleSafety.SafeUrl(value) is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
                    var label = u.Host.Split('.') is { Length: >= 2 } labels ? labels[^2] : u.Host;
                    if (!RuleSites.IsKnownHost(u.Host) && !squashedSaid.Contains(label, StringComparison.Ordinal)) return null;
                    rule.Actions.Add(RuleAction.Url(url, browser));
                    break;
                case "app": rule.Actions.Add(RuleAction.App(value)); break;
                case "say": rule.Actions.Add(RuleAction.Say(value)); break;
                case "do":
                    if (Destructive().IsMatch(value)) return null;
                    rule.Actions.Add(RuleAction.Command(value));
                    break;
                default: return null;
            }
        }
        return RuleSafety.Validate(rule, out _);
    }

    [GeneratedRegex(@"\s+in\s+(?<b>chrome|edge|brave|firefox)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BrainBrowser();

    [GeneratedRegex(@"\b(?:force|kill|terminate|end\s+task|delete|remove|erase|wipe|shut\s*down|power\s*off|restart|reboot|format|uninstall|type|send|message|call|pay|buy)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Destructive();
}
