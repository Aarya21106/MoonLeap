using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// The most common Tamil-English (Tanglish) command forms, turned into English the parser reads: the verb comes last ("notepad open
/// pannu"), "podu" plays ("spotify la believer podu"), "anuppu" sends ("tarun ku whatsapp la message anuppu hi da"), and a few
/// Tamil verbs ("volume koraiyi", "song niruthu", "chrome moodu"). Every rule needs a Tamil word at a fixed place, so a plain English
/// sentence never matches. The words of a message keep their casing.
/// <para>
/// The speech model only knows English, so it often writes a Tamil word as the English word it sounds like: "pannu" comes out as
/// "pane", "pan" or "pan you", "podu" as "pod" or "put", "moodu" as "mood". Those spellings are weak anchors (group "w"): they count
/// only with more proof around them, such as an English command verb right before ("notepad open pane"), a song word or an app
/// ("believer song put"), or a short app-like name that is not ordinary English ("chrome mood", but never "good mood").
/// </para>
/// </summary>
public static partial class TanglishRules
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>"pannu" and its polite and casual forms: "do (it)"; with the spellings that are not English words.</summary>
    private const string Pannu = @"(?:pannu|pannunga|pannuga|pannungo|panu|pannidu|panniru|pannuda|pannikko|pannu\s+da|pannu\s+pa|panni\s+vidu|pannoo|panoo|pano|panna|panunga|pan\s+unga)";
    /// <summary>How an English recognizer writes "pannu" with English words: weak.</summary>
    private const string PannuHeard = @"(?:pane|pan|pun|funny|pan\s+(?:you|u|oo))";
    private const string Podu = @"(?:podu|podo|podhu|poduu|podunga|poduga|podungo|potu\s+vidu|pottu\s+vidu)";
    private const string PoduHeard = @"(?:pod|put|poor\s+do|po\s+do)";
    /// <summary>"venum": want. "song venum" plays; "open panna venum" is "open".</summary>
    private const string Venum = @"(?:venum|vainum|veenum|vendum|venom)";
    private const string Anuppu = @"(?:anuppu|anupu|anoopu|anuppunga|anupunga|anuppidu|anuppu\s+da|send\s+" + Pannu + "|" + Podu + "|" + Pannu + ")";
    private const string AnuppuHeard = @"(?:anoop|anup|a\s+new\s+poo|a\s+new\s+pu|anu\s+poo)";
    /// <summary>"la"/"le"/"il": in, on ("whatsapp la", "spotify la").</summary>
    private const string La = @"(?:la|le|il|lae|lla|lah|lar|laa)";
    /// <summary>"ku"/"kku": to ("tarun ku").</summary>
    private const string Ku = @"(?:ku|kku|ukku|kitta|koo)";
    /// <summary>How an English recognizer writes "ku": weak, and never together with a weak verb ("remind tarun to message anoop").</summary>
    private const string KuHeard = @"(?<k>to|cool)";
    private const string Name = @"(?<c>[^\s,]+(?:\s+[^\s,]+)?)";
    /// <summary>English verbs a Tanglish "verb pannu" command ends with; a weak "pannu" counts only right after one of them.</summary>
    private const string Verb = @"(?<v>open|close|quit|exit|minimi[sz]e|maximi[sz]e|restore|full\s?screen|play|pause|stop|resume|mute|unmute|increase|decrease|reduce|launch|start|refresh|reload)";

    // "tarun ku whatsapp la message anuppu hi da", "whatsapp la amma ku msg podu coming home"
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+(?:" + Ku + "|" + KuHeard + @")\s+(?:whats\s?app\s+" + La + @"\s+)?(?:oru\s+)?(?:whats\s?app\s+)?(?:message|msg|text)\s+(?:" + Anuppu + @"|(?<w>" + AnuppuHeard + @"))[,:]?\s+(?<m>\S.*)$", Opt)]
    private static partial Regex MessageThenWords();

    // "tarun ku hi da nu message anuppu": the words, then "nu" (quoting), then the verb.
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+(?:" + Ku + "|" + KuHeard + @")\s+(?<m>\S.*?)\s+(?:nu|nnu|apdinu|endru)\s+(?:whats\s?app\s+(?:" + La + @"\s+)?)?(?:message|msg|text)\s+(?:" + Anuppu + @"|(?<w>" + AnuppuHeard + "))$", Opt)]
    private static partial Regex WordsThenMessage();

    // "tarun ku call pannu", "amma ku whatsapp la video call pannu"
    [GeneratedRegex(@"^(?:whats\s?app\s+" + La + @"\s+)?" + Name + @"\s+(?:" + Ku + "|" + KuHeard + @")\s+(?:whats\s?app\s+" + La + @"\s+)?(?<v>video\s+)?(?:whats\s?app\s+)?call\s+(?:" + Pannu + "|" + Podu + @"|(?<w>" + PannuHeard + "))$", Opt)]
    private static partial Regex Call();

    // "spotify la believer podu", "believer song podu", "next song podu", "oru song podu", "oru song venum"
    [GeneratedRegex(@"^(?:(?:da|dei|dey|machan|machi|bro|konjam|please|pls)\s+)*(?:(?<app>spotify|you\s?tube)\s+" + La + @"\s+)?(?!.*\b(?:ku|kku|koo|message|msg|call)\b)(?<q>\S.*?)\s+(?:" + Podu + @"|play\s+" + Pannu + @"|(?<w>" + PoduHeard + @"|play\s+" + PannuHeard + "|" + Venum + "))$", Opt)]
    private static partial Regex Play();

    [GeneratedRegex(@"^(?:next|adutha|aduttha|vera)(?:\s+(?:song|paatu|pattu))?$", Opt)] private static partial Regex NextSong();
    [GeneratedRegex(@"^(?:previous|munnadi|mundhina|munna)(?:\s+(?:song|paatu|pattu))?$", Opt)] private static partial Regex PreviousSong();
    [GeneratedRegex(@"^(?:oru\s+|some\s+|a\s+)?(?:song|songs|music|paatu|pattu)$", Opt)] private static partial Regex AnySong();
    [GeneratedRegex(@"\b(?:song|songs|music|paatu|pattu|playlist)$", Opt)] private static partial Regex EndsWithSongWord();

    // "chrome la cricket score search pannu", "cricket score thedu"
    [GeneratedRegex(@"^(?:(?<site>google|chrome)\s+" + La + @"\s+)?(?<q>\S.*?)\s+(?:search\s+" + Pannu + @"|thedu|theadu|thedunga|thedi\s+paaru|(?<w>search\s+" + PannuHeard + "))$", Opt)]
    private static partial Regex Search();

    [GeneratedRegex(@"^(?:volume|sound)\s+(?:koraiyi|korai|kurai|kuraiyi|korayi|koraiye|kori|kor\s+eye|core\s+eye|kora\s+yi|koraingo|korainga|koraichu\s+vidu|korachu\s+vidu|kammi\s+" + Pannu + @"|kami\s+" + Pannu + ")$", Opt)]
    private static partial Regex VolumeDown();

    [GeneratedRegex(@"^(?:volume|sound)\s+(?:yethu|ethu|yeathu|yetthu|yetu|etu|ye\s+thu|yeah\s+(?:tu|thu|too)|eat\s+(?:oo|u|you)|yethunga|ethunga|athigam\s+" + Pannu + @"|adhigam\s+" + Pannu + @"|jaasthi\s+" + Pannu + @"|jasthi\s+" + Pannu + @"|koottu|kootu)$", Opt)]
    private static partial Regex VolumeUp();

    [GeneratedRegex(@"^(?:song|music|paatu|pattu)\s+(?:niruthu|nirutthu|nirthu|nirutu|niruttu|nirudhu|neruthu|niruthunga|niruthidu)$", Opt)]
    private static partial Regex StopSong();

    // "notepad ah thora", "chrome a moodu": Tamil verbs for open and close, with the object marker before them.
    [GeneratedRegex(@"^(?<t>\S.*?)(?:\s+(?:ah|aa|a|ai|ei))?\s+(?:thora|thura|thira|thorae|thoranga|thorandhu\s+vidu|thiranthu\s+vidu|tora|thorah|thoraa|(?<w>torah))$", Opt)]
    private static partial Regex OpenTamil();

    [GeneratedRegex(@"^(?<t>\S.*?)(?:\s+(?:ah|aa|a|ai|ei))?\s+(?:moodu|mudu|moodunga|moodidu|mooduu|moodoo|(?<w>mood|moo\s+do|moo\s+du))$", Opt)]
    private static partial Regex CloseTamil();

    // "notepad open pannu", "chrome ah close pannunga", "volume increase pannu", "notepad open panna venum": English words with "pannu" (do) after them.
    [GeneratedRegex(@"^(?<x>\S.*?)\s+" + Pannu + @"(?:\s+" + Venum + ")?$", Opt)]
    private static partial Regex DoIt();

    // "Notepad open pane", "chrome ah close pan you", "notepad open venum": a weak "pannu" (or "venum") right after an English verb.
    [GeneratedRegex(@"^(?<t>\S+(?:\s+\S+){0,2}?)(?:\s+(?:ah|aa|a))?\s+" + Verb + @"\s+(?:" + PannuHeard + "|" + Venum + ")$", Opt)]
    private static partial Regex DoItHeard();

    // "chrome ah close": the object marker before the English verb.
    [GeneratedRegex(@"\s+(?:ah|aa)\s+(?=\S+$)", Opt)]
    private static partial Regex ObjectMarker();

    // The recognizer's punctuation around the sentence: "Notepad open pane…", "\"chrome close pannu.\"".
    [GeneratedRegex(@"^[\s""'“‘]+|[\s.!?,;:…""'”’]+$")]
    private static partial Regex OuterPunctuation();

    /// <summary>The English for a Tanglish command, or null when the sentence is not one (plain English is always null).</summary>
    public static string? Rewrite(string said)
    {
        var text = OuterPunctuation().Replace(said, "");
        // A message, typing or a call carries its own words, which may be Tamil: "text amma on whatsapp paatu podu" is a message.
        if (CarriesWords().IsMatch(text)) return null;
        if (Match(MessageThenWords(), text) is { } m1 && !BothWeak(m1)) return $"message {m1.Groups["c"].Value} on whatsapp saying {m1.Groups["m"].Value.Trim()}";
        if (Match(WordsThenMessage(), text) is { } m2 && !BothWeak(m2)) return $"message {m2.Groups["c"].Value} on whatsapp saying {m2.Groups["m"].Value.Trim()}";
        if (Match(Call(), text) is { } c && !BothWeak(c)) return (c.Groups["v"].Success ? "video call " : "call ") + c.Groups["c"].Value;
        if (VolumeDown().IsMatch(text)) return "volume down";
        if (VolumeUp().IsMatch(text)) return "volume up";
        if (StopSong().IsMatch(text)) return "stop the music";
        if (Match(Search(), text) is { } s && (!Weak(s) || s.Groups["site"].Success || LooksLikeATarget(s.Groups["q"].Value, 4)))
            return "search for " + s.Groups["q"].Value.Trim();
        if (Match(Play(), text) is { } p && (!Weak(p) || PlausibleSong(p))) return PlayWhat(p);
        if (Match(OpenTamil(), text) is { } o && (!Weak(o) || LooksLikeATarget(o.Groups["t"].Value, 2))) return "open " + Target(o);
        if (Match(CloseTamil(), text) is { } k && (!Weak(k) || LooksLikeATarget(k.Groups["t"].Value, 2))) return "close " + Target(k);
        if (Match(DoIt(), text) is { } d) return ObjectMarker().Replace(d.Groups["x"].Value.Trim(), " ");
        if (Match(DoItHeard(), text) is { } h && LooksLikeATarget(h.Groups["t"].Value, 3)) return $"{Target(h)} {h.Groups["v"].Value}";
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

    /// <summary>A weak "podu" ("put", "pod") or "venum" plays only on an app ("spotify la believer put") or with a song word ("believer song put").</summary>
    private static bool PlausibleSong(Match p)
    {
        var q = p.Groups["q"].Value.Trim();
        return (p.Groups["app"].Success || EndsWithSongWord().IsMatch(q)) && LooksLikeATarget(q, 5);
    }

    private static bool Weak(Match m) => m.Groups["w"].Success;

    /// <summary>"ku" and the verb both heard as English ("remind tarun to message anoop about it"): not Tanglish.</summary>
    private static bool BothWeak(Match m) => m.Groups["w"].Success && m.Groups["k"].Success;

    private static string Target(Match m) => m.Groups["t"].Value.Trim().TrimEnd(',');

    /// <summary>
    /// Whether the words before a weak Tamil word can be an app or a song: a few words, none of them the little words of an English
    /// sentence ("the mood", "in a mood", "my pan") or the ones that go with "mood" ("good mood", "party mood").
    /// </summary>
    private static bool LooksLikeATarget(string words, int maxWords)
    {
        var parts = words.Trim().TrimEnd(',').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length is > 0 and var n && n <= maxWords && !parts.Any(w => EnglishWords.Contains(w.Trim(',', '.')));
    }

    private static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "my", "your", "his", "her", "its", "our", "their", "this", "that", "these", "those", "some", "any",
        "i", "i'm", "im", "we", "you", "he", "she", "they", "it", "me", "us", "them",
        "is", "was", "are", "were", "be", "been", "am", "do", "did", "does", "has", "have", "had", "will", "would", "can", "could",
        "in", "on", "of", "for", "with", "at", "by", "from", "into", "about", "not", "no", "what", "when", "where", "why", "how",
        "very", "so", "too", "just", "really", "such", "read", "study",
        "good", "bad", "great", "happy", "sad", "foul", "best", "worst", "party", "same", "weird", "festive", "holiday", "romantic",
        "chill", "sleepy", "lazy", "angry", "whole", "current", "new", "old", "hot", "cold", "frying", "dark", "light", "glass",
    };

    [GeneratedRegex(@"^(?:message|msg|text|send|tell|ask|let|type|write|dictate|call|ring|dial|video\s+call|whats\s?app(?!\s+" + La + @"\b))\b", Opt)]
    private static partial Regex CarriesWords();

    private static Match? Match(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
}
