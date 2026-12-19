using System.Text.RegularExpressions;
using MoonLeap.Core.Briefing;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// "what's on my calendar today", "any important mails", "what's my next meeting", "check my calendar and emails and tell me the important
/// things", "brief me", in flawed English too ("wat meetings i have tmrw", "any mail came"). Strict on purpose: "open calendar", "open
/// outlook" and "send an email to Priya" are not briefings and return null.
/// </summary>
public static partial class BriefingIntents
{
    public static BriefingRequest? Match(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = Normalize(text);
        if (s.Length is < 4 or > 160) return null;
        if (Command().IsMatch(s)) return null; // open / send / write / compose / reply / delete ...

        bool cal = CalendarWord().IsMatch(s);
        bool mail = MailWord().IsMatch(s);
        bool next = NextMeeting().IsMatch(s);
        bool everything = Everything().IsMatch(s);
        if (!(cal || mail || next || everything)) return null;
        bool asks = Asking().IsMatch(s) || everything || next;
        if (!asks) return null;

        var range = next ? BriefingRange.Next
            : Tomorrow().IsMatch(s) ? BriefingRange.Tomorrow
            : Week().IsMatch(s) ? BriefingRange.Week
            : BriefingRange.Today;
        if (everything && !cal && !mail) return new BriefingRequest(true, true, range);
        return new BriefingRequest(cal || next, mail, range);
    }

    static string Normalize(string text)
    {
        var s = text.ToLowerInvariant().Replace('’', '\'');
        s = Punct().Replace(s, " ");
        s = Space().Replace(s, " ").Trim();
        return s;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}' ]", RegexOptions.CultureInvariant)]
    private static partial Regex Punct();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    [GeneratedRegex(@"^(?:hey moon |moon |please |pls |can you |could you )*(?:open|launch|start|close|send|write|compose|draft|reply|forward|delete|archive|create|add|schedule|book|search|type|mark)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Command();

    [GeneratedRegex(@"\b(?:calendar|calender|calander|schedule|agenda|meetings?|meets|appointments?|events?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CalendarWord();

    [GeneratedRegex(@"\b(?:e ?mails?|mails?|inbox|gmail|messages in (?:my )?inbox)\b", RegexOptions.CultureInvariant)]
    private static partial Regex MailWord();

    [GeneratedRegex(@"\b(?:next|upcoming|nxt) (?:meeting|meet|call|event|appointment)\b|\bwhen is my (?:next )?(?:meeting|call)\b", RegexOptions.CultureInvariant)]
    private static partial Regex NextMeeting();

    [GeneratedRegex(@"\b(?:brief me|briefing|daily brief|morning brief|catch me up|what did i miss|whats? (?:up|happening) today|my day look|how(?:'s| is) my day|plan for (?:the|my) day)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Everything();

    [GeneratedRegex(@"\b(?:what|whats|what's|wat|wats|which|any|anything|do i have|have i got|i have|got any|check|tell me|show me|read|list|how many|is there|are there|did i get|did i receive|came|new|unread|important|my|on)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Asking();

    [GeneratedRegex(@"\b(?:tomorrow|tomorow|tmrw|tmr|tommorow|tommorrow|nalaiku|naalaiku)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Tomorrow();

    [GeneratedRegex(@"\b(?:this week|week|weekly|next few days|coming days)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Week();
}
