using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// The most common Tamil-English (Tanglish) command forms, turned into English the parser reads: the verb comes last ("notepad open
/// pannu"), "podu" plays ("spotify la believer podu"), "anuppu" sends ("tarun ku whatsapp la message anuppu hi da"), and a few
/// Tamil verbs ("volume koraiyi", "song niruthu", "chrome moodu"). Every rule needs a Tamil word at a fixed place, so a plain English
/// sentence never matches. The words of a message keep their casing.
/// </summary>
public static partial class TanglishRules
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>"pannu" and its polite and casual forms: "do (it)".</summary>
    private const string Pannu = @"(?:pannu|pannunga|pannuga|pannungo|panu|pannidu|panniru|pannuda|pannikko|pannu\s+da|pannu\s+pa|panni\s+vidu)";
    private const string Anuppu = @"(?:anuppu|anupu|anuppunga|anupunga|anuppidu|anuppu\s+da|send\s+" + Pannu + @"|podu|" + Pannu + ")";
    /// <summary>"la"/"le"/"il": in, on ("whatsapp la", "spotify la").</summary>
    private const string La = @"(?:la|le|il|lae|lla)";
    /// <summary>"ku"/"kku": to ("tarun ku").</summary>
    private const string Ku = @"(?:ku|kku|ukku|kitta)";
    private const string Name = @"(?<c>[^\s,]+(?:\s+[^\s,]+)?)";

    // "tarun ku whatsapp la message anuppu hi da", "whatsapp la amma ku msg podu coming home"
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+" + Ku + @"\s+(?:whats\s?app\s+" + La + @"\s+)?(?:oru\s+)?(?:whats\s?app\s+)?(?:message|msg|text)\s+" + Anuppu + @"[,:]?\s+(?<m>\S.*)$", Opt)]
    private static partial Regex MessageThenWords();

    // "tarun ku hi da nu message anuppu": the words, then "nu" (quoting), then the verb.
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+" + Ku + @"\s+(?<m>\S.*?)\s+(?:nu|nnu|apdinu|endru)\s+(?:whats\s?app\s+(?:" + La + @"\s+)?)?(?:message|msg|text)\s+" + Anuppu + "$", Opt)]
    private static partial Regex WordsThenMessage();

    // "tarun ku call pannu", "amma ku whatsapp la video call pannu"
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+" + Ku + @"\s+(?:whats\s?app\s+" + La + @"\s+)?(?<v>video\s+)?(?:whats\s?app\s+)?call\s+(?:" + Pannu + @"|podu)$", Opt)]
    private static partial Regex Call();

    // "spotify la believer podu", "believer song podu", "next song podu", "oru song podu"
    [GeneratedRegex(@"^(?:(?:da|dei|dey|machan|machi|bro|konjam|please|pls)\s+)*(?:(?<app>spotify|you\s?tube)\s+" + La + @"\s+)?(?!.*\b(?:ku|kku|message|msg|call)\b)(?<q>\S.*?)\s+(?:podu|podunga|poduga|podungo|potu\s+vidu|pottu\s+vidu|play\s+" + Pannu + ")$", Opt)]
    private static partial Regex Play();

    [GeneratedRegex(@"^(?:next|adutha|aduttha|vera)(?:\s+(?:song|paatu|pattu))?$", Opt)] private static partial Regex NextSong();
    [GeneratedRegex(@"^(?:previous|munnadi|mundhina|munna)(?:\s+(?:song|paatu|pattu))?$", Opt)] private static partial Regex PreviousSong();
    [GeneratedRegex(@"^(?:oru\s+|some\s+|a\s+)?(?:song|songs|music|paatu|pattu)$", Opt)] private static partial Regex AnySong();

    // "chrome la cricket score search pannu", "cricket score thedu"
    [GeneratedRegex(@"^(?:(?:google|chrome)\s+" + La + @"\s+)?(?<q>\S.*?)\s+(?:search\s+" + Pannu + @"|thedu|theadu|thedunga|thedi\s+paaru)$", Opt)]
    private static partial Regex Search();

    [GeneratedRegex(@"^(?:volume|sound)\s+(?:koraiyi|korai|kurai|kuraiyi|koraingo|korainga|koraichu\s+vidu|korachu\s+vidu|kammi\s+" + Pannu + @"|kami\s+" + Pannu + ")$", Opt)]
    private static partial Regex VolumeDown();

    [GeneratedRegex(@"^(?:volume|sound)\s+(?:yethu|ethu|yeathu|yethunga|ethunga|athigam\s+" + Pannu + @"|adhigam\s+" + Pannu + @"|jaasthi\s+" + Pannu + @"|jasthi\s+" + Pannu + @"|koottu|kootu)$", Opt)]
    private static partial Regex VolumeUp();

    [GeneratedRegex(@"^(?:song|music|paatu|pattu)\s+(?:niruthu|nirutthu|nirthu|niruthunga|niruthidu)$", Opt)]
    private static partial Regex StopSong();

    // "notepad ah thora", "chrome a moodu": Tamil verbs for open and close, with the object marker before them.
    [GeneratedRegex(@"^(?<t>\S.*?)(?:\s+(?:ah|aa|a|ai|ei))?\s+(?:thora|thura|thira|thorae|thoranga|thorandhu\s+vidu|thiranthu\s+vidu)$", Opt)]
    private static partial Regex OpenTamil();

    [GeneratedRegex(@"^(?<t>\S.*?)(?:\s+(?:ah|aa|a|ai|ei))?\s+(?:moodu|mudu|moodunga|moodidu)$", Opt)]
    private static partial Regex CloseTamil();

    // "notepad open pannu", "chrome ah close pannunga", "volume increase pannu": English words with "pannu" (do) after them.
    [GeneratedRegex(@"^(?<x>\S.*?)\s+" + Pannu + "$", Opt)]
    private static partial Regex DoIt();

    // "chrome ah close": the object marker before the English verb.
    [GeneratedRegex(@"\s+(?:ah|aa)\s+(?=\S+$)", Opt)]
    private static partial Regex ObjectMarker();

    /// <summary>The English for a Tanglish command, or null when the sentence is not one (plain English is always null).</summary>
    public static string? Rewrite(string said)
    {
        var text = said.Trim();
        // A message, typing or a call carries its own words, which may be Tamil: "text amma on whatsapp paatu podu" is a message.
        if (CarriesWords().IsMatch(text)) return null;
        if (Match(MessageThenWords(), text) is { } m1) return $"message {m1.Groups["c"].Value} on whatsapp saying {m1.Groups["m"].Value.Trim()}";
        if (Match(WordsThenMessage(), text) is { } m2) return $"message {m2.Groups["c"].Value} on whatsapp saying {m2.Groups["m"].Value.Trim()}";
        if (Match(Call(), text) is { } c) return (c.Groups["v"].Success ? "video call " : "call ") + c.Groups["c"].Value;
        if (VolumeDown().IsMatch(text)) return "volume down";
        if (VolumeUp().IsMatch(text)) return "volume up";
        if (StopSong().IsMatch(text)) return "stop the music";
        if (Match(Search(), text) is { } s) return "search for " + s.Groups["q"].Value.Trim();
        if (Match(Play(), text) is { } p) return PlayWhat(p);
        if (Match(OpenTamil(), text) is { } o) return "open " + o.Groups["t"].Value.Trim();
        if (Match(CloseTamil(), text) is { } k) return "close " + k.Groups["t"].Value.Trim();
        if (Match(DoIt(), text) is { } d) return ObjectMarker().Replace(d.Groups["x"].Value.Trim(), " ");
        return null;
    }

    private static string PlayWhat(Match p)
    {
        var q = p.Groups["q"].Value.Trim();
        var app = p.Groups["app"].Success ? p.Groups["app"].Value.ToLowerInvariant() : null;
        if (NextSong().IsMatch(q)) return "next song";
        if (PreviousSong().IsMatch(q)) return "previous song";
        if (AnySong().IsMatch(q)) return app is null ? "play music" : $"play some music on {app}";
        return app is null ? $"play {q}" : $"play {q} on {app}";
    }

    [GeneratedRegex(@"^(?:message|msg|text|send|tell|ask|let|type|write|dictate|call|ring|dial|video\s+call|whats\s?app(?!\s+(?:la|le|il|lae|lla)\b))\b", Opt)]
    private static partial Regex CarriesWords();

    private static Match? Match(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
}
