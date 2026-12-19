using System.Text.RegularExpressions;
using MoonLeap.Core.Agent;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// "new tab", "scroll down", "erase it": a keyboard-sized command for the window in front, run at once by the reflex layer.
/// <see cref="Command"/> runs first, then each of <see cref="Then"/> in order ("search cats in a new tab" is Ctrl+T, type, Enter).
/// </summary>
/// <param name="Label">A few words for the notch: "Done · new tab".</param>
/// <param name="Then">Further steps after <see cref="Command"/>, or null.</param>
/// <param name="BrowserOnly">Only meaningful with a web browser in front (go to a site, search in a new tab); otherwise <see cref="Fallback"/> is used.</param>
/// <param name="NeedsTextField">Deletes text: only run when the focus is a writable text field, so "erase it" never empties a folder in File Explorer.</param>
public sealed record InstantIntent(AgentCommand Command, string Label, IReadOnlyList<AgentCommand>? Then = null, bool BrowserOnly = false, bool NeedsTextField = false) : Intent
{
    /// <summary>What the same words mean without instant commands (switched off in Settings, or no browser in front for a browser-only one).</summary>
    public Intent? Fallback { get; init; }

    /// <summary>Every step in order.</summary>
    public IReadOnlyList<AgentCommand> Steps => Then is { Count: > 0 } rest ? [Command, .. rest] : [Command];
}

/// <summary>"again", "one more", "a little more": the last instant command once more (a scroll a little less far for "a little more").</summary>
public sealed record RepeatIntent(bool ALittle = false) : Intent;

/// <summary>
/// The phrases for <see cref="InstantIntent"/> and <see cref="RepeatIntent"/>. Every pattern matches the whole utterance (after
/// politeness and a Tanglish "pannu" are taken off), so statements ("the page is down"), questions about later ("i want a new tab
/// later?") and negations ("don't scroll") never match. Pure: nothing here looks at the screen.
/// </summary>
public static partial class InstantCommands
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Notches of the mouse wheel for "scroll down", "a little" and "a lot".</summary>
    public const int ScrollNormal = 5, ScrollLittle = 2, ScrollLot = 15;
    /// <summary>A pause after a shortcut that moves the focus (Ctrl+T, Ctrl+L, Ctrl+F) before typing.</summary>
    public const int FocusPauseMs = 150;
    public const int MaxQueryLength = 200;

    private const string The = @"(?:(?:the|this|that|my|current|this\s+current)\s+)?";
    private const string Open = @"(?:open|create|make|add|start|get|give\s+me|bring\s+up|pull\s+up|launch)";
    private const string Tabs = @"(?:tab|tabs)";

    // ---- normalising ----

    [GeneratedRegex(@"^(?:(?:um+|uh+|er+m?|hmm+|ah+|so|okay|ok|hey|hi|yo|alright|right)\b[,.]?\s*)+", Opt)] private static partial Regex Lead();
    [GeneratedRegex(@"^(?:(?:moon\s?leap|moon)[,\s]+)?(?:(?:please|pls|plz|kindly|just|quickly|now)[,\s]+)*(?:(?:can|could|would|will)\s+you\s+(?:please\s+)?)?(?:(?:i\s+(?:want|need|would\s+like|wanna|['’]d\s+like)\s+you\s+to|go\s+ahead\s+and|let['’]?s|just)\s+)?(?:(?:please|pls|plz|kindly|just|quickly)[,\s]+)*", Opt)]
    private static partial Regex Politeness();
    [GeneratedRegex(@"(?:[\s,]+(?:please|pls|plz|for\s+me|now|right\s+now|quickly|thanks|thank\s+you|da|pa|ma|bro))+$", Opt)] private static partial Regex Trail();
    // Tanglish: "new tab open pannu", "scroll pannunga", "page down panni vidu", "tab ah close pannu", "save pannu da".
    [GeneratedRegex(@"\s+(?:pannu|pannunga|pannuga|pannungo|panu|pannidu|panniru|pannuda|pannikko|pannu\s+da|pannu\s+pa|panni\s+vidu|pannoo|panoo|pano|panna|panunga|pan\s+unga|podu|podunga|pannu\s+venum|panna\s+venum|venum|pane|pan\s+you)$", Opt)]
    private static partial Regex TanglishDo();
    [GeneratedRegex(@"\b(?:ah|aa|a|ha|la|le|ku|kku)\b\s+(?=(?:open|close|scroll|search|save|refresh|reload|undo|redo|copy|paste|cut|erase|clear|delete|zoom|select)\b)", Opt)] private static partial Regex TanglishCase();
    [GeneratedRegex(@"\b(?:don['’]?t|do\s+not|dont|never|not|no|stop|cancel|without|instead|later|tomorrow|yesterday|was|were|is|are|did|didn['’]?t|has|have|had|why|how|what|when|where|who|which|should|if)\b", Opt)]
    private static partial Regex NotACommand();
    [GeneratedRegex(@"\s+dot\s+", Opt)] private static partial Regex SpokenDot();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>The words to match: lower case, no lead-in, politeness, trailing "please" or Tanglish "pannu", no end punctuation.</summary>
    /// <param name="keepCase">Keep the casing (for the words that get typed: a site's path or a search).</param>
    internal static string Normalize(string transcript, bool keepCase = false)
    {
        var s = transcript.Trim().Replace('’', '\'');
        s = s.Trim('"', '“', '”', ' ').TrimEnd('.', '!', '?', ',', ';', ':', ' ').TrimStart('.', ',', ' ');
        s = Spaces().Replace(s, " ");
        if (!keepCase) s = s.ToLowerInvariant();
        for (int i = 0; i < 2; i++)
        {
            s = Lead().Replace(s, "").Trim();
            s = Politeness().Replace(s, "").Trim();
        }
        s = Trail().Replace(s, "").Trim().TrimEnd('.', '!', '?', ',');
        var t = TanglishDo().Replace(s, "").Trim();
        if (t.Length > 0 && t != s) s = TanglishCase().Replace(t, "").Trim();
        s = Trail().Replace(s, "").Trim().TrimEnd('.', '!', '?', ',');
        return Misheard(s);
    }

    // What the speech model makes of a few of these phrases: "new tap", "close the tap", "scroll town", "zoom in to".
    [GeneratedRegex(@"\b(?<w>new|another|close|next|previous|prev|the|this|a)\s+tap$", Opt)] private static partial Regex HeardTap();
    [GeneratedRegex(@"^(?<w>scroll|page|go|move)\s+town\b", Opt)] private static partial Regex HeardTown();
    [GeneratedRegex(@"^(?<w>zoom\s+(?:in|out))\s+(?:to|too|two)$|^zoom\s+and$", Opt)] private static partial Regex HeardZoom();

    private static string Misheard(string s)
    {
        s = HeardTap().Replace(s, "${w} tab");
        s = HeardTown().Replace(s, "${w} down");
        return HeardZoom().Replace(s, m => m.Groups["w"].Success ? m.Groups["w"].Value : "zoom in");
    }

    // ---- phrases ----

    [GeneratedRegex(@"^(?:" + Open + @"\s+(?:up\s+)?)?(?:an?\s+)?(?:new|another|fresh|empty)\s+tab(?:\s+open)?$|^tab\s+open$", Opt)] private static partial Regex NewTab();
    [GeneratedRegex(@"^(?:close|shut|exit|kill|remove)\s+" + The + @"(?:current\s+)?tab$|^" + The + @"tab\s+close$", Opt)] private static partial Regex CloseTab();
    [GeneratedRegex(@"^(?:(?:go|switch|move|jump)\s+(?:to\s+)?(?:the\s+)?)?next\s+tab$|^tab\s+next$", Opt)] private static partial Regex NextTab();
    [GeneratedRegex(@"^(?:(?:go|switch|move|jump)\s+(?:to\s+)?(?:the\s+)?)?(?:previous|prev)\s+tab$|^(?:go\s+)?back\s+(?:a|one)\s+tab$", Opt)] private static partial Regex PreviousTab();
    [GeneratedRegex(@"^(?:re\s?-?open|restore|bring\s+back|undo\s+close|recover)\s+(?:the\s+)?(?:last\s+)?(?:closed\s+)?" + Tabs + @"$|^open\s+(?:the\s+)?(?:last\s+)?closed\s+tab$", Opt)] private static partial Regex ReopenTab();
    [GeneratedRegex(@"^(?:go\s+|navigate\s+)?back(?:\s+(?:a|one)\s+page|\s+page)?$|^(?:go\s+to\s+)?(?:the\s+)?(?:previous|last)\s+(?:site|website|webpage|web\s+page)$|^back\s+po$", Opt)] private static partial Regex GoBack();
    [GeneratedRegex(@"^(?:go\s+|navigate\s+)?forward(?:\s+(?:a|one)\s+page|\s+page)?$", Opt)] private static partial Regex GoForward();
    [GeneratedRegex(@"^(?:refresh|reload)(?:\s+" + The + @"(?:page|tab|site|website|webpage|web\s+page|it))?$|^(?:page|tab)\s+(?:refresh|reload)$", Opt)] private static partial Regex Refresh();
    [GeneratedRegex(@"^(?:scroll|move)(?:\s+(?:the\s+)?(?:page|it|this|screen))?(?:\s+(?<pre>a\s+little(?:\s+bit)?|a\s+bit|a\s+lot|slightly))?\s+(?<dir>up|down)(?:\s+(?<amt>a\s+little(?:\s+bit)?|a\s+bit|a\s+lot(?:\s+more)?|slightly|more|further|way\s+down|way\s+up|fully))?$|^scroll(?:\s+(?:the\s+)?(?:page|it|this|screen))?$", Opt)]
    private static partial Regex Scroll();
    [GeneratedRegex(@"^(?:go|scroll|jump|move|take\s+me)\s+(?:to\s+|all\s+the\s+way\s+(?:to\s+)?)?(?:the\s+)?(?<w>top|bottom|end|beginning|start)(?:\s+of\s+(?:the\s+|this\s+)?(?:page|document|file|it))?$|^(?:page|document)\s+(?<w>top|bottom)$", Opt)]
    private static partial Regex TopBottom();
    [GeneratedRegex(@"^(?:(?:go\s+to\s+(?:the\s+)?)?next\s+page|(?:go\s+)?(?:one\s+)?page\s+down|down\s+(?:a|one)\s+page)$", Opt)] private static partial Regex PageDown();
    [GeneratedRegex(@"^(?:(?:go\s+to\s+(?:the\s+)?)?(?:previous|prev)\s+page|(?:go\s+)?(?:one\s+)?page\s+up|up\s+(?:a|one)\s+page)$", Opt)] private static partial Regex PageUp();
    // Not "make it bigger": that is the window (maximize) or Windows' text size.
    [GeneratedRegex(@"^zoom\s+(?<d>in|out)(?:\s+(?:a\s+(?:little|bit)|more))?$|^(?:zoom\s+)?(?<d>in|out)\s+zoom$", Opt)] private static partial Regex Zoom();
    [GeneratedRegex(@"^(?:reset\s+(?:the\s+)?zoom|zoom\s+reset|reset\s+zoom\s+level|actual\s+size|zoom\s+(?:to\s+)?(?:100|a\s+hundred)(?:\s*(?:%|percent))?|normal\s+zoom|default\s+zoom)$", Opt)] private static partial Regex ResetZoom();
    [GeneratedRegex(@"^(?:select|highlight|mark)\s+(?:all(?:\s+(?:the\s+)?text)?|everything|the\s+whole\s+(?:thing|text|page))$|^all\s+select$", Opt)] private static partial Regex SelectAll();
    [GeneratedRegex(@"^copy(?:\s+(?:it|this|that|the\s+selection|selection|the\s+selected\s+text|selected\s+text|the\s+text))?$", Opt)] private static partial Regex Copy();
    [GeneratedRegex(@"^copy\s+(?:all|everything|all\s+(?:the\s+)?text|the\s+whole\s+(?:thing|text))$", Opt)] private static partial Regex CopyAll();
    [GeneratedRegex(@"^paste(?:\s+(?:it|this|that|here|it\s+here|that\s+here))?$", Opt)] private static partial Regex Paste();
    [GeneratedRegex(@"^cut(?:\s+(?:it|this|that|the\s+selection|selected\s+text))?$", Opt)] private static partial Regex Cut();
    [GeneratedRegex(@"^undo(?:\s+(?:it|this|that|the\s+last\s+(?:thing|change|step|action)|last\s+(?:change|step|action)))?$", Opt)] private static partial Regex Undo();
    [GeneratedRegex(@"^redo(?:\s+(?:it|this|that))?$", Opt)] private static partial Regex Redo();
    [GeneratedRegex(@"^(?:erase|clear|wipe|delete|remove)\s+(?:it\s+all|all\s+of\s+it|everything|all(?:\s+(?:the\s+)?text)?|the\s+(?:whole\s+|entire\s+)?(?:text|thing|field|box)|whole\s+thing)$|^(?:erase|clear|wipe)(?:\s+(?:it|this|that))?$|^(?:everything|all)\s+(?:erase|clear|delete)$", Opt)]
    private static partial Regex EraseAll();
    [GeneratedRegex(@"^(?:delete|erase|remove)\s+(?:that|the\s+last\s+word|last\s+word|that\s+word|one\s+word|a\s+word)$|^backspace$|^(?:press\s+)?back\s+space$", Opt)] private static partial Regex DeleteWord();
    [GeneratedRegex(@"^save(?:\s+(?:it|this|that|the\s+file|this\s+file|file|the\s+document|this\s+document|changes|the\s+changes|my\s+work|everything))?$", Opt)] private static partial Regex Save();
    [GeneratedRegex(@"^save\s+(?:it\s+|this\s+|the\s+file\s+|this\s+file\s+|file\s+)?as(?:\s+a\s+new\s+file)?$", Opt)] private static partial Regex SaveAs();
    // Not "create a new file": that makes a file on disk (FilesIntent).
    [GeneratedRegex(@"^(?:(?:open|start|get|give\s+me|bring\s+up|pull\s+up)\s+(?:up\s+)?)?(?:an?\s+)?new\s+(?<w>file|document|window|page|note)$", Opt)] private static partial Regex NewFileOrWindow();
    [GeneratedRegex(@"^(?:find|search(?:\s+for)?|look\s+for)\s+(?<q>.+?)\s+(?:in|on)\s+(?:this|the)\s+(?:page|document|file|tab|site|website|webpage)$|^(?:find|search|look)\s+(?:in|on)\s+(?:this|the)\s+(?:page|document|file|tab)(?:\s+for)?\s+(?<q>.+)$|^(?:find\s+on\s+page|find\s+in\s+page)\s+(?<q>.+)$", Opt)]
    private static partial Regex FindInPage();
    [GeneratedRegex(@"^(?:find|search)\s+(?:in|on)\s+(?:this|the)\s+(?:page|document|file)$|^find\s+(?:on|in)\s+page$|^open\s+find$", Opt)] private static partial Regex FindBare();
    [GeneratedRegex(@"^(?:press|hit|tap|push|send)\s+(?:the\s+)?(?<k>.+?)(?:\s+(?:key|keys|button))?$", Opt)] private static partial Regex PressKeys();
    [GeneratedRegex(@"^(?:switch|change|swap)\s+(?:the\s+)?windows?$|^alt\s*-?\s*tab$|^(?:switch|go)\s+(?:back\s+)?to\s+(?:the\s+)?(?:previous|last|other)\s+window$|^(?:previous|last|other)\s+window$", Opt)] private static partial Regex SwitchWindow();
    [GeneratedRegex(@"^(?:(?:go|jump|move)\s+to|focus(?:\s+on)?|click(?:\s+on)?|select)\s+(?:the\s+)?(?:address|url|search|location)\s+bar$|^(?:address|url)\s+bar$", Opt)] private static partial Regex AddressBar();
    [GeneratedRegex(@"^(?:search|google|look\s+up)\s+(?:for\s+)?(?<q>.+?)\s+(?:in|on)\s+(?:an?\s+|another\s+)?new\s+tab$|^(?:open|create)\s+(?:an?\s+)?new\s+tab\s+(?:and|then)\s+(?:search|google|look\s+up)\s+(?:for\s+)?(?<q>.+)$|^(?:in\s+(?:an?\s+)?new\s+tab|new\s+tab\s+(?:la|le|il))\s+(?:search\s+(?:for\s+)?)?(?<q>.+?)(?:\s+search)?$|^search\s+(?:for\s+)?new\s+tab\s+(?:la|le|il)\s+(?<q>.+)$", Opt)]
    private static partial Regex SearchInNewTab();
    [GeneratedRegex(@"^(?:open|go\s+to|goto|visit|navigate\s+to|load|take\s+me\s+to)\s+(?<u>(?:https?://)?(?:www\.)?[a-z0-9][a-z0-9-]*(?:\.[a-z0-9-]+)*\.(?:com|org|net|in|io|dev|ai|co|edu|gov|app|me|tv|info|xyz|gg|uk|us|ly|so|site|tech|news)(?:/[^\s]*)?)(?:\s+(?:website|site|page))?$", Opt)]
    private static partial Regex GoToSite();
    [GeneratedRegex(@"^(?:again|(?:do|try)\s+(?:it|that|this)\s+again|one\s+more(?:\s+time)?|once\s+more|repeat(?:\s+(?:it|that))?|(?:some\s+)?more|again\s+(?:once|one\s+more\s+time)|keep\s+going|(?:do\s+it\s+)?one\s+more\s+time)$", Opt)]
    private static partial Regex Again();
    [GeneratedRegex(@"^(?:a\s+(?:little|bit|little\s+bit|tad)\s+more|little\s+more|bit\s+more|slightly\s+more|just\s+a\s+(?:little|bit)\s+more)$", Opt)] private static partial Regex ALittleMore();

    // Direction and gesture control: "go left", "move down 3", "press down 3 times", "tab", "shift tab", "next", "select", "scroll right".
    private const string Count = @"(?<n>\d{1,2}|one|two|three|four|five|six|seven|eight|nine|ten|twice|thrice)";
    [GeneratedRegex(@"^(?:go|arrow|move(?=\s+(?:left|right)))\s+(?<d>left|right|up|down)$|^(?:go|move|press|hit|arrow)\s+(?:the\s+)?(?<d>left|right|up|down)(?:\s+(?:arrow|key))?\s+" + Count + @"(?:\s+times?)?$", Opt)]
    private static partial Regex Arrow();
    [GeneratedRegex(@"^(?:press\s+|hit\s+)?(?:the\s+)?(?<k>tab|shift\s+tab|enter|backspace)(?:\s+key)?\s+" + Count + @"(?:\s+times?)?$|^(?<k>tab|shift\s+tab)$", Opt)]
    private static partial Regex KeyTimes();
    [GeneratedRegex(@"^(?:(?:go\s+(?:to\s+(?:the\s+)?)?)?(?<d>next|previous|prev)(?:\s+(?:one|item))?)$", Opt)] private static partial Regex NextPrevious();
    [GeneratedRegex(@"^(?:select|select\s+(?:it|this|that)|enter|choose\s+(?:it|this|that))$", Opt)] private static partial Regex SelectEnter();
    [GeneratedRegex(@"^scroll(?:\s+(?:the\s+)?(?:page|it|this|screen))?(?:\s+(?:to\s+the\s+)?)?\s*(?<dir>left|right)(?:\s+(?<amt>a\s+little(?:\s+bit)?|a\s+bit|a\s+lot|slightly|more))?$", Opt)]
    private static partial Regex ScrollSideways();
    [GeneratedRegex(@"^swipe\s+(?<d>left|right|up)$", Opt)] private static partial Regex Swipe();
    // "take a screenshot": Win+PrintScreen saves the whole screen to Pictures\Screenshots; "snip" / "screenshot of an area" opens the snipping bar.
    [GeneratedRegex(@"^(?:(?:take|grab|capture|get|make)\s+(?:a\s+|the\s+)?)?(?:screen\s?shot|screen\s+capture|print\s+screen)(?:\s+(?:of\s+)?(?:the\s+|my\s+)?(?:whole\s+|full\s+|entire\s+)?screen)?$|^capture\s+(?:the\s+|my\s+)?(?:whole\s+|full\s+)?screen$", Opt)] private static partial Regex Screenshot();
    [GeneratedRegex(@"^(?:(?:take|grab|make|do)\s+(?:a\s+)?)?(?:snip|screen\s?shot\s+of\s+(?:a\s+|an\s+|the\s+)?(?:part|area|region|section|portion)(?:\s+of\s+the\s+screen)?)$|^open\s+(?:the\s+)?snipping\s+(?:tool|bar)$", Opt)] private static partial Regex Snip();

    /// <summary>The most key presses one "press down 5 times" sends.</summary>
    public const int MaxRepeat = 20;

    private static int Times(Match m)
    {
        if (!m.Groups["n"].Success) return 1;
        var n = m.Groups["n"].Value.ToLowerInvariant();
        int count = n switch
        {
            "one" => 1, "two" or "twice" => 2, "three" or "thrice" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10,
            _ => int.TryParse(n, out var k) ? k : 1,
        };
        return Math.Clamp(count, 1, MaxRepeat);
    }

    private static InstantIntent PressTimes(string combo, int times, string label) =>
        times <= 1 ? Press(combo, label) : new InstantIntent(Keys(combo), $"{label} x{times}", Enumerable.Repeat<AgentCommand>(Keys(combo), times - 1).ToList());

    /// <summary>"swipe left", "swipe right": the virtual desktop to that side, like the touchpad gesture. Null for other words.</summary>
    public static Intent? ParseSwipe(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length > 60) return null;
        if (Swipe().Match(Normalize(transcript)) is not { Success: true } m) return null;
        return m.Groups["d"].Value switch
        {
            "left" => new DesktopIntent(DesktopAction.Go, new DesktopTarget(DesktopWhere.Previous)),
            "right" => new DesktopIntent(DesktopAction.Go, new DesktopTarget(DesktopWhere.Next)),
            _ => null,
        };
    }

    /// <summary>The address in "go to example.com", "open github.com/user" (a spoken "dot" counts), or null.</summary>
    public static string? SiteAddress(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length > 300) return null;
        return GoToSite().Match(SpokenDot().Replace(Normalize(transcript, keepCase: true), ".")) is { Success: true } site ? site.Groups["u"].Value : null;
    }

    // "find hello" (on this page), "search this page for hello". Not the user's own things ("find my resume", "find the report.pdf").
    [GeneratedRegex(@"^search\s+(?:this|the)\s+(?:page|document|tab|site)\s+for\s+(?<q>.+)$|^find\s+(?!(?:my|me|a|an|all|files?|folders?|documents?|the\s+(?:file|folder|document))\b)(?<q>(?:(?!\b(?:file|files|folder|folders|document|documents|pdf|on|in|online|whatsapp|google|contact)\b)[^\s.])+(?:\s+(?:(?!\b(?:file|files|folder|folders|document|documents|pdf|on|in|online|whatsapp|google|contact)\b)[^\s.])+){0,4})$", Opt)]
    private static partial Regex FindMore();

    private static PressCommand Keys(string combo) => new(combo);
    private static InstantIntent Press(string combo, string label, bool text = false) => new(Keys(combo), label, NeedsTextField: text);

    /// <summary>The instant command or repeat these words ask for, or null.</summary>
    public static Intent? Parse(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length > 300) return null;
        var s = Normalize(transcript);
        if (s.Length == 0 || s.Length > 250) return null;

        if (ALittleMore().IsMatch(s)) return new RepeatIntent(ALittle: true);
        if (Again().IsMatch(s)) return new RepeatIntent();

        // Words that carry their own text first: a query may contain any word ("search why is the sky blue in a new tab"). These are
        // matched with the casing kept, since the words are typed (a site's path is case-sensitive).
        var cased = Normalize(transcript, keepCase: true);
        if (SearchInNewTab().Match(cased) is { Success: true } sn && Query(sn) is { } q1)
            return new InstantIntent(Keys("ctrl+t"), "search in new tab", [new WaitCommand(FocusPauseMs), new TypeCommand(null, q1), Keys("enter")], BrowserOnly: true);
        if ((FindInPage().Match(cased) is { Success: true } f1 ? f1 : FindMore().Match(cased)) is { Success: true } fp && Query(fp) is { } q2)
            return new InstantIntent(Keys("ctrl+f"), "find on page", [new WaitCommand(FocusPauseMs), new TypeCommand(null, q2)]);
        if (GoToSite().Match(SpokenDot().Replace(cased, ".")) is { Success: true } site)
        {
            var url = site.Groups["u"].Value;
            return new InstantIntent(Keys("ctrl+l"), "go to " + url, [new WaitCommand(FocusPauseMs / 2), new TypeCommand(null, url), Keys("delete"), Keys("enter")], BrowserOnly: true);
        }

        // Everything else is a fixed phrase; questions, negations and statements are not commands.
        if (NotACommand().IsMatch(s)) return null;

        if (ReopenTab().IsMatch(s)) return Press("ctrl+shift+t", "reopened tab");
        if (NewTab().IsMatch(s)) return Press("ctrl+t", "new tab");
        if (CloseTab().IsMatch(s)) return Press("ctrl+w", "closed tab");
        if (NextTab().IsMatch(s)) return Press("ctrl+tab", "next tab");
        if (PreviousTab().IsMatch(s)) return Press("ctrl+shift+tab", "previous tab");
        if (GoBack().IsMatch(s)) return Press("alt+left", "back");
        if (GoForward().IsMatch(s)) return Press("alt+right", "forward");
        if (Refresh().IsMatch(s)) return Press("f5", "refreshed");
        if (Scroll().Match(s) is { Success: true } sc)
        {
            var dir = sc.Groups["dir"].Success ? sc.Groups["dir"].Value : "down";
            var amt = (sc.Groups["pre"].Success ? sc.Groups["pre"].Value : sc.Groups["amt"].Value).Trim();
            int notches = amt switch
            {
                "" or "more" or "further" => ScrollNormal,
                _ when amt.StartsWith("a little", StringComparison.Ordinal) || amt is "a bit" or "slightly" => ScrollLittle,
                _ => ScrollLot,
            };
            return new InstantIntent(new ScrollCommand(dir, notches), $"scrolled {dir}");
        }
        if (TopBottom().Match(s) is { Success: true } tb)
            return tb.Groups["w"].Value is "top" or "beginning" or "start" ? Press("ctrl+home", "top") : Press("ctrl+end", "bottom");
        if (PageDown().IsMatch(s)) return Press("pagedown", "page down");
        if (PageUp().IsMatch(s)) return Press("pageup", "page up");
        if (ResetZoom().IsMatch(s)) return Press("ctrl+0", "zoom reset");
        if (Zoom().Match(s) is { Success: true } z)
            return z.Groups["d"].Value == "in" ? Press("ctrl+plus", "zoomed in") : Press("ctrl+minus", "zoomed out");
        if (SelectAll().IsMatch(s)) return Press("ctrl+a", "selected all");
        if (CopyAll().IsMatch(s)) return new InstantIntent(Keys("ctrl+a"), "copied all", [Keys("ctrl+c")]);
        if (Copy().IsMatch(s)) return Press("ctrl+c", "copied");
        if (Paste().IsMatch(s)) return Press("ctrl+v", "pasted");
        if (Cut().IsMatch(s)) return Press("ctrl+x", "cut");
        if (Undo().IsMatch(s)) return Press("ctrl+z", "undone");
        if (Redo().IsMatch(s)) return Press("ctrl+y", "redone");
        if (DeleteWord().IsMatch(s)) return Press("ctrl+backspace", "deleted a word", text: true);
        if (EraseAll().IsMatch(s)) return new InstantIntent(Keys("ctrl+a"), "erased (say undo to bring it back)", [Keys("delete")], NeedsTextField: true);
        if (SaveAs().IsMatch(s)) return Press("ctrl+shift+s", "save as");
        if (Save().IsMatch(s)) return Press("ctrl+s", "saved");
        if (NewFileOrWindow().Match(s) is { Success: true } nw) return Press("ctrl+n", "new " + nw.Groups["w"].Value);
        if (FindBare().IsMatch(s)) return Press("ctrl+f", "find");
        if (SwitchWindow().IsMatch(s)) return Press("alt+tab", "switched window");
        if (AddressBar().IsMatch(s)) return Press("ctrl+l", "address bar");
        if (Arrow().Match(s) is { Success: true } ar) return PressTimes(ar.Groups["d"].Value, Times(ar), ar.Groups["d"].Value);
        if (KeyTimes().Match(s) is { Success: true } kt)
        {
            var key = kt.Groups["k"].Value.Replace(" ", "+");
            return PressTimes(key, Times(kt), key.Replace("+", " "));
        }
        if (NextPrevious().Match(s) is { Success: true } np)
            return np.Groups["d"].Value == "next" ? Press("right", "next") : Press("left", "previous");
        if (SelectEnter().IsMatch(s)) return Press("enter", "enter");
        if (ScrollSideways().Match(s) is { Success: true } ss)
        {
            var amt = ss.Groups["amt"].Value;
            int notches = amt.Length == 0 || amt == "more" ? ScrollNormal : amt.StartsWith("a lot", StringComparison.Ordinal) ? ScrollLot : ScrollLittle;
            return new InstantIntent(new ScrollCommand(ss.Groups["dir"].Value, notches), $"scrolled {ss.Groups["dir"].Value}");
        }
        if (Swipe().Match(s) is { Success: true, Groups: var sg } && sg["d"].Value == "up") return Press("win+tab", "task view");
        if (Snip().IsMatch(s)) return Press("win+shift+s", "snip");
        if (Screenshot().IsMatch(s)) return Press("win+printscreen", "screenshot saved to Pictures\\Screenshots");
        if (PressKeys().Match(s) is { Success: true } pk && CommandGrammar.NormalizeKeys(pk.Groups["k"].Value) is { } combo)
            return Press(combo, "pressed " + combo);
        return null;
    }

    private static string? Query(Match m)
    {
        var q = m.Groups["q"].Value.Trim().Trim('"', '\'', ',', ' ');
        return q.Length is > 0 and <= MaxQueryLength && q.Any(char.IsLetterOrDigit) ? q : null;
    }
}
