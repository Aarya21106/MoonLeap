using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Brain;

/// <summary>What the brain's reply came to. Command null means nothing usable; Reason says why (or "ok").</summary>
public sealed record RewriteResult(string? Command, string Reason);

/// <summary>
/// The "understand fallback": when the rules do not understand a sentence, a brain rewrites it into ONE line of MoonLeap's own
/// command language, which the normal rules then parse. The brain never acts by itself, and anything odd in its reply is dropped
/// (fail closed): only the first line, never a destructive word, and only a command the rules really know.
/// </summary>
public static partial class CommandRewriter
{
    /// <summary>The longest command accepted back; a real command is a short line.</summary>
    public const int MaxCommandLength = 200;

    private const int MaxSentenceLength = 500;
    private const int MaxAppLength = 80;

    // Identical bytes on every call, so providers can cache it. Each "- form = example" line must parse with IntentParser (tested).
    private const string SystemPrompt =
        "You turn what a user said into one command for MoonLeap, a Windows voice assistant. MoonLeap only understands these commands (form = example):\n"
        + "- open <app> = open Spotify\n"
        + "- close <app> = close Chrome\n"
        + "- minimize or maximize <app, or \"this window\"> = minimize this window\n"
        + "- go to desktop <number> = go to desktop 2\n"
        + "- show desktop = show desktop\n"
        + "- search chrome for <words> = search chrome for cheap flights\n"
        + "- message <name> on WhatsApp saying <text> = message Rahul on WhatsApp saying I am on my way\n"
        + "- open chat with <name> on WhatsApp = open chat with Mom on WhatsApp\n"
        + "- call <name> on WhatsApp = call Mom on WhatsApp\n"
        + "- play <song> on spotify, or on youtube = play Believer on spotify\n"
        + "- pause the music = pause the music\n"
        + "- next song = next song\n"
        + "- volume up, or volume down = volume up\n"
        + "- type <text> = type see you at 5\n"
        + "- open <folder> = open downloads\n"
        + "- open <Windows setting> settings = open bluetooth settings\n"
        + "- new tab, close tab, scroll down, go back, select all, copy, paste, undo, refresh, zoom in = scroll down\n"
        + "Rules: reply with exactly one line in this language, or the single word NONE if the request is not one of these or is unclear. "
        + "If the user corrects themselves (no, sorry, actually, I mean), use only the last version; if they take it back, reply NONE. "
        + "Never invent contact names, apps or songs that are not in the sentence. Translate broken English, slang, Tamil and Tanglish into this language, "
        + "keeping message text in the user's own words: \"spotify la believer podu\" -> play Believer on spotify; "
        + "\"amma ku whatsapp la message anuppu naan late ah varen\" -> message amma on WhatsApp saying naan late ah varen. "
        + "The app in front is context only, for this/it/here; never as the app to open or play on: "
        + "\"get the calculator up\" -> open calculator; \"throw on some taylor swift\" -> play taylor swift on spotify. "
        + "Statements, the past, small talk (\"the song was nice\") -> NONE. "
        + "Never output anything that force closes, kills, deletes, ends a task, shuts down or restarts: reply NONE.";

    private static readonly IReadOnlyList<string> Stop = ["\n"];

    /// <summary>The request to send: the fixed system prompt, then the sentence and the app in front on one line each.</summary>
    /// <summary>
    /// False for a sentence that says not to do something, or that takes itself back ("no no no", "message Mom, no wait"), or is talk (a question, the past, someone else: see Talk) ("don't open chrome", "no need to call him", Tamil "venam"): a small model
    /// tends to turn those into the opposite command, so they are never sent.
    /// </summary>
    public static bool WorthAsking(string transcript) => !Negation().IsMatch(transcript) && !MoonLeap.Core.Nlu.SelfCorrection.Cancels(transcript) && !MoonLeap.Core.Nlu.Talk.IsTalk(transcript);

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:don'?t|dont|do\s+not|never|not|no\s+need|nope|cancel|venam|vendam|vena|vendaam|venaam)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Negation();

    public static BrainRequest BuildRequest(string transcript, string? foregroundApp)
    {
        var sentence = OneLine(transcript, MaxSentenceLength);
        var app = OneLine(foregroundApp, MaxAppLength);
        var user = $"Sentence: {sentence}\nApp in front (only for this/it/here): {(app.Length > 0 ? app : "unknown")}";
        return new BrainRequest([new BrainMessage("system", SystemPrompt), new BrainMessage("user", user)], MaxTokens: 40, Temperature: 0, Stop: Stop);
    }

    /// <param name="isKnownCommand">Whether MoonLeap's own rules understand the line (the host runs it through IntentParser).</param>
    public static RewriteResult ParseReply(string reply, Func<string, bool> isKnownCommand)
    {
        ArgumentNullException.ThrowIfNull(isKnownCommand);
        if (string.IsNullOrWhiteSpace(reply)) return new(null, "the brain gave no reply");

        var text = OpeningFence().Replace(reply.Trim(), "");
        var line = FirstLine(text);
        line = Unwrap(line);
        line = CommandLabel().Replace(line, "");
        line = Unwrap(line);

        if (line.Length == 0) return new(null, "the brain gave no reply");
        if (None().IsMatch(line)) return new(null, "the brain did not find a command");
        if (line.Length > MaxCommandLength) return new(null, "the reply is too long to be a command");
        if (line.Any(char.IsControl)) return new(null, "the reply has odd characters");
        if (Destructive().IsMatch(line)) return new(null, "refused: destructive");
        // Every form in the prompt starts with one of these words; chatter ("Sure! I'll open Notepad") does not, however loosely the rules read it.
        if (!CommandStart().IsMatch(line) || !isKnownCommand(line)) return new(null, "not a command MoonLeap knows");
        return new(line, "ok");
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        return (end >= 0 ? text[..end] : text).Trim();
    }

    /// <summary>Strips backticks, bold stars and a pair of surrounding quotes (straight or curly), as models like to add them.</summary>
    private static string Unwrap(string line)
    {
        var s = line.Trim().Trim('`', '*').Trim();
        while (s.Length >= 2 && IsQuote(s[0]) && IsQuote(s[^1])) s = s[1..^1].Trim();
        return s;
    }

    private static bool IsQuote(char c) => c is '"' or '\'' or '“' or '”' or '‘' or '’';

    private static string OneLine(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        var s = sb.ToString();
        return s.Length > max ? s[..max].TrimEnd() : s;
    }

    [GeneratedRegex(@"^```[\w+-]*[ \t]*\r?\n", RegexOptions.CultureInvariant)]
    private static partial Regex OpeningFence();

    [GeneratedRegex(@"^(?:open|close|quit|minimi[sz]e|maximi[sz]e|restore|go|show|switch|move|search|google|message|send|call|video|play|pause|resume|next|previous|skip|volume|turn|mute|unmute|type|new|scroll|select|copy|paste|undo|redo|refresh|reload|zoom|press|swipe|save|page|back|forward)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommandStart();

    [GeneratedRegex(@"^command\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommandLabel();

    [GeneratedRegex(@"^\W*none\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex None();

    [GeneratedRegex(@"\b(?:force[\s-]*(?:close|quit|stop|kill)|kill(?:all)?|terminate|end[\s-]*(?:task|process)|delete|remove|erase|wipe|shut[\s-]*down|power[\s-]*off|restart|reboot|format|uninstall|del|rm|rmdir)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Destructive();
}
