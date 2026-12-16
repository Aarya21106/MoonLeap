using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>Virtual desktops and "show desktop".</summary>
public static partial class IntentParser
{
    // The number can be misheard ("desktop to", "desktop for"), so it is only read after the word "desktop".
    // "district" and "disturb" are what the recogniser heard for "desktop" in real recordings; "desk" alone is a common clipping.
    // Bare "desk" only counts next to a number or ordinal; "workspace" and "space" only next to new/another/next/previous/other/last.
    private const string DeskFull = @"(?:virtual\s+)?(?:desk\s?tops?|district|disturb|dis\s?top)";
    private const string Desk = @"(?:" + DeskFull + @"|desk)";
    private const string Any = @"(?:" + DeskFull + @"|work\s?spaces?|spaces?)";
    private const string Num = @"(?<n>\d{1,2}|one|won|two|to|too|three|four|for|fore|five|six|seven|eight|nine|ten)";
    // "sec" for "second" and "fast"/"fist" for "first" are heard only in front of the word desktop.
    private const string Ord = @"(?<ord>first|fist|fast|1st|second|sec|2nd|third|3rd|fourth|4th|fifth|5th|last)";
    // "D2", "D 2", "dee two": the spoken shorthand for "desktop 2". Digits or small number words only; "d to" would be too loose.
    private const string DShort = @"(?:d|dee)\s?(?<n>[1-9]|one|two|three|four|five|six)";
    private const string Fresh = @"(?:new|fresh|blank)";
    private const string Place =
        @"(?:(?<new>(?:(?:an?|another)\s+)?" + Fresh + @"\s+" + Any + @"|another\s+" + Any + @")"
        + @"|(?:the\s+)?(?<rel>next|previous|other|last)\s+" + Any
        + @"|(?:the\s+)?" + Ord + @"\s+" + Desk
        + @"|" + Desk + @"\s+(?:number\s+)?" + Num
        + @"|" + DShort + ")";
    private const string GoVerb = @"(?:(?:switch|go|jump|change|move|come|flip|head)(?:\s+(?:over|back))?\s+to|take me to|bring me to|back to|show(?: me)?|open)";
    private const string Prep = @"(?:to|on|onto|in|into)";

    [GeneratedRegex(@"^(?:close|remove|delete|get rid of|drop)\s+(?:(?:the\s+)?(?<cur>this|current)\s+" + Desk + @"|(?:the\s+)?" + Ord + @"\s+" + Desk + @"|" + Desk + @"\s+(?:number\s+)?" + Num + @"|" + DShort + ")$", Opt)]
    private static partial Regex CloseDesktop();

    // "create a new desktop", "add desktop", "another desktop", "give me a fresh desktop", "new workspace". Open/start/another/give-me need "a", "another" or "new" so "open desktop" is not one.
    [GeneratedRegex(@"^(?:(?:create|make|add)\s+(?:(?:an?|another|one more)\s+)?(?:" + Fresh + @"\s+)?" + DeskFull
        + @"|(?:(?:create|make|add|open|start|give me|get me|i (?:want|need)|can i have|i['’]?d like)\s+)?(?:(?:an?|another|one more)\s+(?:" + Fresh + @"\s+)?|" + Fresh + @"\s+)" + Any
        + @")(?:\s+(?:number\s+)?\d{1,2})?$", Opt)]
    private static partial Regex NewDesktop();

    // "next desktop", "the second desktop", "desktop 2", "go back to the first desktop", "other desktop", "desktop left", "go to the last one"
    [GeneratedRegex(@"^(?:" + GoVerb + @"\s+)?(?:(?:the\s+)?(?<rel>next|previous|prev|other)\s+" + Any
        + @"|(?:the\s+)?" + Ord + @"\s+" + Desk
        + @"|" + Desk + @"\s+(?:number\s+)?" + Num
        + @"|" + Desk + @"\s+(?<lr>left|right)"
        + @"|(?:the\s+)?(?<lr2>left|right)\s+" + Desk
        + @"|" + DShort + ")$", Opt)]
    private static partial Regex GoDesktop();

    // "go to the second one", "take me to the last one": the ordinal alone needs an explicit go verb.
    [GeneratedRegex(@"^(?:(?:go|switch|jump)(?:\s+over)?\s+to|take me to|bring me to)\s+(?:the\s+)?" + Ord + @"\s+one$", Opt)]
    private static partial Regex GoOrdinalOne();

    // "switch desktop", "flip desktops": the other one.
    [GeneratedRegex(@"^(?:switch|flip|toggle)\s+(?:the\s+)?" + Any + "$", Opt)]
    private static partial Regex FlipDesktop();

    [GeneratedRegex(@"^(?<v>move|send|put|take|throw|stick|drop|shift|slide)\s+(?<a>.+?)(?:\s+over)?\s+" + Prep + @"\s+" + Place + "$", Opt)]
    private static partial Regex MoveToDesktop();

    // "Chrome to desktop 2", "this to desktop 2", "Notepad on desktop 2": no verb.
    [GeneratedRegex(@"^(?<a>.+?)\s+(?<p>" + Prep + @")\s+" + Place + "$", Opt)]
    private static partial Regex BareToDesktop();

    // "open/launch/start/run/fire up Notepad on desktop 2", "i want Notepad on a new desktop", "can i have Notepad on desktop 2"
    [GeneratedRegex(@"^(?:(?:open|launch|start|run|fire up|bring up)|i (?:want|need)|can i have|could i have|give me|get me|i['’]?d like)\s+(?<a>.+?)\s+(?:on|in|onto|into)\s+" + Place + "$", Opt)]
    private static partial Regex OpenOnDesktop();

    // "show desktop", "go to the desktop", "minimize everything", "hide all the windows", "clear the screen". Matched on normalised text.
    [GeneratedRegex(@"^(?:(?:show|go to|take me to|get to|switch to)(?: me)?(?: the)? desk ?top|minimi[sz]e (?:all|everything)(?: (?:the )?windows)?|hide (?:everything|all(?: (?:of )?the)?(?: windows)?)|clear (?:the )?screen|get everything out of the way)$")]
    private static partial Regex ShowDesktop();

    private static bool IsShowDesktop(string transcript) => ShowDesktop().IsMatch(TextNormalizer.Normalize(transcript));

    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = 1, ["won"] = 1, ["two"] = 2, ["to"] = 2, ["too"] = 2, ["three"] = 3, ["four"] = 4, ["for"] = 4, ["fore"] = 4,
        ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
        ["first"] = 1, ["fist"] = 1, ["fast"] = 1, ["1st"] = 1, ["second"] = 2, ["sec"] = 2, ["2nd"] = 2,
        ["third"] = 3, ["3rd"] = 3, ["fourth"] = 4, ["4th"] = 4, ["fifth"] = 5, ["5th"] = 5,
    };

    private static DesktopTarget? WhereOf(Match m)
    {
        if (m.Groups["new"].Success) return new(DesktopWhere.New);
        if (m.Groups["rel"].Success)
            return m.Groups["rel"].Value.ToLowerInvariant() switch
            {
                "next" => new(DesktopWhere.Next),
                "other" => new(DesktopWhere.Other),
                "last" => new(DesktopWhere.Last),
                _ => new(DesktopWhere.Previous),
            };
        if (m.Groups["lr"].Success) return new(m.Groups["lr"].Value.Equals("right", StringComparison.OrdinalIgnoreCase) ? DesktopWhere.Next : DesktopWhere.Previous);
        if (m.Groups["lr2"].Success) return new(m.Groups["lr2"].Value.Equals("right", StringComparison.OrdinalIgnoreCase) ? DesktopWhere.Next : DesktopWhere.Previous);
        if (m.Groups["ord"].Success)
            return m.Groups["ord"].Value.Equals("last", StringComparison.OrdinalIgnoreCase) ? new(DesktopWhere.Last) : new(DesktopWhere.Number, NumberWords[m.Groups["ord"].Value]);
        var n = m.Groups["n"].Value;
        int number = int.TryParse(n, out var digits) ? digits : NumberWords.GetValueOrDefault(n);
        return number >= 1 ? new DesktopTarget(DesktopWhere.Number, number) : null;
    }

    // Words that start another command, so "go to desktop" or "move chrome to desktop" is never read as an app called "go" or "move chrome".
    private static readonly HashSet<string> NotAnAppFirstWord = new(StringComparer.OrdinalIgnoreCase)
    {
        "move", "send", "put", "take", "throw", "stick", "drop", "shift", "slide", "open", "launch", "start", "run", "fire", "bring", "go", "switch", "jump",
        "change", "come", "back", "show", "close", "quit", "new", "create", "add", "give", "get", "i", "can", "could", "flip", "head", "toggle", "make", "remove", "delete",
    };

    private static DesktopIntent? ParseDesktop(string raw)
    {
        if (Match(CloseDesktop(), raw) is { } cd)
        {
            if (cd.Groups["cur"].Success) return new(DesktopAction.Close, new(DesktopWhere.Current));
            return WhereOf(cd) is { } closing ? new(DesktopAction.Close, closing) : null;
        }
        if (Match(NewDesktop(), raw) is not null) return new(DesktopAction.Go, new(DesktopWhere.New));
        if (Match(GoDesktop(), raw) is { } g) return WhereOf(g) is { } gt ? new(DesktopAction.Go, gt) : null;
        if (Match(GoOrdinalOne(), raw) is { } one) return WhereOf(one) is { } ot1 ? new(DesktopAction.Go, ot1) : null;
        if (Match(FlipDesktop(), raw) is not null) return new(DesktopAction.Go, new(DesktopWhere.Other));

        if (Match(MoveToDesktop(), raw) is { } mv && WhereOf(mv) is { } mt)
        {
            var app = AppName(mv);
            // "put Notepad on desktop 2" is said whether or not Notepad is open, so it opens the app (or moves it if it is already open).
            bool put = mv.Groups["v"].Value.Equals("put", StringComparison.OrdinalIgnoreCase);
            return put && app is not null ? new(DesktopAction.Open, mt, app) : new(DesktopAction.Move, mt, app);
        }
        if (Match(OpenOnDesktop(), raw) is { } op && WhereOf(op) is { } ot)
        {
            var app = AppName(op);
            return app is null ? new(DesktopAction.Move, ot) : new(DesktopAction.Open, ot, app);
        }
        if (Match(BareToDesktop(), raw) is { } bare && WhereOf(bare) is { } bt)
        {
            var first = Name(bare, "a").Split(' ', 2)[0];
            if (NotAnAppFirstWord.Contains(first)) return null;
            var app = AppName(bare);
            // "to" moves a window; "on" and "in" name where an app should be ("Notepad on desktop 2").
            bool toward = bare.Groups["p"].Value.Equals("to", StringComparison.OrdinalIgnoreCase);
            return app is null || toward ? new(DesktopAction.Move, bt, app) : new(DesktopAction.Open, bt, app);
        }
        return null;
    }

    /// <summary>"this", "it", "this window": the window in front rather than an app to look up.</summary>
    private static string? AppName(Match m) => CommandParser.IsForegroundReference(Name(m, "a")) ? null : CommandParser.CleanName(Name(m, "a"));
}
