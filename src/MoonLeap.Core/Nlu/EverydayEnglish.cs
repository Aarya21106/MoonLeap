using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Everyday, imperfect English turned into the plain forms the parser already reads: "can u please open chrome for me" is
/// "open chrome", "notepad open" is "open notepad", "i want to listen believer" is "play believer", "make a whatsapp call to tarun"
/// is "call tarun", "send tarun a message i'm late" is "message tarun saying i'm late". Used only when the sentence as said is not
/// understood, so nothing that already works changes.
/// </summary>
/// <remarks>
/// Every rule is anchored to the whole sentence, so a sentence that merely contains a command word ("i opened the notepad yesterday",
/// "the shop is open", "why is chrome so slow") never matches. Only wrappers are removed (politeness, "i want to", "help me", "bro");
/// a negation ("don't", "never"), a question word or a statement about someone else is never removed, so it can never become a command.
/// The words of a message are kept exactly as said.
/// </remarks>
public static partial class EverydayEnglish
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Somebody to call or message, never a pronoun: "give me a call", "tell him".</summary>
    private const string NotPronoun = @"(?!(?:me|us|him|her|them|you|u|it|everyone|everybody|someone|somebody|my|your|the|a|an)\b)";
    private const string OnWhatsApp = @"(?:on|in|via|through|over|using)\s+whats\s?app";
    private const string OnPlayer = @"(?<app>\s+(?:on|in)\s+(?:spotify|you\s?tube))?";

    // Wrappers before the command, removed one after another: "hey bro can u please just open chrome".
    [GeneratedRegex(@"^(?:um+|uh+|er+m?|hmm+|ah+|hey|hi|hello|ok|okay|yo|oi|moon\s?leap|moon|bro|brother|dude|buddy|boss|machan|machi|dear|please|pls|plz|plez|kindly|just|simply|quickly|first|now|go\s+ahead\s+and|go\s+and|(?:can|could)\s+i\s+ask\s+you\s+to|(?:can|could|would|will)\s+(?:you|u|ya)|help\s+me(?:\s+to)?|try\s+(?:and|to)|i\s+(?:want|need|would\s+like|wanna|['’]?d\s+like)\s+(?:you|u)\s+to)(?:[\s,.!]+|$)", Opt)]
    private static partial Regex Lead();

    // "i want to", "let me": the user wants something. Remembered, since "i want to listen believer" plays but "listen carefully" does not.
    [GeneratedRegex(@"^(?:i\s+(?:want|need|would\s+like|['’]?d\s+like|wish)\s+to|i\s+wanna|wanna|want\s+to|need\s+to|let\s+me|let['’]?s|let\s+us|(?:can|could|may)\s+i)(?:[\s,]+|$)", Opt)]
    private static partial Regex Desire();

    // Fillers after the command: "open notepad na", "close chrome for me bro", "open spotify right now please".
    [GeneratedRegex(@"(?:[\s,]+(?:please|pls|plz|for\s+me|now|right\s+now|na|naa|bro|da|yaar|yar|dude|buddy|boss|fast|quickly|immediately|asap|ok|okay|thanks|thank\s+you|ya))+$", Opt)]
    private static partial Regex Tail();

    [GeneratedRegex(@"^(?:don['’]?t|dont|do\s+not|never|not|no\s+need|didn['’]?t|did\s+not|i\s+(?:don['’]?t|do\s+not|didn['’]?t|never))\b", Opt)]
    private static partial Regex Negated();

    // Destructive commands are never produced by a rewrite: they must be said cleanly.
    [GeneratedRegex(@"^(?:force\s+(?:close|quit)|kill|terminate|end\s+task|delete|remove|shut\s+down|restart|log\s+off|sign\s+out)\b", Opt)]
    private static partial Regex Destructive();

    // The verbs a plain command starts with, once the wrappers are gone ("help me open notepad"). Typing is missing on purpose:
    // "i want to type faster" or "i want to write a letter" is talk, and typing puts words into whatever window is in front.
    [GeneratedRegex(@"^(?:open|close|quit|launch|minimi[sz]e|maximi[sz]e|restore|play|pause|resume|stop|skip|next|previous|mute|unmute|message|msg|text|send|tell|call|video\s+call|ring|dial|phone|search|google|look\s+up|go\s+to|switch\s+to|show|make|put|turn|increase|decrease|reduce|lower|raise|change|whats\s?app|full\s*screen|volume|bring\s+up)\b", Opt)]
    private static partial Regex ImperativeStart();

    // The words after these verbs are a message or a search: fillers at the end belong to them ("send tarun hi da").
    [GeneratedRegex(@"^(?:message|msg|text|send|tell|whats\s?app|search|google|look\s+up)\b", Opt)]
    private static partial Regex KeepsItsWords();

    [GeneratedRegex(@"\b(?:song|songs|track|music|album|playlist|paatu|pattu|spotify|you\s?tube)\b", Opt)]
    private static partial Regex MusicWord();

    // 1. Messages, read on the sentence with its last words intact.

    // "send message tarun hi", "send whatsapp message tarun hi": the "to" left out.
    [GeneratedRegex(@"^send\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|msg|text)\s+(?!(?:to|for|on|in|via|saying|say|that)\b)(?<rest>\S.*)$", Opt)]
    private static partial Regex SendMessageNoTo();

    // "send tarun a message i'm late", "send tarun message the cab is here": the word "message" marks where the name ends.
    [GeneratedRegex(@"^send\s+" + NotPronoun + @"(?!(?:this|that|message|msg|text|whats\s?app)\b)(?<c>[^\s,]+(?:\s+[^\s,]+)??)\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|msg|text)[,:]?\s+(?!(?:saying|say|says|that|on|in|via|to|for)\b)(?<m>\S.*)$", Opt)]
    private static partial Regex SendNameMessage();

    // "whatsapp message to amma that i will come late"
    [GeneratedRegex(@"^whats\s?app\s+(?:message|msg|text)\s+(?:to\s+)?(?<rest>\S.*)$", Opt)]
    private static partial Regex WhatsAppMessageTo();

    // "tell tarun on whatsapp i'm late"
    [GeneratedRegex(@"^(?:tell|inform)\s+" + NotPronoun + @"(?<c>[^\s,]+(?:\s+[^\s,]+)?)\s+" + OnWhatsApp + @"[,:]?\s+(?<m>\S.*)$", Opt)]
    private static partial Regex TellOnWhatsApp();

    // "tell tarun i'm late on whatsapp"
    [GeneratedRegex(@"^(?:tell|inform)\s+" + NotPronoun + @"(?<rest>\S.*?)\s+" + OnWhatsApp + @"$", Opt)]
    private static partial Regex TellThenOnWhatsApp();

    // "inform tarun that the meeting is cancelled"
    [GeneratedRegex(@"^inform\s+" + NotPronoun + @"(?<rest>\S.*)$", Opt)]
    private static partial Regex Inform();

    // "say hi to tarun on whatsapp"
    [GeneratedRegex(@"^say\s+(?<m>\S.*?)\s+to\s+" + NotPronoun + @"(?<c>\S.*?)\s+" + OnWhatsApp + @"$", Opt)]
    private static partial Regex SayToOnWhatsApp();

    // "send tarun hi on whatsapp" (with no "to"; "send hi to tarun on whatsapp" is already understood)
    [GeneratedRegex(@"^send\s+" + NotPronoun + @"(?!(?:an?\s+)?(?:whats\s?app\s+)?(?:message|msg|text)\b)(?<rest>\S+\s+\S.*?)\s+" + OnWhatsApp + @"$", Opt)]
    private static partial Regex SendOnWhatsApp();

    // 2. Calls. A call is always confirmed before it rings, and never to a pronoun.

    // "make a whatsapp call to tarun", "make a video call to amma", "put a call to amma", "give a call to tarun"
    [GeneratedRegex(@"^(?:make|do|put|place|give|start)\s+(?:an?\s+|one\s+)?(?:whats\s?app\s+)?(?<v>video\s+|voice\s+|audio\s+)?(?:whats\s?app\s+)?call\s+(?:to|with|for)\s+" + NotPronoun + @"(?<c>\S.*?)(?:\s+" + OnWhatsApp + @")?$", Opt)]
    private static partial Regex MakeCallTo();

    // "give tarun a call"
    [GeneratedRegex(@"^give\s+" + NotPronoun + @"(?<c>\S+(?:\s+\S+)?)\s+an?\s+(?<v>video\s+)?(?:whats\s?app\s+)?call(?:\s+" + OnWhatsApp + @")?$", Opt)]
    private static partial Regex GiveCall();

    // 3. Music

    // "listen to believer song", "hear believer" (after "i want to"); a pronoun is never a song ("listen to me", "hear your voice").
    [GeneratedRegex(@"^(?:listen|hear)\s+(?:to\s+)?(?:the\s+)?(?!(?:me|us|him|her|them|you|u|it|that|this|carefully|properly|closely|again|up|out|now|more)$)(?!(?:me|us|him|her|them|you|u|your|my|his|their|our|people|someone|somebody)\b)(?<q>\S.*)$", Opt)]
    private static partial Regex Listen();

    // "put believer song", "put some music", "put a song on spotify". Not "put spotify on": no song named.
    [GeneratedRegex(@"^put\s+(?:on\s+)?(?<q>(?:\S.*\s)?(?:song|songs|track|music))" + OnPlayer + "$", Opt)]
    private static partial Regex PutSong();

    // "song believer play", "believer song play in spotify", "believer play on spotify"
    [GeneratedRegex(@"^(?:the\s+)?(?:song|track)\s+(?<q>\S.*?)\s+play" + OnPlayer + "$", Opt)]
    private static partial Regex SongNameThenPlay();
    [GeneratedRegex(@"^(?<q>\S.*?\s+(?:song|track))\s+play" + OnPlayer + "$", Opt)]
    private static partial Regex NameSongThenPlay();
    [GeneratedRegex(@"^(?<q>\S.*?)\s+play\s+(?:on|in)\s+(?<a>spotify|you\s?tube)$", Opt)]
    private static partial Regex NameThenPlayOnPlayer();

    // 4. App and window commands with the verb last: "notepad open", "spotify quit", "bluetooth settings open".
    [GeneratedRegex(@"^(?:the\s+)?(?<t>\S.*?)\s+(?<v>open|close|quit|launch|minimi[sz]e|maximi[sz]e|restore)$", Opt)]
    private static partial Regex VerbLast();

    /// <summary>Words that make "X open" a statement or a question, not a command: "chrome is open", "keep the door open".</summary>
    private static readonly HashSet<string> NotATarget = new(StringComparer.OrdinalIgnoreCase)
    {
        "is", "are", "was", "were", "am", "be", "been", "being", "its", "it's", "i", "we", "you", "he", "she", "they", "my", "your", "his", "our", "their",
        "not", "never", "dont", "don't", "didnt", "didn't", "will", "would", "can", "could", "should", "must", "shall", "has", "have", "had", "do", "does",
        "did", "why", "what", "when", "where", "who", "whom", "which", "how", "keep", "kept", "leave", "left", "let", "still", "already", "always", "very",
        "too", "also", "college", "school", "office", "bank", "hospital", "class", "exam", "road", "mall", "theatre", "temple", "restaurant", "hotel",
        "park", "station", "company", "door", "doors", "gate", "shop", "store", "market", "eyes", "eye", "mouth", "book", "account", "box", "bottle", "tap", "if", "whether",
    };

    // "small the window", "big the window": an adjective used as the verb.
    [GeneratedRegex(@"^(?<v>small|smaller|big|bigger|large)\s+(?<t>(?:the|this)\s+window|window|this|it|that)$", Opt)]
    private static partial Regex SizeWord();

    // 5. Search

    // "find cricket score on google", "check cricket score on google", "cats video search in chrome"
    [GeneratedRegex(@"^(?:find|check|search|look\s+up|look\s+for|google)\s+(?:for\s+|about\s+)?(?<q>\S.*?)\s+(?:on|in|using|from|with)\s+(?:google(?:\s+chrome)?|chrome|the\s+internet|internet|the\s+web|web)$|^(?<q>\S.*?)\s+search\s+(?:on|in)\s+(?:google|chrome)$", Opt)]
    private static partial Regex SearchOnGoogle();

    [GeneratedRegex(@"^(?:find|check)\s+(?:on|in)\s+(?:google|the\s+internet|internet)\s+(?:for\s+|about\s+)?(?<q>\S.*)$", Opt)]
    private static partial Regex FindOnGoogle();


    // "i want to open a bank account": "a", "some" or "my" before the thing means it is not an app's name.
    [GeneratedRegex(@"^(?:open|close|quit|launch)\s+(?:a|an|some|my|your|our|his|her|their)\b", Opt)]
    private static partial Regex SomethingNotAnApp();

    [GeneratedRegex(@"[.!?,;:]+$")] private static partial Regex TrailingPunctuation();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>
    /// The plain command an everyday sentence means, in words the parser reads; null when it is not a command, or when nothing was
    /// changed (then the parser already said all it can). The words of a message keep their casing.
    /// </summary>
    public static string? Rewrite(string transcript)
    {
        var said = Tidy(transcript);
        if (said.Length == 0) return null;
        var text = TanglishRules.Rewrite(said) ?? said;
        bool tamil = !ReferenceEquals(text, said);

        var (head, wanted) = StripLead(text);
        if (head.Length == 0 || Negated().IsMatch(head)) return null;
        var core = Tail().Replace(head, "").Trim();
        if (core.Length == 0) return null;

        // "i want to play cricket" or "let's play a game" is not music; "i want to play believer song" is.
        if (wanted && core.StartsWith("play ", StringComparison.OrdinalIgnoreCase) && !MusicWord().IsMatch(core)) return null;

        var plain = Message(head) ?? Call(core) ?? Music(core, wanted) ?? AppOrWindow(core) ?? Search(core);
        // Wrappers removed ("help me open notepad") and what is left starts like a command; or a Tanglish command, already in English.
        if (plain is null && (tamil || (head != text || core != head) && ImperativeStart().IsMatch(core)))
            plain = KeepsItsWords().IsMatch(head) ? head : core;
        if (plain is null || Destructive().IsMatch(plain) || SomethingNotAnApp().IsMatch(plain)) return null;
        return string.Equals(plain, said, StringComparison.OrdinalIgnoreCase) ? null : plain;
    }

    /// <summary>Whether the sentence is a Tanglish command ("chrome close pannu"). Those are read in their English form first, since the
    /// English rules can misread the Tamil words ("google la weather search pannu" is not a search for "la weather search pannu").</summary>
    public static bool IsTanglish(string transcript) => TanglishRules.Rewrite(Tidy(transcript)) is not null;

    private static string Tidy(string transcript) => Spaces().Replace(TrailingPunctuation().Replace(transcript.Trim(), ""), " ").Trim();

    private static (string Head, bool Wanted) StripLead(string text)
    {
        bool wanted = false;
        for (int i = 0; i < 8; i++)
        {
            var next = Lead().Replace(text, "", 1).TrimStart();
            if (next == text)
            {
                next = Desire().Replace(text, "", 1).TrimStart();
                if (next != text) wanted = true;
            }
            if (next == text) break;
            text = next;
        }
        return (text, wanted);
    }

    private static Match? M(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
    private static string G(Match m, string group) => m.Groups[group].Value.Trim();

    private static string? Message(string head)
    {
        if (M(SendMessageNoTo(), head) is { } a) return "send a message to " + G(a, "rest");
        if (M(SendNameMessage(), head) is { } b) return $"message {G(b, "c")} saying {G(b, "m")}";
        if (M(WhatsAppMessageTo(), head) is { } c) return "send a whatsapp message to " + G(c, "rest");
        if (M(TellOnWhatsApp(), head) is { } d) return $"message {G(d, "c")} on whatsapp {G(d, "m")}";
        if (M(TellThenOnWhatsApp(), head) is { } e) return $"message {G(e, "rest")} on whatsapp";
        if (M(Inform(), head) is { } f) return "tell " + G(f, "rest");
        if (M(SayToOnWhatsApp(), head) is { } g) return $"send {G(g, "m")} to {G(g, "c")} on whatsapp";
        if (M(SendOnWhatsApp(), head) is { } h && !h.Groups["rest"].Value.Contains(" to ", StringComparison.OrdinalIgnoreCase)) return $"message {G(h, "rest")} on whatsapp";
        return null;
    }

    private static string? Call(string core)
    {
        if ((M(MakeCallTo(), core) ?? M(GiveCall(), core)) is not { } m) return null;
        return (m.Groups["v"].Value.Trim().Equals("video", StringComparison.OrdinalIgnoreCase) ? "video call " : "call ") + G(m, "c");
    }

    private static string? Music(string core, bool wanted)
    {
        if (M(Listen(), core) is { } l && (wanted || MusicWord().IsMatch(l.Groups["q"].Value))) return "play " + G(l, "q");
        if (M(PutSong(), core) is { } p) return "play " + G(p, "q") + p.Groups["app"].Value;
        if (M(SongNameThenPlay(), core) is { } s) return "play the song " + G(s, "q") + s.Groups["app"].Value;
        if (M(NameSongThenPlay(), core) is { } n) return "play " + G(n, "q") + n.Groups["app"].Value;
        if (M(NameThenPlayOnPlayer(), core) is { } o) return $"play {G(o, "q")} on {G(o, "a")}";
        return null;
    }

    private static string? AppOrWindow(string core)
    {
        if (M(SizeWord(), core) is { } z)
            return $"make {G(z, "t")} {(z.Groups["v"].Value.StartsWith("small", StringComparison.OrdinalIgnoreCase) ? "smaller" : "bigger")}";
        if (M(VerbLast(), core) is not { } m) return null;
        var target = G(m, "t");
        var words = target.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 4 || words.Any(NotATarget.Contains) || ImperativeStart().IsMatch(target)) return null;
        return $"{m.Groups["v"].Value.ToLowerInvariant()} {target}";
    }

    private static string? Search(string core) =>
        (M(SearchOnGoogle(), core) ?? M(FindOnGoogle(), core)) is { } m ? "search for " + G(m, "q") : null;

}
