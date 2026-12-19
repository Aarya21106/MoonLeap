using System.Text.RegularExpressions;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Agent;

/// <summary>What an utterance the rules did not understand is, as far as the brain fallback is concerned.</summary>
public enum TaskKind
{
    /// <summary>An order for the computer: it starts with a verb ("get the calculator up", "throw on some taylor swift") or ends with a Tanglish one.</summary>
    Task,
    /// <summary>Not clearly an order, but not clearly anything else either: a one-line rewrite may try it; the agent never starts on it.</summary>
    Unclear,
    /// <summary>A statement or something that already happened: "i opened chrome yesterday", "the song was nice", "my friend closed notepad".</summary>
    Statement,
    /// <summary>A question that is not a polite request: "did i close chrome", "what time is it".</summary>
    Question,
    /// <summary>"thanks", "hi", "nice", "lol".</summary>
    SmallTalk,
}

/// <param name="Reply">A few words for the notch when this is not a command.</param>
public sealed record TaskVerdict(TaskKind Kind, string Reply)
{
    /// <summary>The agent (which acts on the window in front) may start only on a clear order.</summary>
    public bool MayStartAgent => Kind == TaskKind.Task;

    /// <summary>A one-line rewrite may try an order or an unclear sentence, never a statement, question or small talk.</summary>
    public bool MayRewrite => Kind is TaskKind.Task or TaskKind.Unclear;
}

/// <summary>
/// Decides whether words the rules did not understand are an order for the computer at all, before any brain turns them into a command
/// or an agent acts on the window in front. Errs on the side of "not a command": a missed order costs the user a retry, while a statement
/// read as an order types or clicks in whatever app happens to be in front. Pure: no screen, no brain.
/// </summary>
public static partial class TaskIntentClassifier
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    public const string NotACommandReply = "Didn't catch a command";

    public static TaskVerdict Classify(string transcript)
    {
        var raw = (transcript ?? "").Trim().Replace('’', '\'').ToLowerInvariant();
        if (raw.Length == 0) return new(TaskKind.Unclear, NotACommandReply);

        var s = InstantCommands.Normalize(raw);
        s = WantTo().Replace(s, "").Trim();
        if (s.Length == 0) return new(TaskKind.Unclear, NotACommandReply);

        if (SmallTalk().Match(s) is { Success: true } talk)
            return new(TaskKind.SmallTalk, talk.Groups["thanks"].Success ? "You're welcome" : talk.Groups["hi"].Success ? "Hi! Say a command" : NotACommandReply);

        var first = FirstWord(s);
        // Tanglish puts the verb last ("spotify la believer podu") or mid-sentence ("amma ku whatsapp la message anuppu ...").
        if (TanglishVerb().IsMatch(raw)) return new(TaskKind.Task, "");
        if (Verbs.Contains(first)) return new(TaskKind.Task, "");
        if (QuestionStart().IsMatch(s) || raw.EndsWith('?')) return new(TaskKind.Question, NotACommandReply);
        if (Subjects.Contains(first) || PastWord().IsMatch(first)) return new(TaskKind.Statement, NotACommandReply);
        if (PastMarker().IsMatch(s)) return new(TaskKind.Statement, NotACommandReply);
        return new(TaskKind.Unclear, NotACommandReply);
    }

    /// <summary>
    /// Whether to ask "Do it in &lt;app&gt;?" before the agent acts on the window in front: true unless the words name that app or point at
    /// it ("this", "here", "it", "this window", "the page").
    /// </summary>
    /// <param name="frontApp">Names of the app in front (process name, display name); empty or null ones are ignored.</param>
    public static bool NeedsWindowConfirm(string transcript, params string?[] frontApp)
    {
        var said = " " + Words().Replace((transcript ?? "").ToLowerInvariant().Replace('’', '\''), " ").Trim() + " ";
        if (PointsHere().IsMatch(said)) return false;
        foreach (var name in frontApp)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var n = Words().Replace(name.ToLowerInvariant(), " ").Trim();
            if (n.Length < 3) continue;
            if (said.Contains(" " + n + " ", StringComparison.Ordinal)) return false;
            // "msedge" is "edge", "WINWORD" is "word": the end of a squashed process name, and the first word of a display name.
            foreach (var word in n.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word.Length >= 4 && said.Contains(" " + word + " ", StringComparison.Ordinal)) return false;
            if (Aliases.TryGetValue(n.Replace(" ", ""), out var alias) && said.Contains(" " + alias + " ", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static string FirstWord(string s)
    {
        int end = s.IndexOf(' ');
        return (end < 0 ? s : s[..end]).Trim(',', '.', '!', '?');
    }

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["msedge"] = "edge", ["winword"] = "word", ["excel"] = "excel", ["powerpnt"] = "powerpoint", ["code"] = "vs code",
        ["windowsterminal"] = "terminal", ["explorer"] = "file explorer", ["systemsettings"] = "settings", ["calculatorapp"] = "calculator",
    };

    // The verbs an order starts with, plain and slang. "take" covers "take a screenshot", "throw" covers "throw on some music".
    private static readonly HashSet<string> Verbs = new(StringComparer.Ordinal)
    {
        "open", "close", "quit", "exit", "launch", "start", "run", "load", "play", "pause", "resume", "stop", "skip", "next", "previous", "replay",
        "mute", "unmute", "turn", "set", "switch", "toggle", "enable", "disable", "go", "navigate", "visit", "show", "hide", "minimize", "minimise",
        "maximize", "maximise", "restore", "search", "google", "find", "look", "lookup", "type", "write", "enter", "fill", "send", "message", "text",
        "msg", "dm", "email", "mail", "reply", "forward", "call", "ring", "dial", "facetime", "take", "capture", "screenshot", "snip", "record",
        "click", "press", "hit", "tap", "push", "select", "highlight", "copy", "paste", "cut", "undo", "redo", "save", "scroll", "zoom", "refresh",
        "reload", "create", "make", "add", "new", "rename", "move", "drag", "drop", "put", "pop", "throw", "chuck", "blast", "crank", "queue",
        "shuffle", "loop", "repeat", "get", "grab", "fetch", "bring", "pull", "fire", "boot", "kill", "lower", "raise", "increase", "decrease",
        "reduce", "boost", "check", "read", "tell", "change", "sign", "log", "download", "upload", "install", "update", "empty", "clear", "erase",
        "fix", "connect", "disconnect", "pair", "book", "schedule", "remind", "translate", "calculate", "compute", "convert", "sort", "organize",
        "organise", "pin", "unpin", "lock", "print", "share", "attach", "insert", "delete", "remove", "bookmark", "subscribe",
        "dim", "brighten", "join", "leave", "accept", "decline", "answer", "hang", "submit", "confirm", "cancel", "choose", "pick", "summarize",
        "summarise", "explain", "draft", "compose", "watch", "listen", "browse", "jump", "flip", "swap", "split", "snap", "dock",
        "expand", "collapse", "teach",
    };

    // A sentence that starts with who did something is about something, not an order: "my friend closed notepad", "the song was nice".
    private static readonly HashSet<string> Subjects = new(StringComparer.Ordinal)
    {
        "i", "i'm", "im", "i've", "ive", "i'd", "i'll", "me", "we", "we're", "we've", "you", "you're", "youre", "he", "he's", "she", "she's",
        "they", "they're", "it", "it's", "its", "my", "our", "your", "his", "her", "their", "the", "this", "that", "that's", "thats", "these",
        "those", "there", "there's", "someone", "somebody", "everyone", "everybody", "nobody", "noone", "mom", "dad", "amma", "appa", "friend",
        "a", "an", "today", "yesterday", "earlier", "last", "so", "and", "but", "because", "maybe", "probably", "actually", "honestly", "wow",
        "oh", "just",
    };

    // "i want to open chrome", "i need to send this": the order follows.
    [GeneratedRegex(@"^(?:i\s+(?:want|need|would\s+like|wanna|'d\s+like|gotta|have)\s+(?:to\s+)?|i'd\s+like\s+to\s+|help\s+me\s+(?:to\s+)?)", Opt)]
    private static partial Regex WantTo();

    [GeneratedRegex(@"^(?:(?<thanks>thanks?|thank\s+you|thank\s+u|thx|ty|cheers)(?:\s+(?:so\s+much|a\s+lot|man|bro|buddy|moon))?|(?<hi>hi|hello|hey|yo|good\s+(?:morning|afternoon|evening|night))(?:\s+(?:there|moon|moonleap))?|ok(?:ay)?|cool|nice|great|awesome|wow|lol|haha+|hmm+|yes|yeah|yep|no|nope|good\s+job|well\s+done|bye|goodbye|see\s+you|how\s+are\s+you|what'?s\s+up|sup|never\s*mind|nevermind|sorry|oops)(?:\s+(?:then|again|too))?$", Opt)]
    private static partial Regex SmallTalk();

    [GeneratedRegex(@"^(?:did|do|does|didn't|don't|doesn't|was|were|wasn't|is|isn't|are|aren't|am|have|has|had|haven't|should|shall|why|what|what's|whats|when|where|who|whose|which|how)\b", Opt)]
    private static partial Regex QuestionStart();

    // "opened", "closed", "played": a past tense, not an order (none of the verbs above ends in "ed" on its own).
    [GeneratedRegex(@"^[a-z]{3,}ed$", Opt)]
    private static partial Regex PastWord();

    [GeneratedRegex(@"\b(?:yesterday|last\s+(?:night|week|time)|ago|earlier\s+today|was|were)\b", Opt)]
    private static partial Regex PastMarker();

    [GeneratedRegex(@"\b(?:pann\w*|panni|podu\w*|potu|pottu|anupp\w*|kodu\w*|kudu|moodu\w*|thira\w*|thoranthu|niruthu\w*|nirutt\w*|thedu\w*|kaattu|kaatu|paaru|play\s+pannu)\b", Opt)]
    private static partial Regex TanglishVerb();

    [GeneratedRegex(@"\s(?:this|here|it|that|these|this\s+window|this\s+app|this\s+page|the\s+page|this\s+tab|current\s+window|in\s+front)\s", Opt)]
    private static partial Regex PointsHere();

    [GeneratedRegex(@"[^a-z0-9']+", Opt)]
    private static partial Regex Words();
}
