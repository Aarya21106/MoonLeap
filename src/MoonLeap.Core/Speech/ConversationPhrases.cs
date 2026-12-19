using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoonLeap.Core.Brain;

namespace MoonLeap.Core.Speech;

/// <summary>
/// The words of a "Hey Moon" conversation that need no brain: goodbyes (English and Tanglish), and the small talk answered on the spot
/// (hello, how are you, thanks, the time and date). Also builds the short brain request for everything else and cleans its reply for
/// the voice.
/// </summary>
public static partial class ConversationPhrases
{
    // Said around a goodbye without changing it: "ok bye", "thanks, that's all", "seri bye", "bye moon".
    private static readonly HashSet<string> Fillers =
    [
        "ok", "okay", "k", "alright", "all", "right", "fine", "cool", "great", "good", "thanks", "thank", "you", "thankyou", "so", "then", "now",
        "for", "now", "moon", "moonleap", "leap", "hey", "hi", "seri", "sari", "sariya", "ok-va", "da", "di", "ma", "bro", "dude", "buddy",
        "please", "just", "yeah", "yes", "yep", "and", "that", "it", "nandri", "romba", "na", "nanba", "machi",
    ];

    // The whole goodbye once fillers are gone. Multi-word ones are matched as phrases first.
    private static readonly string[] GoodbyePhrases =
    [
        "that's all", "that is all", "thats all", "that will be all", "that'll be all", "go to sleep", "go sleep", "stop listening",
        "you can sleep", "you can stop", "sleep now", "good night", "see you", "see you later", "see ya", "talk later", "talk to you later",
        "bye bye", "nothing else", "that's it", "thats it", "that is it", "i'm done", "im done", "i am done", "we're done", "we are done",
        "stop", "be quiet", "shut up", "dismiss", "goodbye", "good bye", "bye", "byee", "byeee", "later", "cya", "ta ta", "tata",
        // Tanglish: "podhum" / "pothum" = enough, "mudinjuthu" = finished, "poitu vaa" = go and come back.
        "podhum", "pothum", "podum", "pothumda", "podhumda", "mudinjuthu", "mudinjidhu", "poitu vaa", "poittu vaa", "poitu va", "seri bye",
    ];

    /// <summary>
    /// True when the utterance is only a goodbye: "bye", "ok thanks bye", "that's all", "go to sleep", "stop listening", "seri bye",
    /// "podhum". A goodbye inside a command ("say bye to Ravi on WhatsApp", "stop the music") is not one.
    /// </summary>
    public static bool IsGoodbye(string? text)
    {
        var said = Normalize(text);
        if (said.Length == 0 || said.Length > 60) return false;
        foreach (var phrase in GoodbyePhrases.OrderByDescending(p => p.Length))
            said = Regex.Replace(said, $@"(?<![\w']){Regex.Escape(phrase)}(?![\w'])", " \u0001 ");
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool sawGoodbye = false;
        foreach (var w in words)
        {
            if (w == "\u0001") { sawGoodbye = true; continue; }
            if (!Fillers.Contains(w)) return false;
        }
        return sawGoodbye;
    }

    /// <summary>
    /// Small talk answered at once on this PC, without a brain: greetings, "how are you", thanks, "what time is it", "what's the date".
    /// Null for anything else.
    /// </summary>
    public static string? LocalReply(string? text, DateTime now)
    {
        var said = Normalize(text);
        if (said.Length == 0) return null;
        // The wake phrase said again at the start of a follow-up ("hey moon, what time is it") does not change the question.
        said = Regex.Replace(said, @"^(?:(?:hey|hi|ok|okay)\s+)?moon(?:\s*leap)?\s+", "").Trim();
        if (said.Length == 0) return "Yes? I'm listening.";

        if (TimeQuestion().IsMatch(said)) return "It's " + now.ToString("h:mm tt", CultureInfo.InvariantCulture) + ".";
        if (DateQuestion().IsMatch(said)) return "It's " + now.ToString("dddd, MMMM d", CultureInfo.InvariantCulture) + ".";
        if (DayQuestion().IsMatch(said)) return "It's " + now.ToString("dddd", CultureInfo.InvariantCulture) + ".";

        bool greeting = Greeting().IsMatch(said);
        bool howAreYou = HowAreYou().IsMatch(said);
        var rest = HowAreYou().Replace(Greeting().Replace(said, " "), " ").Trim();
        if (rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => !Fillers.Contains(w) && w is not ("there" or "doing" or "today")))
            return null; // more than small talk
        if (howAreYou) return "I'm doing great, thanks for asking! What can I do for you?";
        if (greeting) return now.Hour switch
        {
            < 5 => "Hey! You're up late. What can I do for you?",
            < 12 => "Good morning! What can I do for you?",
            < 17 => "Hey there! What can I do for you?",
            _ => "Good evening! What can I do for you?",
        };
        if (Thanks().IsMatch(said)) return "You're welcome!";
        return null;
    }

    /// <summary>
    /// The brain request for a conversational reply: a friendly, short, spoken answer, with the last turns so follow-ups make sense. Few
    /// tokens out, so even a small local model answers in about a second.
    /// </summary>
    public static BrainRequest BuildRequest(IReadOnlyList<ConversationTurn> turns, string said, DateTime now)
    {
        var system = "You are Moon, the voice of MoonLeap, a friendly assistant on the user's Windows PC. You are talking out loud. "
            + "Reply in one or two short, warm, natural sentences, like a helpful friend. No lists, no markdown, no emojis, no links. "
            + "If you do not know something current (news, weather, prices), say so briefly. "
            + "The user may mix Tamil words in English letters (Tanglish); answer in simple English. "
            + "Now: " + now.ToString("dddd d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture) + ".";
        var messages = new List<BrainMessage> { new("system", system) };
        var history = turns.ToList();
        // The last user turn is normally what was just said: send it once, as the question.
        if (history.Count > 0 && history[^1].FromUser && string.Equals(history[^1].Text, said.Trim(), StringComparison.Ordinal)) history.RemoveAt(history.Count - 1);
        foreach (var t in history.TakeLast(ConversationSession.MaxTurns))
            messages.Add(new(t.FromUser ? "user" : "assistant", Clip(t.Text, 300)));
        messages.Add(new("user", Clip(said.Trim(), 500)));
        return new BrainRequest(messages, MaxTokens: 90, Temperature: 0.6);
    }

    /// <summary>
    /// A brain's reply made fit to be read aloud: markdown, emojis and stray quotes removed, at most two sentences and
    /// <paramref name="maxChars"/> characters. Empty when nothing is left.
    /// </summary>
    public static string CleanForSpeech(string? reply, int maxChars = 280)
    {
        if (string.IsNullOrWhiteSpace(reply)) return "";
        var t = ThinkBlock().Replace(reply, " ");
        t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1");       // [text](link)
        t = Regex.Replace(t, @"https?://\S+", "");
        t = Regex.Replace(t, @"[*_`#>~|]+", "");
        t = Regex.Replace(t, @"^\s*(?:[-•]|\d+[.)])\s+", "", RegexOptions.Multiline);
        var sb = new StringBuilder(t.Length);
        foreach (var rune in t.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            if (cat is UnicodeCategory.OtherSymbol or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse) continue; // emojis
            if (rune.Value is 0xFE0F or 0x200D) continue;
            sb.Append(rune.ToString());
        }
        t = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        if (Regex.Match(t, @"^(?:Moon|Assistant|MoonLeap)\s*:\s*", RegexOptions.IgnoreCase) is { Success: true } who) t = t[who.Length..];
        t = t.Trim().Trim('"', '\'', '“', '”').Trim();
        var sentences = Regex.Matches(t, @"[^.!?]+(?:[.!?]+|$)").Select(m => m.Value.Trim()).Where(s => s.Length > 0).Take(2);
        t = string.Join(' ', sentences).Trim();
        if (t.Length > maxChars)
        {
            var cut = t.LastIndexOf(' ', maxChars);
            t = (cut > maxChars / 2 ? t[..cut] : t[..maxChars]).TrimEnd(',', ';', ':', ' ') + ".";
        }
        return t;
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = text.ToLowerInvariant().Replace('’', '\'');
        t = Regex.Replace(t, @"[^\w'\s-]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    [GeneratedRegex(@"(?<![\w'])(?:hi|hello|hey|hiya|yo|vanakkam|good (?:morning|afternoon|evening)|hey there|hi there|hello there)(?![\w'])")]
    private static partial Regex Greeting();

    [GeneratedRegex(@"(?<![\w'])(?:how (?:are|r) (?:you|u)(?: doing)?(?: today)?|how's it going|how is it going|how are things|how do you do|what's up|whats up|sup|epdi irukka|eppadi irukka|epdi iruka|eppadi iruka|how you doing)(?![\w'])")]
    private static partial Regex HowAreYou();

    [GeneratedRegex(@"^(?:ok(?:ay)? )?(?:thanks|thank you|thank u|thx|nandri|cheers)(?: (?:a lot|so much|very much|moon|da|bro|machi))*$")]
    private static partial Regex Thanks();

    [GeneratedRegex(@"^(?:(?:can you )?(?:tell me )?)?(?:what(?:'s| is) the time|what time is it|time (?:now|please)|what's the time now|current time|mani enna|time enna)(?: now| please| right now)?$")]
    private static partial Regex TimeQuestion();

    [GeneratedRegex(@"^(?:(?:can you )?(?:tell me )?)?(?:what(?:'s| is) (?:the |today's )?date(?: today)?|today's date|what date is it(?: today)?|date (?:today|please))$")]
    private static partial Regex DateQuestion();

    [GeneratedRegex(@"^(?:what day is (?:it|today)(?: today)?|what's the day today|which day is (?:it|today))$")]
    private static partial Regex DayQuestion();

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
