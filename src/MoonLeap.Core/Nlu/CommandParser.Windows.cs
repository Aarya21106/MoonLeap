using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// How people really ask for a window size: "make it bigger", "Chrome to the taskbar", "bring Chrome back", "exit full screen".
/// Everything here is anchored to the whole utterance. Phrases that need to know the window's current state (a bare "show Chrome",
/// or "zoom") are left alone on purpose, because guessing wrong undoes what the user wanted.
/// </summary>
public static partial class CommandParser
{
    private const string FullWord = @"(?:full|for|fluid) ?screen(?: mode)?";
    private const string Max = @"(?<mx>maximi[sz]e|max|bigger|big|larger|large|enlarge|maximi[sz]ed(?: mode)?)";
    private const string Min = @"(?<mn>minimi[sz]e|min|hide|minimi[sz]ed(?: mode)?)";
    private const string Small = @"(?<sm>smaller|small)";
    // Said after a bare name ("Chrome restore"); "make it a window" and "make it normal" also need a leading "make".
    private const string BackEnd = @"restore|un ?maximi[sz]e|un ?minimi[sz]e|unhide|restore down|windowed(?: mode)?|normal size";
    private const string Back = @"(?<rs>" + BackEnd + @"|normal|(?:a )?window)";
    private const string BackAfterName = @"(?<rs>" + BackEnd + ")";
    private const string Full = @"(?<fs>" + FullWord + ")";

    // "maximize/enlarge/expand/max/min/park/background/shrink/unhide/restore down/unmaximize Chrome"
    [GeneratedRegex(@"^(?:(?<mx>enlarge|expand|max)|(?<mn>min|park|background)|(?<sm>shrink)|(?<rs>restore down|un ?maximi[sz]e|un ?minimi[sz]e|unhide))\s+(?<t>.+)$")] private static partial Regex LeadVerb();

    // "make Chrome bigger", "make it smaller", "make this a window", "make it normal", "make Chrome full screen mode"
    [GeneratedRegex(@"^make\s+(?<t>.+?)\s+(?:a (?:bit|little) )?(?:" + Max + "|" + Small + "|" + Back + "|" + Full + "|" + Min + ")$")] private static partial Regex MakeIt();

    // "put Chrome in a window", "put Chrome in full screen mode"
    [GeneratedRegex(@"^put\s+(?<t>.+?)\s+(?:in|into|to)\s+(?:" + Full + "|" + Back + @")$")] private static partial Regex PutIn();

    // "send Chrome to the taskbar", "put it on the taskbar", "Chrome to the taskbar"
    [GeneratedRegex(@"^(?:(?:put|send|move|take|drop)\s+)?(?<t>.+?)\s+(?:to|on|onto|in)\s+the\s+task ?bar$")] private static partial Regex ToTaskbar();

    // "get this out of the way", "put Chrome away", "tuck it away", "move it aside", "drop it down"
    [GeneratedRegex(@"^(?:(?:get|move|put|push|tuck|send)\s+(?<t>.+?)\s+(?:aside|away|out of (?:the )?way)|drop\s+(?<t>.+?)\s+down)$")] private static partial Regex OutOfTheWay();

    // "bring Chrome back", "get it back", "put it back", "pop it back up", "bring back Chrome", "show Spotify again"
    [GeneratedRegex(@"^(?:(?:bring|get|put|pop)\s+(?<t>.+?)\s+back(?: up)?|bring back\s+(?<t>.+)|show\s+(?<t>.+?)\s+again)$")] private static partial Regex BringBack();

    // "Chrome maximize", "Spotify bigger", "Chrome hide", "Chrome full screen mode", "Chrome restore", "Chrome windowed mode"
    [GeneratedRegex(@"^(?<t>.+?)\s+(?:" + Max + "|" + Min + "|" + Small + "|" + BackAfterName + "|" + Full + ")$")] private static partial Regex TargetThenState();

    // "Chrome back": only for a plain name, never "go back" or "call mom back".
    [GeneratedRegex(@"^(?<t>.+?)\s+back$")] private static partial Regex TargetBack();

    // Whole utterances that act on the window in front.
    [GeneratedRegex(@"^(?:(?<mx>bigger|larger|fill (?:up )?the screen|take (?:up )?the whole screen|cover the screen|maximi[sz]ed mode)|(?<sm>smaller)"
        + @"|(?<fs>(?:(?:go|switch)(?: in| into| to)? )?" + FullWord + @")"
        + @"|(?<rs>restore down|un ?maximi[sz]e|(?:exit|leave|quit|get out of|come out of) " + FullWord + @"|windowed(?: mode)?|normal size|make it normal))$")]
    private static partial Regex WindowInFront();

    // Words that begin some other command or ordinary reply: "go back", "call mom back", "text julian bigger".
    private static readonly HashSet<string> NotATargetStart = new()
    {
        "go", "come", "get", "bring", "step", "turn", "call", "ring", "dial", "phone", "video", "reply", "write", "play", "give", "be", "we", "you", "he", "she", "they", "so", "and", "then", "oh",
    };

    // Targets that mean something else: "make the text bigger" is a Windows setting, "minimize everything" is show desktop.
    private static readonly HashSet<string> NotAWindow = new()
    {
        "all", "everything", "anything", "something", "stuff", "text", "font", "fonts", "pointer", "icons", "icon", "size", "me", "us", "you", "them", "him", "her",
        "volume", "brightness", "zoom", "page", "image", "images", "picture", "screen", "letters",
    };

    private static CommandVerb? VerbOf(Match m) =>
        m.Groups["fs"].Success ? CommandVerb.FullScreen
        : m.Groups["mx"].Success ? CommandVerb.Maximize
        : m.Groups["mn"].Success ? CommandVerb.Minimize
        : m.Groups["sm"].Success ? CommandVerb.Shrink
        : m.Groups["rs"].Success ? CommandVerb.Restore
        : null;

    private static ParsedCommand? WindowCommand(Match m, bool startsWithTarget)
    {
        if (VerbOf(m) is not { } verb) return null;
        var said = m.Groups["t"].Value.Trim();
        var target = AppSuffix().Replace(Determiners().Replace(said, ""), "").Trim();
        if (target.Length == 0 || target.Split(' ').Length > MaxTargetWords) return null;
        var first = target.Split(' ')[0];
        if (NotAWindow.Contains(first) || NotAWindow.Contains(target)) return null;
        // "make the cursor bigger" is the pointer size; "make cursor big" is the Cursor app.
        if (first == "cursor" && said.StartsWith("the ", StringComparison.Ordinal)) return null;
        // When the target comes first, a leading command word means the phrase is something else ("open chrome maximize").
        if (startsWithTarget && (OtherCommandWords.Contains(first) || NotATargetStart.Contains(first) || VerbAtStart().IsMatch(target))) return null;
        return new ParsedCommand(verb, target, false);
    }

    /// <summary>Window-size phrases in their many spoken forms; the text is already normalised. Returns null for anything else.</summary>
    private static ParsedCommand? WindowPhrase(string text)
    {
        if (WindowInFront().Match(text) is { Success: true } front && VerbOf(front) is { } frontVerb)
            return new ParsedCommand(frontVerb, "this window", false);

        foreach (var (rx, startsWithTarget) in new[] { (LeadVerb(), false), (MakeIt(), false), (PutIn(), true) })
            if (rx.Match(text) is { Success: true } m && WindowCommand(m, startsWithTarget) is { } found)
                return found;

        // "to the taskbar" and "out of the way" mean minimize; "bring back" means restore. Those patterns carry no verb group of their own.
        return ImpliedVerb(text);
    }

    private static ParsedCommand? ImpliedVerb(string text)
    {
        CommandVerb? verb = null;
        Match? m = null;
        if (ToTaskbar().Match(text) is { Success: true } t) { verb = CommandVerb.Minimize; m = t; }
        else if (OutOfTheWay().Match(text) is { Success: true } o) { verb = CommandVerb.Minimize; m = o; }
        else if (BringBack().Match(text) is { Success: true } b) { verb = CommandVerb.Restore; m = b; }
        else if (TargetThenState().Match(text) is { Success: true } s && WindowCommand(s, true) is { } stated) return stated;
        else if (TargetBack().Match(text) is { Success: true } back && !VerbAtStart().IsMatch(text)) { verb = CommandVerb.Restore; m = back; }
        if (verb is null || m is null) return null;

        var target = AppSuffix().Replace(Determiners().Replace(m.Groups["t"].Value.Trim(), ""), "").Trim();
        if (target.Length == 0 || target.Split(' ').Length > MaxTargetWords) return null;
        var first = target.Split(' ')[0];
        if (NotAWindow.Contains(first) || NotAWindow.Contains(target) || OtherCommandWords.Contains(first) || NotATargetStart.Contains(first) || VerbAtStart().IsMatch(target)) return null;
        return new ParsedCommand(verb.Value, target, false);
    }
}
