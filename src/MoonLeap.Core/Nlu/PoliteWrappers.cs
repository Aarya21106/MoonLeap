using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// The polite or roundabout words people put around a command: "can you see if you can open notepad", "could you please try to open
/// notepad", "would you mind opening notepad", "I was wondering if you could open notepad", "do me a favour and open notepad", "is it
/// possible to open notepad". Taken off only when what is left starts with a command verb, so a question ("can you see the error?",
/// "could you tell me what this says?", "is it possible that chrome crashed?") keeps every word.
/// </summary>
public static partial class PoliteWrappers
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // One wrapper at a time, longest first; "hey moon, could you please just" comes off in several passes.
    [GeneratedRegex(@"^(?:"
        + @"(?:hey|hi|hello|ok|okay|yo)[\s,]+(?:moon\s?leap|moon)\b"
        + @"|moon\s?leap\b|moon(?=[\s,]+(?:can|could|would|will|please|open|close|play|search))"
        + @"|(?:hey|ok|okay)\b"
        + @"|(?:can|could|would|will)\s+(?:you|u)\s+(?:please\s+)?(?:see|check)\s+if\s+(?:you|u)\s+(?:can|could)"
        + @"|(?:can|could|would|will)\s+(?:you|u)\s+(?:please\s+)?(?:try|attempt)\s+(?:and|to)"
        + @"|(?:see|check)\s+if\s+(?:you|u)\s+(?:can|could)"
        + @"|(?:try|attempt)\s+(?:and|to)"
        + @"|would\s+(?:you|u)\s+(?:kindly\s+)?mind"
        + @"|(?:would|do)\s+(?:you|u)\s+(?:be\s+able|have\s+time)\s+to"
        + @"|would\s+(?:you|u)\s+be\s+so\s+kind\s+as\s+to"
        + @"|are\s+(?:you|u)\s+able\s+to"
        + @"|is\s+it\s+possible\s+(?:for\s+(?:you|u)\s+)?to"
        + @"|i\s+(?:was|am|['’]?m)\s+wondering\s+if\s+(?:you|u)\s+(?:could|can|would)"
        + @"|i\s+wonder\s+if\s+(?:you|u)\s+(?:could|can|would)"
        + @"|(?:do|could\s+you\s+do)\s+me\s+a\s+favou?r(?:\s+and)?"
        + @"|(?:can|could|would|will)\s+(?:you|u)"
        + @"|i\s+(?:want|need|would\s+like|['’]?d\s+like)\s+(?:you|u)\s+to"
        + @"|go\s+ahead\s+and|let['’]?s|let\s+us|please|pls|plz|kindly|just|quickly|maybe"
        + @")(?:[\s,.!]+|$)", Opt)]
    private static partial Regex Wrapper();

    // What a command starts with once the wrapper is off. Not "see", "look", "tell me", "show me what": those ask about the screen.
    [GeneratedRegex(@"^(?:open|launch|start|run|fire\s+up|bring\s+up|pull\s+up|close|quit|exit|shut|get\s+rid\s+of|minimi[sz]e|maximi[sz]e|restore|hide"
        + @"|play|put\s+on|queue|pause|resume|stop|skip|mute|unmute|turn|volume|increase|decrease|lower|raise|make\s+it|"
        + @"message|msg|text|send|tell\s+(?!me\b|us\b)|call|video\s+call|search|google|look\s+up|type|dictate|go\s+(?:to|back|forward|left|right|up|down)|switch\s+to|show\s+(?:the\s+)?desktop|move|scroll|swipe|new\s+tab|close\s+tab|zoom|refresh|reload|select\s+all|copy|paste|undo|redo|save|press|page\s+(?:up|down)|listen\s+to|louder|quieter|softer|next|previous|tab|shift\s+tab|enter|select|click|find|create|give\s+me|another|get\s+me)\b", Opt)]
    private static partial Regex CommandStart();

    // "would you mind opening notepad": the verb as "-ing".
    [GeneratedRegex(@"^(?<v>opening|shutting|getting|launching|starting|running|closing|quitting|exiting|playing|pausing|muting|searching|googling|sending|messaging|texting|calling|typing|scrolling|refreshing|reloading|saving|turning|minimi[sz]ing|maximi[sz]ing|switching|going|putting|bringing|pulling|firing|copying|pasting|zooming|swiping|pressing|showing)\b", Opt)]
    private static partial Regex Gerund();

    /// <summary>The command with the wrappers off, or the words unchanged when no command verb is left after them.</summary>
    public static string Strip(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return transcript ?? "";
        var s = transcript.Trim();
        bool stripped = false;
        for (int i = 0; i < 8; i++)
        {
            var next = Wrapper().Replace(s, "", 1).TrimStart(' ', ',', '.');
            if (next == s || next.Length == 0) break;
            s = next;
            stripped = true;
        }
        if (!stripped) return transcript;
        s = Gerund().Replace(s, m => Base(m.Groups["v"].Value), 1);
        if (!CommandStart().IsMatch(s)) return transcript;
        return s; // a "?" stays: typed words keep it, and the parsers drop it from commands themselves
    }

    private static string Base(string gerund)
    {
        var g = gerund.ToLowerInvariant();
        return g switch
        {
            "running" => "run",
            "quitting" => "quit",
            "putting" => "put",
            "googling" => "google",
            "typing" => "type",
            "minimizing" or "minimising" => "minimize",
            "maximizing" or "maximising" => "maximize",
            "closing" => "close",
            "pausing" => "pause",
            "muting" => "mute",
            "saving" => "save",
            "zooming" => "zoom",
            "swiping" => "swipe",
            "firing" => "fire",
            "exiting" => "exit",
            "shutting" => "shut",
            "getting" => "get",
            "messaging" => "message",
            "pasting" => "paste",
            _ => g[..^3],
        };
    }
}
