using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

public abstract record Intent;
public sealed record AppIntent(ParsedCommand Command) : Intent;
public sealed record WebSearchIntent(string Query) : Intent;
public sealed record WhatsAppMessageIntent(string Contact, string Text) : Intent;
public sealed record WhatsAppChatIntent(string Contact) : Intent;
public sealed record WhatsAppSearchIntent(string Query) : Intent;
/// <summary>A group (or anyone without a saved number) found by name in WhatsApp's chat search; Text, if any, is only drafted.</summary>
/// <summary>"message Julian Class hi from MoonLeap": a contact name followed by an optional message, with no WhatsApp or "saying" to mark the boundary. Split against the saved contacts later.</summary>
public sealed record WhatsAppLooseIntent(string Words) : Intent;
/// <summary>"send a message to Julian": open the chat, then listen for what to say.</summary>
public sealed record WhatsAppComposeIntent(string Contact) : Intent;
/// <summary>"call Mom", "video call Mom": a WhatsApp call to a saved contact, started only after the user confirms.</summary>
public sealed record WhatsAppCallIntent(string Contact, bool Video) : Intent;
public sealed record WhatsAppGroupIntent(string Group, string? Text) : Intent;
public sealed record SystemSettingsIntent(SettingsTarget Target, bool Close = false) : Intent;

/// <summary>"go to desktop 2", "new desktop", "move Chrome to desktop 2", "open Notepad on a new desktop". Create is Go to a New desktop.</summary>
/// <summary>Close removes a desktop; its windows move to a neighbouring one, nothing is closed. Current is only used by Close ("close this desktop").</summary>
public enum DesktopAction { Go, Move, Open, Close }
/// <summary>Last is the highest-numbered desktop; Other is "the other desktop" (with two, the one you are not on).</summary>
public enum DesktopWhere { Number, New, Next, Previous, Current, Last, Other }
public readonly record struct DesktopTarget(DesktopWhere Where, int Number = 0);
/// <param name="App">The app named, or null for the window in front ("move this to desktop 2").</param>
public sealed record DesktopIntent(DesktopAction Action, DesktopTarget Target, string? App = null) : Intent;
/// <summary>"show desktop", "minimize everything": every window out of the way. Said again, the windows come back.</summary>
public sealed record ShowDesktopIntent : Intent;
/// <summary>"Open MoonLeap settings": MoonLeap's own settings window (not Windows Settings).</summary>
public sealed record MoonLeapSettingsIntent : Intent;

/// <summary>Turns a transcript into an intent. More specific patterns (WhatsApp, web search) are tried before app commands.</summary>
public static partial class IntentParser
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Send = @"(?:send|text|message|msg)";

    // "message Rahul on WhatsApp I'll be late", "send Mom on whatsapp saying happy birthday"
    [GeneratedRegex(@"^" + Send + @"\s+(?<c>.+?)\s+(?:a\s+)?(?:on|in|via|using)\s+whats\s?app\s*(?:(?:saying|that says|that)\s+)?[,:]?\s*(?<m>\S.*)$", Opt)]
    private static partial Regex MessageOnWhatsApp();

    // "send Rahul a WhatsApp message saying I'll be late"
    [GeneratedRegex(@"^" + Send + @"\s+(?<c>.+?)\s+(?:a\s+)?whats\s?app(?:\s+message)?\s+(?:saying|that says|that)\s+(?<m>\S.*)$", Opt)]
    private static partial Regex MessageSaying();

    // "send hi to Rahul on WhatsApp", "text good morning to Mom on whatsapp": the words come first, then "to <name> on WhatsApp".
    [GeneratedRegex(@"^(?:send|text|message)\s+(?!(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg)\b)(?<m>\S.*?)\s+to\s+(?<c>.+?)\s+(?:on|in|via|using|over)\s+whats\s?app$", Opt)]
    private static partial Regex SendBodyToOnWhatsApp();

    // "call Julian Class", "call Mom on WhatsApp", "video call Mom", "call Mom with video"
    [GeneratedRegex(@"^(?<v>video\s+call|video\s+chat|whats\s?app\s+video\s+call)\s+(?<c>.+?)(?:\s+(?:on|in|via|using|over|through)\s+whats\s?app)?$", Opt)]
    private static partial Regex VideoCall();

    [GeneratedRegex(@"^(?:(?:(?:voice|whats\s?app)\s+)?(?:call|ring|dial|phone)|whats\s?app\s+called)\s+(?<c>.+?)(?:\s+(?:on|in|via|using|over|through)\s+whats\s?app)?(?<v>\s+(?:with|on|using|over)\s+video)?$", Opt)]
    private static partial Regex VoiceCall();

    // "send a message to Julian Class", "send a message to Mom. Tell her I'm late", "write a WhatsApp message to Mom saying hi"
    [GeneratedRegex(@"^(?:send|write|compose|draft)\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg)\s+(?:to|for)\s+(?<c>.+?)(?:\s+(?:on|in|via)\s+whats\s?app)?(?:[.,]?\s+(?<m>(?:(?:and\s+)?(?:say|saying|says|that says)|tell\s+(?:him|her|them)(?:\s+(?:that|to))?|that)\s+\S.*))?$", Opt)]
    private static partial Regex ComposeMessage();

    // "message Mom on WhatsApp" (no words to send yet: MoonLeap asks for them)
    [GeneratedRegex(@"^(?:message|msg|text)\s+(?<c>.+?)\s+(?:on|in)\s+whats\s?app$", Opt)]
    private static partial Regex ComposeOnWhatsApp();

    // "message the family group on WhatsApp I'll be late", "send the college group saying see you at 5"
    [GeneratedRegex(@"^" + Send + @"\s+(?:the\s+)?(?<g>.+?)\s+group\s+(?:(?:on|in|via)\s+whats\s?app\s*(?:(?:saying|that says|that)\s+)?|(?:saying|that says)\s+)[,:]?\s*(?<m>\S.*)$", Opt)]
    private static partial Regex MessageGroup();

    // "open the family group", "open the college group on WhatsApp", "open WhatsApp group family"
    [GeneratedRegex(@"^(?:open|show)\s+(?:the\s+)?(?:whats\s?app\s+)?(?<g>.+?)\s+group(?:\s+chat)?(?:\s+(?:on|in)\s+whats\s?app)?$", Opt)]
    private static partial Regex OpenGroup();

    [GeneratedRegex(@"^(?:open|show)\s+(?:the\s+)?whats\s?app\s+group\s+(?<g>.+)$", Opt)]
    private static partial Regex OpenWhatsAppGroup();

    // No "WhatsApp" said: "message Julian Class say hi", "text Mom saying I'm late"
    [GeneratedRegex(@"^" + Send + @"\s+(?<c>.+?)\s+(?:saying|say|says|that says)\s+[,:]?\s*(?<m>\S.*)$", Opt)]
    private static partial Regex MessageSayingBare();

    // "message Julian Class. Tell him that you are late", "message Brian that he is late": the words to send follow a "tell him" or "that".
    [GeneratedRegex(@"^(?:message|msg|text)\s+(?<c>[^.!?]+?)(?:[.,]\s*|\s+)(?:and\s+)?(?:tell\s+(?:him|her|them)(?:\s+(?:that|to))?|that)\s+(?<m>\S.*)$", Opt)]
    private static partial Regex MessageTell();

    // "tell Brian Class that he is late"
    [GeneratedRegex(@"^tell\s+(?!(?:him|her|them|me|us|you|everyone|everybody|someone|somebody)\b)(?<c>[^.!?]+?)\s+(?:that|to)\s+(?<m>\S.*)$", Opt)]
    private static partial Regex TellContact();

    // "send a message to Print Class. Hi from MoonLeap": the words to send follow the name after a pause. (Not when they start with say/tell: ComposeMessage reads those.)
    [GeneratedRegex(@"^(?:send|write|compose|draft)\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg)\s+(?:to|for)\s+(?<c>[^.!?,]+?)(?:\s+(?:on|in|via)\s+whats\s?app)?[.,!]\s+(?!(?:and\s+)?(?:say|saying|says|tell|that)\b)(?<m>\S.*)$", Opt)]
    private static partial Regex ComposeThenBody();

    // "message Julian Class", "message Julian Class hi from MoonLeap"
    [GeneratedRegex(@"^(?:message|msg|text)\s+(?<w>\S.*)$", Opt)]
    private static partial Regex MessageLoose();

    // "open WhatsApp chat with Mom", "open chat with Mom on WhatsApp", "message Mom on WhatsApp"
    [GeneratedRegex(@"^(?:open|show|start)\s+(?:the\s+)?(?:whats\s?app\s+)?chat\s+with\s+(?<c>.+?)(?:\s+(?:on|in)\s+whats\s?app)?$", Opt)]
    private static partial Regex OpenChat();

    [GeneratedRegex(@"^chat with\s+(?<c>.+?)\s+(?:on|in)\s+whats\s?app$", Opt)]
    private static partial Regex ChatOnWhatsApp();

    // "search WhatsApp for invoice", "search for invoice on WhatsApp"
    [GeneratedRegex(@"^(?:search|find|look up)\s+whats\s?app\s+for\s+(?<q>.+)$", Opt)]
    private static partial Regex SearchWhatsApp();

    [GeneratedRegex(@"^(?:search|find|look up)\s+(?:for\s+)?(?<q>.+?)\s+(?:on|in)\s+whats\s?app$", Opt)]
    private static partial Regex SearchForOnWhatsApp();

    // "search WhatsApp", "search in WhatsApp": no words yet, so open WhatsApp's search box and leave it empty.
    [GeneratedRegex(@"^(?:search|find)\s+(?:(?:on|in)\s+)?whats\s?app$", Opt)]
    private static partial Regex SearchWhatsAppBare();

    // "open Chrome and search for YouTube"
    [GeneratedRegex(@"^(?:open|launch|start)\s+(?:google\s+)?chrome\s+(?:and|then)\s+(?:search|google|look up)\s+(?:for\s+)?(?<q>.+)$", Opt)]
    private static partial Regex OpenChromeAndSearch();

    // "search Chrome for best keyboard", "google best keyboard", "search for cats on Chrome", "search for cats"
    [GeneratedRegex(@"^(?:search|google|look up|find)\s+(?:on\s+|in\s+|with\s+)?(?:google\s+)?chrome\s+(?:for\s+)?(?<q>.+)$", Opt)]
    private static partial Regex SearchChromeFor();

    [GeneratedRegex(@"^(?:search|find|look up)\s+(?:for\s+)?(?<q>.+?)\s+(?:on|in|using)\s+(?:google\s+)?chrome$", Opt)]
    private static partial Regex SearchForOnChrome();

    [GeneratedRegex(@"^(?:google|look up|search(?:\s+for)?)\s+(?<q>.+)$", Opt)]
    private static partial Regex SearchGeneric();

    // "search my email for the invoice", "search for notes in my files": the user's own things, not a Google search.
    [GeneratedRegex(@"[?!]\s+\S|^(?:\S+\s+){12,}\S+$|^(?:my|your)\b|\b(?:in|on|from|through|across)\s+(?:my|the)\s+(?:e-?mails?|inbox|files?|folders?|computer|pc|laptop|phone|drive|documents|downloads|messages|notes|calendar)\b", Opt)]
    private static partial Regex SearchesSomewhereElse();

    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay)[,\s]+)?(?:(?:moon\s?leap|moon)[,\s]+(?=(?:please\s+)?(?:open|show|launch|go\s+to|bring\s+up)\b))?(?:(?:please\s+)?(?:open|show|launch|go\s+to|bring\s+up)\s+)?(?:the\s+|your\s+)?(?:moon\s?(?:leap|leaps|lip|lips|leaf|light|lit|lead|leave)|moon)(?:['’]s)?\s+(?:settings|preferences|options)(?:\s+(?:page|window|app))?$|^(?:(?:please\s+)?(?:open|show)\s+)?(?:your|moonleap['’]s)\s+settings$", Opt)]
    private static partial Regex OwnSettings();
    [GeneratedRegex(@"[\s.,!?;:]+$")] private static partial Regex TrailingPunctuation();
    /// <summary>The recogniser sometimes puts a comma after the verb ("Message, Rien, Class."), which would hide it from every pattern below.</summary>
    [GeneratedRegex(@"^(message|messages|msg|text|messier|messy|massage|send|call|ring|dial|tell|search|google|find|chat|video),\s*", Opt)] private static partial Regex VerbComma();
    /// <summary>"um desktop 1": hesitations are not part of the command, and the patterns here read the raw words.</summary>
    [GeneratedRegex(@"\b(?:um+|uh+|er+m?|hmm+|ah+)\b[,.]?\s*", Opt)] private static partial Regex Hesitations();
    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay)[,\s]+)?(?:(?:moonleap|moon\s+leap|moon)[,\s]+)?(?:(?:please|kindly)[,\s]+)?(?:(?:can|could|would|will) you\s+)?(?:(?:i (?:want|need|would like|wanna|['’]d like) you to|go ahead and|let['’]?s|just)\s+)?(?:(?:please|kindly)[,\s]+)?", Opt)]
    private static partial Regex LeadingPoliteness();

    public static Intent? Parse(string transcript)
    {
        // Checked before the lead-in is stripped: "moon settings" would otherwise lose "moon" and open Windows Settings.
        if (OwnSettings().IsMatch(TrailingPunctuation().Replace(Hesitations().Replace(transcript, " ").Trim(), ""))) return new MoonLeapSettingsIntent();
        var raw = TrailingPunctuation().Replace(LeadingPoliteness().Replace(Hesitations().Replace(transcript, " ").Trim(), ""), "").Trim();
        if (raw.Length == 0) return null;
        raw = HeardAsMessage(VerbComma().Replace(raw, "$1 "));

        if (ParseDesktop(raw) is { } desktop) return desktop;
        if (IsShowDesktop(transcript)) return new ShowDesktopIntent();
        if (ParseFiles(raw) is { } files) return files;
        if (Match(VideoCall(), raw) is { } v1) return new WhatsAppCallIntent(Name(v1, "c"), true);
        if (Match(VoiceCall(), raw) is { } v2) return new WhatsAppCallIntent(Name(v2, "c"), v2.Groups["v"].Success);
        if (Match(ComposeThenBody(), raw) is { } k0) return new WhatsAppMessageIntent(Name(k0, "c"), Body(k0));
        if (Match(ComposeMessage(), raw) is { } k1)
            return k1.Groups["m"].Success ? new WhatsAppMessageIntent(Name(k1, "c"), Body(k1)) : new WhatsAppComposeIntent(Name(k1, "c"));
        if (Match(MessageGroup(), raw) is { } g1) return new WhatsAppGroupIntent(Name(g1, "g"), Body(g1));
        if (Match(OpenGroup(), raw) is { } g2) return new WhatsAppGroupIntent(Name(g2, "g"), null);
        if (Match(OpenWhatsAppGroup(), raw) is { } g3) return new WhatsAppGroupIntent(Name(g3, "g"), null);
        if (Match(MessageOnWhatsApp(), raw) is { } m1) return new WhatsAppMessageIntent(Name(m1, "c"), Body(m1));
        if (Match(SendBodyToOnWhatsApp(), raw) is { } m6) return new WhatsAppMessageIntent(Name(m6, "c"), Body(m6));
        if (Match(MessageSaying(), raw) is { } m2) return new WhatsAppMessageIntent(Name(m2, "c"), Body(m2));
        if (Match(MessageSayingBare(), raw) is { } m3) return new WhatsAppMessageIntent(Name(m3, "c"), Body(m3));
        if (Match(MessageTell(), raw) is { } m4) return new WhatsAppMessageIntent(Name(m4, "c"), Body(m4));
        if (Match(TellContact(), raw) is { } m5) return new WhatsAppMessageIntent(Name(m5, "c"), Body(m5));
        if (Match(ComposeOnWhatsApp(), raw) is { } k2) return new WhatsAppComposeIntent(Name(k2, "c"));
        if (Match(OpenChat(), raw) is { } c1) return new WhatsAppChatIntent(Name(c1, "c"));
        if (Match(ChatOnWhatsApp(), raw) is { } c2) return new WhatsAppChatIntent(Name(c2, "c"));
        if (Match(SearchWhatsApp(), raw) is { } w1) return new WhatsAppSearchIntent(Name(w1, "q"));
        if (Match(SearchForOnWhatsApp(), raw) is { } w2) return new WhatsAppSearchIntent(Name(w2, "q"));
        if (Match(SearchWhatsAppBare(), raw) is not null) return new WhatsAppSearchIntent("");

        foreach (var rx in new[] { OpenChromeAndSearch(), SearchChromeFor(), SearchForOnChrome(), SearchGeneric() })
            if (Match(rx, raw) is { } s && !(rx == SearchGeneric() && SearchesSomewhereElse().IsMatch(Name(s, "q")))) return new WebSearchIntent(Name(s, "q"));

        if (Match(MessageLoose(), raw) is { } l1) return new WhatsAppLooseIntent(Name(l1, "w"));

        if (SystemSettings.FromUtterance(transcript) is { } settings) return new SystemSettingsIntent(settings.Target, settings.Close);

        var app = CommandParser.Parse(transcript);
        if (app is not null) return new AppIntent(app);
        // The first word is not a verb: it may be a mumbled one ("Claude display settings"); the interpreter decides which verb fits.
        // Only if the first word sounds at least a little like open, close or quit; "the desktop is messy" is just talking.
        return CommandParser.GuessVerbs(transcript) is [var guess, ..] and var guesses && guesses.Any(g => g.VerbSound >= CommandInterpreter.MinGuessedVerbSound) ? new AppIntent(guess.Command) : null;
    }

    /// <summary>"Messier Julian Class" and "massage Mom" are the verb "message" misheard: a first word that sounds like it is read as it.</summary>
    private static string HeardAsMessage(string raw)
    {
        int space = raw.IndexOf(' ');
        if (space < 5) return raw;
        var first = raw[..space];
        var word = first.ToLowerInvariant();
        if (word is "message" or "messages" or "messy" or "messes" or "massive" or "masses" or "mission" or "missiles") return raw;
        // Spelled like "mes…"/"mas…" and sounding at least roughly like "message": "messier", "massage", "mesage".
        bool looksLike = word.Length is >= 6 and <= 8 && (word.StartsWith("mes", StringComparison.Ordinal) || word.StartsWith("mas", StringComparison.Ordinal));
        return looksLike && word.All(char.IsAsciiLetter) && SoundMatcher.Compare(word, "message") >= 0.6 ? "message" + raw[space..] : raw;
    }

    private static Match? Match(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
    private static string Name(Match m, string group) => m.Groups[group].Value.Trim().Trim('"', '\'', ',');
    private static string Body(Match m) => MessageText.Clean(m.Groups["m"].Value);
}
