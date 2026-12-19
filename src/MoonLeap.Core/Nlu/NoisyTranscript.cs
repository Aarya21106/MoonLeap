using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Repairs for what a noisy room does to a transcript: a word or two of background talk before the command ("yeah so play Believer"),
/// an echoed verb ("open open Spotify") and app names the recogniser splits up ("spot if I", "what's up"). Every repair is narrow on
/// purpose: a command that is not understood can be said again, a wrong one cannot be taken back.
/// </summary>
public static partial class NoisyTranscript
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The most words of noise before a command that are skipped ("hello hello open Chrome", "the okay open Spotify").</summary>
    public const int MaxJunkWords = 3;

    /// <summary>
    /// The only words that may be skipped before a command: fillers, acknowledgements and greetings, the kind a TV or a nearby talker
    /// adds. Anything else ("don't", "never", "why did you", "I told him to") changes what the command means, so it is never skipped.
    /// </summary>
    private static readonly HashSet<string> JunkWords = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "and", "so", "yeah", "yes", "yep", "yup", "okay", "ok", "oh", "hello", "hey", "hi", "well", "alright", "right",
        "like", "hmm", "mm", "huh", "um", "umm", "uh", "er", "ah", "now", "please", "pls",
    };

    /// <summary>
    /// The words a salvaged command may start with. Destructive verbs (force close, kill, terminate, end task, delete, shut down) are
    /// missing on purpose: those must be said cleanly from the start. "stop", "exit" and "end" mean quit, and are too common in talk;
    /// "tell" starts ordinary sentences said in a chat ("and tell your mom I said hi"), so it is missing too.
    /// </summary>
    // "call" and "video" are missing on purpose: a call rings someone, so it must be said cleanly from the start ("so call me when
    // you're free" in a chat is talk, not a call).
    private static readonly HashSet<string> CommandStarts = new(StringComparer.Ordinal)
    {
        "open", "launch", "start", "close", "quit", "play", "pause", "resume", "message", "msg", "text", "send",
        "search", "google", "type", "go", "switch", "minimize", "minimise", "maximize", "maximise", "restore", "next", "skip",
        "previous", "mute", "unmute", "volume", "show", "whatsapp",
    };

    /// <summary>"go" and "switch" start a command only as "go to" and "switch to"; "go back" or "go ahead" is not one.</summary>
    private static readonly HashSet<string> NeedsTo = new(StringComparer.Ordinal) { "go", "switch" };

    [GeneratedRegex(@"\S+")] private static partial Regex Word();

    private static string Bare(string word) => new(word.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// "the okay open Spotify": the rest of the utterance from each later word that starts a command, when everything before it is
    /// noise (at most <see cref="MaxJunkWords"/> words from <see cref="JunkWords"/>; "you know" and an echo like "hello hello" count as one).
    /// The rest keeps its words exactly as heard, so a message after the verb is not changed.
    /// </summary>
    public static IEnumerable<string> AfterJunk(string text)
    {
        var words = Word().Matches(text);
        int junk = 0;
        string previous = "";
        for (int i = 0; i < words.Count; i++)
        {
            var w = Bare(words[i].Value);
            var next = i + 1 < words.Count ? Bare(words[i + 1].Value) : "";
            if (i > 0 && CommandStarts.Contains(w) && (!NeedsTo.Contains(w) || next == "to"))
                yield return text[words[i].Index..];
            if (w == "you" && next == "know") { i++; junk++; }
            else if (w.Length == 0) continue;
            else if (JunkWords.Contains(w)) { if (w != previous) junk++; }
            else yield break;
            previous = w;
            if (junk > MaxJunkWords) yield break;
        }
    }

    /// <summary>The same verb said twice from an echo: "open open Spotify", "message, message Tarun ...", "play play Believer".</summary>
    [GeneratedRegex(@"^(?<v>open|launch|start|close|quit|play|pause|resume|message|msg|text|send|call|search|google|tell|show|next|skip|mute|unmute|minimi[sz]e|maximi[sz]e|go\s+to|switch\s+to|whats\s?app)(?:[\s,.!]+\k<v>\b)+", Opt)]
    private static partial Regex RepeatedVerb();

    public static string DedupeVerb(string text) => RepeatedVerb().Replace(text, "${v}", 1);

    // WhatsApp heard as "what's app", "watts app", "what sap", or (only where the app belongs) "what's up".
    private const string WhatsAppHeard = @"(?:what['’]s\s*app|watts?\s+app|what\s+sap|what['’]?s\s*up|whatsup)";
    private const string ViaApp = @"(?:on|via|through|over|in|using)";

    /// <summary>Hesitations and politeness that may come before the verb ("please open spot if I").</summary>
    private const string Lead = @"(?:(?:um+|uh+|er+m?|hmm+|ah+|please|pls|hey|hi|ok|okay|yo|can\s+you|could\s+you|would\s+you|will\s+you|just)[\s,]+)*";

    // "message Tarun on what's up", "text Mom on what's app saying ...": the app named after the person, before any words of the message.
    [GeneratedRegex(@"^(?<pre>" + Lead + @"(?:send|text|message|msg|tell|ask|let|call|ring|dial|video|chat|search|find|look\s+up|open|show|start|write|compose|draft)\b(?:(?!\b(?:saying|say|says|that|like)\b)[^,:;""“”])*?\s" + ViaApp + @"\s+)" + WhatsAppHeard + @"(?=\s|$|[,.:;!?])", Opt)]
    private static partial Regex WhatsAppAfterVia();

    // "go to what's up and message Tarun", "open what's app": the app named first.
    [GeneratedRegex(@"^(?<pre>" + Lead + @"(?:go\s+to|open(?:\s+up)?|launch|start|switch\s+to|bring\s+up|on|in|using|via|through)\s+(?:the\s+)?)" + WhatsAppHeard + @"(?=\s*$|\s*[,.;:!?]|\s+(?:and|then)\b)", Opt)]
    private static partial Regex WhatsAppFirst();

    // "what's up, message Tarun hi": the app named, then the message command. Not "what's up, text me when you're free": that is a greeting.
    [GeneratedRegex(@"^" + WhatsAppHeard + @"[\s,.:;]+(?=(?:message|msg|text|send)\s(?!(?:me|us|it|this|that|them|him|her)\b))", Opt)]
    private static partial Regex WhatsAppThenMessage();

    // Spotify heard as "spotty fy", "spot if I", "spot a fly", "Spotify's", only right after a verb or "on" and at the end of a clause.
    [GeneratedRegex(@"(?<pre>(?:^|\s)(?:open|launch|start|close|quit|go\s+to|switch\s+to|on|in|using|with|from|via)\s+)(?:spott?y\s*fy|spot\s+if\s+i|spot\s+a\s+fly|spot\s+ify|spot\s+i\s+fy|spotify['’]?s)(?=\s*$|\s*[,.;:!]|\s+(?:and|then)\b)", Opt)]
    private static partial Regex SpotifyHeard();

    [GeneratedRegex(@"^" + Lead + @"(?:open|launch|start|close|quit|go\s+to|switch\s+to|play|on|in|using|with)\b", Opt)]
    private static partial Regex StartsLikeAppCommand();

    [GeneratedRegex(@"whats\s?app", Opt)] private static partial Regex SaysWhatsApp();

    /// <summary>
    /// Puts back the app names a noisy recogniser splits up, only where an app name belongs: after the verb at the start ("open spot if I",
    /// "go to what's up and ..."), or as the app a message goes through ("message Tarun on what's up I'm late"). A message that already
    /// names WhatsApp is left alone, so "what's up" inside it stays the greeting.
    /// </summary>
    public static string RepairAppNames(string text)
    {
        if (!SaysWhatsApp().IsMatch(text))
        {
            text = WhatsAppThenMessage().Replace(text, "on WhatsApp, ", 1);
            text = WhatsAppFirst().Replace(text, "${pre}WhatsApp", 1);
            text = WhatsAppAfterVia().Replace(text, "${pre}WhatsApp", 1);
        }
        if (StartsLikeAppCommand().IsMatch(text)) text = SpotifyHeard().Replace(text, "${pre}Spotify");
        return text;
    }
}
