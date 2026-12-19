using System.Text.RegularExpressions;

namespace MoonLeap.Core.Rules;

/// <summary>
/// The one check every rule passes, fail closed: when it is parsed, when rules.json is loaded (the file can be edited by hand), and again
/// just before it runs. Addresses must be http or https; app names are names, never paths, scripts or other schemes.
/// </summary>
public static partial class RuleSafety
{
    public const int MaxTriggers = 5;
    public const int MaxActions = 10;
    public const int MaxTriggerLength = 60;
    public const int MaxTriggerWords = 8;
    public const int MaxUrlLength = 2000;
    public const int MaxAppLength = 60;
    public const int MaxSayLength = 300;
    public const int MaxCommandLength = 200;
    public const int MaxRules = 200;

    /// <summary>Words that already mean something to every question MoonLeap asks: a rule may never be started by them.</summary>
    private static readonly HashSet<string> ReservedTriggers = new(StringComparer.Ordinal)
    {
        "yes", "no", "yeah", "yep", "nope", "ok", "okay", "cancel", "stop", "send", "send it", "sure", "hey moon", "moon", "hey", "hi",
        "what rules do i have", "list my rules", "my rules", "rules", "rule", "help", "again", "undo",
    };

    /// <summary>A copy of the rule with every field cleaned, or null if anything in it is not allowed. <paramref name="why"/> says what.</summary>
    public static Rule? Validate(Rule? rule, out string why)
    {
        why = "";
        if (rule is null) { why = "empty rule"; return null; }
        if (rule.Actions is null || rule.Actions.Count == 0) { why = "the rule does nothing"; return null; }
        if (rule.Actions.Count > MaxActions) { why = $"a rule can do at most {MaxActions} things"; return null; }

        var clean = new Rule
        {
            Id = IsId(rule.Id) ? rule.Id : Rule.NewId(),
            TriggerKind = Enum.IsDefined(rule.TriggerKind) ? rule.TriggerKind : RuleTriggerKind.Phrase,
            CreatedAt = rule.CreatedAt == default ? DateTimeOffset.UtcNow : rule.CreatedAt,
            Enabled = rule.Enabled,
        };
        if (clean.TriggerKind == RuleTriggerKind.Phrase)
        {
            var triggers = (rule.Triggers ?? []).Select(t => RuleText.NormalizeTrigger(t ?? "")).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (triggers.Count == 0) { why = "the rule has no phrase to start it"; return null; }
            if (triggers.Count > MaxTriggers) { why = $"a rule can have at most {MaxTriggers} phrases"; return null; }
            foreach (var t in triggers)
            {
                if (!IsAllowedTrigger(t, out why)) return null;
            }
            clean.Triggers = triggers;
        }

        foreach (var action in rule.Actions)
        {
            if (CleanAction(action, out why) is not { } ok) return null;
            clean.Actions.Add(ok);
        }
        return clean;
    }

    public static bool IsAllowedTrigger(string normalized, out string why)
    {
        why = "";
        if (normalized.Length < 3) { why = "the phrase is too short"; return false; }
        if (normalized.Length > MaxTriggerLength) { why = "the phrase is too long"; return false; }
        if (normalized.Split(' ').Length > MaxTriggerWords) { why = "the phrase has too many words"; return false; }
        if (ReservedTriggers.Contains(normalized)) { why = $"\"{normalized}\" already means something to MoonLeap"; return false; }
        return true;
    }

    /// <summary>A cleaned copy of one action, or null when it is not allowed.</summary>
    public static RuleAction? CleanAction(RuleAction? action, out string why)
    {
        why = "";
        if (action is null || !Enum.IsDefined(action.Kind)) { why = "unknown action"; return null; }
        var value = OneLine(action.Value);
        switch (action.Kind)
        {
            case RuleActionKind.OpenUrl:
                if (SafeUrl(value) is not { } url) { why = "only http and https web addresses can be opened"; return null; }
                return RuleAction.Url(url, Enum.IsDefined(action.Browser) ? action.Browser : RuleBrowser.Default);
            case RuleActionKind.OpenApp:
                if (!IsSafeAppName(value)) { why = "an app is opened by its name, never by a path, file or script"; return null; }
                return RuleAction.App(value);
            case RuleActionKind.Say:
                if (value.Length == 0 || value.Length > MaxSayLength) { why = "nothing to say, or too much"; return null; }
                return RuleAction.Say(value);
            case RuleActionKind.RunCommand:
                if (value.Length < 2 || value.Length > MaxCommandLength) { why = "the command is empty or too long"; return null; }
                if (Scheme().IsMatch(value) || PathLike().IsMatch(value)) { why = "a command may not hold a file path or a link"; return null; }
                return RuleAction.Command(value);
        }
        why = "unknown action";
        return null;
    }

    /// <summary>The address as an absolute http(s) URI string, or null. No user name or password in it, a real host, no control characters.</summary>
    public static string? SafeUrl(string? text)
    {
        var s = OneLine(text);
        if (s.Length == 0 || s.Length > MaxUrlLength) return null;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.UserInfo.Length > 0 || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return null;
        if (uri.Host.Length == 0 || uri.IsUnc || uri.IsFile) return null;
        var absolute = uri.AbsoluteUri;
        return absolute.Any(char.IsControl) || absolute.Contains(' ') || absolute.Contains('"') ? null : absolute;
    }

    public static bool IsSafeAppName(string name)
    {
        if (name.Length == 0 || name.Length > MaxAppLength) return false;
        if (name.Any(c => char.IsControl(c) || c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '%' or '`' or '$' or ';' or '&' or '^')) return false;
        if (name.StartsWith('.') || name.StartsWith('-') || name.Contains("..")) return false;
        return !ScriptExtension().IsMatch(name) && !Scheme().IsMatch(name);
    }

    private static bool IsId(string? id) => id is { Length: >= 4 and <= 40 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static string OneLine(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    [GeneratedRegex(@"\.(?:exe|bat|cmd|ps1|psm1|vbs|vbe|js|jse|wsf|wsh|hta|lnk|msi|msc|com|scr|reg|cpl|url|pif|jar|py|sh)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptExtension();

    /// <summary>Any "scheme:" link (file:, javascript:, ms-settings:, shell:, http:) inside a name or command.</summary>
    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{1,30}:(?://|[^\s])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    /// <summary>A Windows or UNC path, or an environment variable.</summary>
    [GeneratedRegex(@"(?:\b[a-z]:\\|\\\\|%[a-z_]+%|\.\.[\\/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathLike();
}
