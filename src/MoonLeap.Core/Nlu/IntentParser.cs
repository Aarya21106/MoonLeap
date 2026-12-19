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
/// <summary>"type hello world", "dictate: See you at 5.": type the words after the verb into the text box in front, as spoken (casing and punctuation kept).</summary>
public sealed record DictateIntent(string Text) : Intent;

/// <summary>The media keys: PlayPause toggles; Play and Pause come from "resume" and "pause"; Mute toggles (so "unmute" is Mute too).</summary>
public enum MediaAction { PlayPause, Play, Pause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute }
/// <summary>"pause the music", "next song", "turn it up", "mute": a media key for whatever is playing.</summary>
public sealed record MediaIntent(MediaAction Action) : Intent;
/// <summary>"play Believer on Spotify": find something and play it.</summary>
/// <param name="Query">What to play ("Believer", "lofi beats"), as spoken. Empty for "play some music on Spotify": open the app and press play.</param>
/// <param name="App">"spotify", "youtube" or null (the default player).</param>
public sealed record PlayMusicIntent(string Query, string? App) : Intent;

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
    [GeneratedRegex(@"^(?:send|write|compose|draft)\s+(?:an?\s+whats\s?app(?:\s+(?:message|text|msg))?|(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg))\s+(?:to|for)\s+(?<c>.+?)(?:\s+(?:on|in|via)\s+whats\s?app)?(?:[.,]?\s+(?<m>(?:(?:and\s+)?(?:say|saying|says|that says)|(?:and\s+)?(?:tell|telling)\s+(?:him|her|them)(?:\s+(?:that|to))?|that)[,:]?\s+\S.*|like\s*[,:]\s*\S.*))?$", Opt)]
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
    [GeneratedRegex(@"^(?:send|write|compose|draft)\s+(?:an?\s+whats\s?app(?:\s+(?:message|text|msg))?|(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg))\s+(?:to|for)\s+(?<c>[^.!?,]+?)(?:\s+(?:on|in|via)\s+whats\s?app)?[.,!]\s+(?!(?:and\s+)?(?:say|saying|says|tell|telling|that)\b)(?<m>\S.*)$", Opt)]
    private static partial Regex ComposeThenBody();

    // "message to Tarun", "msg to Tarun I'm late" (not "text to speech": only message and msg)
    [GeneratedRegex(@"^(?:message|msg)\s+to\s+(?<c>\S.*)$", Opt)]
    private static partial Regex MessageTo();

    // Words around a search that are not part of it: "about", "in google for", "on google", "on the internet".
    [GeneratedRegex(@"^(?:(?:on|in|using)\s+google\s+(?:for\s+|about\s+)?|google\s+(?:for|about)\s+|the\s+(?:web|internet)\s+for\s+|about\s+)|\s+(?:on|in|using|from)\s+(?:google|the\s+internet|internet|the\s+web|web)$|\s+online$", Opt)]
    private static partial Regex SearchQueryNoise();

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
    // "type hello world", "Type: Hello, world.", "write see you soon". Not "write a message to Mom": that is a WhatsApp message.
    [GeneratedRegex(@"^(?:type|dictate|write(?![\s,:]+(?:an?\s+whats\s?app\b|(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg)\b)))(?:[\s,:.\-]+|(?=[""\u201C]))(?<t>\S.*)$", Opt | RegexOptions.Singleline)]
    private static partial Regex Dictate();
    /// <summary>Hesitations before the verb only: the words to type are left exactly as heard.</summary>
    [GeneratedRegex(@"^(?:(?:um+|uh+|er+m?|hmm+|ah+)\b[,.]?\s*)+", Opt)] private static partial Regex LeadingHesitations();
    [GeneratedRegex(@"[\s.,!?;:]+$")] private static partial Regex TrailingPunctuation();
    /// <summary>The recogniser sometimes puts a comma after the verb ("Message, Rien, Class."), which would hide it from every pattern below.</summary>
    [GeneratedRegex(@"^(message|messages|msg|text|messier|messy|massage|send|call|ring|dial|tell|search|google|find|chat|video),\s*", Opt)] private static partial Regex VerbComma();
    /// <summary>"um desktop 1": hesitations are not part of the command, and the patterns here read the raw words.</summary>
    [GeneratedRegex(@"\b(?:um+|uh+|er+m?|hmm+)\b[,.]?\s*", Opt)] private static partial Regex Hesitations();
    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay|yo)[,\s]+)?(?:(?:moonleap|moon\s+leap|moon)[,\s]+)?(?:(?:please|pls|plz|kindly)[,\s]+)?(?:(?:can|could|would|will) you\s+)?(?:(?:i (?:want|need|would like|wanna|['’]d like) you to|go ahead and|let['’]?s|just)\s+)?(?:(?:please|pls|plz|kindly)[,\s]+)?", Opt)]
    private static partial Regex LeadingPoliteness();

    // "message on WhatsApp", "send a message on WhatsApp": nobody named yet. WhatsApp's search opens and MoonLeap waits for the name.
    [GeneratedRegex(@"^(?:message|msg|text|send\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg))\s+(?:on|in|via|through|using)\s+whats\s?app$", Opt)]
    private static partial Regex MessageNobodyOnWhatsApp();

    private static readonly HashSet<string> Pronouns = new(StringComparer.OrdinalIgnoreCase) { "me", "us", "you", "him", "her", "them", "it", "myself", "yourself" };

    /// <summary>Whether a "contact" is really a pronoun ("call me when …", "call him back").</summary>
    private static bool IsPronoun(string contact) => contact.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words && Pronouns.Contains(words[0]);

    public static Intent? Parse(string transcript)
    {
        // "open chrome no no notepad", "can you see if you can open notepad": the command the user meant, said plainly. "no no no" is nothing.
        if (SpokenCommand.Corrected(transcript) is not { } corrected) return new CancelIntent();
        var intent = KeepQuestion(transcript, Read(PoliteWrappers.Strip(corrected), corrected));
        return intent is InstantIntent instant ? instant with { Fallback = ParseWithoutInstant(transcript) } : intent;
    }

    /// <summary>The plain words first; if they mean nothing, the words before the wrappers came off (what was understood before).</summary>
    private static Intent? Read(string plain, string said) =>
        ParseTanglish(plain) ?? ParseWords(plain, salvage: true)
        ?? (ReferenceEquals(plain, said) ? null : ParseTanglish(said) ?? ParseWords(said, salvage: true));

    [ThreadStatic] private static bool skipInstant;

    /// <summary>What the words mean when instant commands ("new tab", "scroll down") are not in play: switched off, or no browser in front.</summary>
    public static Intent? ParseWithoutInstant(string transcript)
    {
        var was = skipInstant;
        skipInstant = true;
        try { return SpokenCommand.Corrected(transcript) is { } corrected ? KeepQuestion(transcript, Read(PoliteWrappers.Strip(corrected), corrected)) : new CancelIntent(); }
        finally { skipInstant = was; }
    }

    /// <summary>"chrome close pannu", "spotify la believer podu": a Tanglish command, read in its English form.</summary>
    private static Intent? ParseTanglish(string transcript) =>
        EverydayEnglish.IsTanglish(transcript) && EverydayEnglish.Rewrite(transcript) is { } plain
        && ParseWords(plain, salvage: false, guess: false) is { } understood and not WhatsAppLooseIntent ? understood : null;

    /// <summary>
    /// The trailing punctuation is stripped before parsing, which would turn "WhatsApp Rahul, are you coming tonight?" into a
    /// statement. A message that the transcript ends with a "?" or "!" gets it back (unless the text already ends with punctuation).
    /// </summary>
    private static Intent? KeepQuestion(string transcript, Intent? intent)
    {
        var end = transcript.TrimEnd();
        if (end.Length == 0 || end[^1] is not ('?' or '!')) return intent;
        static string With(string text, char mark) => text.Length == 0 || char.IsPunctuation(text[^1]) && text[^1] is not ('"' or '\'' or '”' or '’') ? text : text + mark;
        return intent switch
        {
            WhatsAppMessageIntent m when m.Text.Length > 0 && !char.IsPunctuation(m.Text[^1]) => m with { Text = With(m.Text, end[^1]) },
            WhatsAppGroupIntent g when g.Text is { Length: > 0 } t && !char.IsPunctuation(t[^1]) => g with { Text = With(t, end[^1]) },
            _ => intent,
        };
    }

    /// <param name="salvage">Whether a command after a few words of noise may be read ("yeah so play Believer"). Off for the rest itself, so it is tried once.</param>
    /// <param name="guess">Whether a first word that is not a verb may be taken for a mumbled open, close or quit. Off for a rewritten sentence.</param>
    private static Intent? ParseWords(string transcript, bool salvage, bool guess = true)
    {
        // Checked before the lead-in is stripped: "moon settings" would otherwise lose "moon" and open Windows Settings.
        if (OwnSettings().IsMatch(TrailingPunctuation().Replace(Hesitations().Replace(transcript, " ").Trim(), ""))) return new MoonLeapSettingsIntent();
        // Before the trailing punctuation goes: the words to type keep theirs.
        if (Match(Dictate(), LeadingPoliteness().Replace(LeadingHesitations().Replace(transcript.Trim(), ""), "").Trim()) is { } d
            && d.Groups["t"].Value.Trim() is { Length: > 0 } words && words.Any(char.IsLetterOrDigit))
            return new DictateIntent(words);
        var raw = TrailingPunctuation().Replace(LeadingPoliteness().Replace(Hesitations().Replace(transcript, " ").Trim(), ""), "").Trim();
        if (raw.Length == 0) return null;
        // Noise: an echoed verb ("open open Spotify") and app names heard in pieces ("go to what's up and ...", "play X on spot if I").
        raw = NoisyTranscript.RepairAppNames(NoisyTranscript.DedupeVerb(HeardAsMessage(VerbComma().Replace(raw, "$1 "))));
        // "new tab", "scroll down", "erase it": keys for the window in front. Whole-utterance phrases only, before web search and app commands
        // ("search cats in a new tab" is not a Google search from scratch; "close this tab" never closes the whole app).
        if (!skipInstant && InstantCommands.Parse(raw) is { } instant) return instant;
        // Lock and power, "set volume to 40", "what time is it", "search youtube for cats": whole phrases, before any app lookup.
        if (EverydayIntents.Parse(raw) is { } everyday) return everyday;
        // "go to example.com" with instant commands off or no browser in front: the page in the default browser.
        if (skipInstant && InstantCommands.SiteAddress(raw) is { } address) return new OpenSiteIntent(address, address.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? address : "https://" + address);

        // "Go to WhatsApp and message Tarun ...": the app is named first, then the message command.
        if (ParseViaWhatsApp(raw) is { } via) return via;
        if (MessageNobodyOnWhatsApp().IsMatch(raw)) return new WhatsAppSearchIntent("");
        if (InstantCommands.ParseSwipe(raw) is { } swipe) return swipe;
        if (ParseDesktop(raw) is { } desktop) return desktop;
        if (ParseMedia(raw) is { } media) return media;
        if (ParsePlayMusic(raw) is { } music) return music;
        if (IsShowDesktop(transcript)) return new ShowDesktopIntent();
        if (ParseFiles(raw) is { } files) return files;
        // "Call me when you're free" is talk: a pronoun is never somebody to ring.
        if (Match(VideoCall(), raw) is { } v1 && !IsPronoun(Contact(v1))) return new WhatsAppCallIntent(Contact(v1), true);
        if (Match(VoiceCall(), raw) is { } v2 && !IsPronoun(Contact(v2))) return new WhatsAppCallIntent(Contact(v2), v2.Groups["v"].Success);
        if (Match(ComposeThenBody(), raw) is { } k0) return new WhatsAppMessageIntent(Contact(k0), Body(k0));
        if (Match(ComposeMessage(), raw) is { } k1)
            return k1.Groups["m"].Success ? new WhatsAppMessageIntent(Contact(k1), Body(k1)) : ComposeOrSay(Contact(k1));
        if (Match(MessageGroup(), raw) is { } g1) return new WhatsAppGroupIntent(Name(g1, "g"), Body(g1));
        if (Match(OpenGroup(), raw) is { } g2) return new WhatsAppGroupIntent(Name(g2, "g"), null);
        if (Match(OpenWhatsAppGroup(), raw) is { } g3) return new WhatsAppGroupIntent(Name(g3, "g"), null);
        if (Match(MessageOnWhatsApp(), raw) is { } m1) return new WhatsAppMessageIntent(Contact(m1), Body(m1));
        if (Match(SendBodyToOnWhatsApp(), raw) is { } m6) return new WhatsAppMessageIntent(Contact(m6), Body(m6));
        if (Match(MessageSaying(), raw) is { } m2) return new WhatsAppMessageIntent(Contact(m2), Body(m2));
        if ((Match(MessageQuoted(), raw) ?? Match(MessageLike(), raw)) is { } m7) return new WhatsAppMessageIntent(Contact(m7), Body(m7));
        if (Match(MessageSayingBare(), raw) is { } m3) return new WhatsAppMessageIntent(Contact(m3), Body(m3));
        if (Match(MessageTell(), raw) is { } m4) return new WhatsAppMessageIntent(Contact(m4), Body(m4));
        if (Match(TellContact(), raw) is { } m5) return new WhatsAppMessageIntent(Contact(m5), Body(m5));
        if ((Match(LetKnow(), raw) ?? Match(AskOnWhatsApp(), raw) ?? Match(AskThenOnWhatsApp(), raw)) is { } m8) return new WhatsAppMessageIntent(Contact(m8), Body(m8));
        if (Match(ComposeOnWhatsApp(), raw) is { } k2)
            // "message Tarun I'm late on WhatsApp": the words after the name start like a message.
            return SplitAtOpener(Contact(k2)) is { } said ? new WhatsAppMessageIntent(said.Contact, said.Text) : new WhatsAppComposeIntent(Contact(k2));
        if (Match(OpenChat(), raw) is { } c1) return new WhatsAppChatIntent(Contact(c1));
        if (Match(ChatOnWhatsApp(), raw) is { } c2) return new WhatsAppChatIntent(Contact(c2));
        if (Match(WhatsAppFirst(), raw) is { } wf && SplitNameAndWords(wf.Groups["w"].Value) is { } first) return new WhatsAppMessageIntent(first.Contact, first.Text);
        if (Match(SearchWhatsApp(), raw) is { } w1) return new WhatsAppSearchIntent(Name(w1, "q"));
        if (Match(SearchForOnWhatsApp(), raw) is { } w2) return new WhatsAppSearchIntent(Name(w2, "q"));
        if (Match(SearchWhatsAppBare(), raw) is not null) return new WhatsAppSearchIntent("");

        foreach (var rx in new[] { OpenChromeAndSearch(), SearchChromeFor(), SearchForOnChrome(), SearchGeneric() })
            if (Match(rx, raw) is { } s && !(rx == SearchGeneric() && SearchesSomewhereElse().IsMatch(Name(s, "q")))) return new WebSearchIntent(SearchQuery(Name(s, "q")));

        // "message to Tarun", "msg to Tarun I'm late": the "to" marks the name, as in "send a message to Tarun".
        if (Match(MessageTo(), raw) is { } t1) return ComposeOrSay(Contact(t1));
        if (Match(MessageLoose(), raw) is { } l1) return new WhatsAppLooseIntent(Name(l1, "w"));

        if (SystemSettings.FromUtterance(transcript) is { } settings) return new SystemSettingsIntent(settings.Target, settings.Close);

        var app = CommandParser.ParseWithoutSalvage(transcript);
        if (app is not null) return new AppIntent(app);
        if (salvage && Salvage(transcript) is { } rest) return rest;
        // Everyday English ("can u open chrome for me", "notepad open", "i want to listen believer"): read again in the plain form,
        // before any guessing at a mumbled verb. The plain form is read strictly: no noise skipped, no guessing, no rewriting again.
        if (salvage && EverydayEnglish.Rewrite(transcript) is { } plain && ParseWords(plain, salvage: false, guess: false) is { } understood and not WhatsAppLooseIntent)
            return understood;
        // "should I open chrome", "my friend closed notepad": talk is never guessed into a command.
        if (!guess || Talk.IsTalk(transcript)) return null;
        // The first word is not a verb: it may be a mumbled one ("Claude display settings"); the interpreter decides which verb fits.
        // Only if the first word sounds at least a little like open, close or quit; "the desktop is messy" is just talking.
        return CommandParser.GuessVerbs(transcript) is [var likeliest, ..] and var guesses && guesses.Any(g => g.VerbSound >= CommandInterpreter.MinGuessedVerbSound) ? new AppIntent(likeliest.Command) : null;
    }

    /// <summary>
    /// "the okay open Spotify", "and uh message Tarun on WhatsApp that I'm late": background talk before the command. Nothing above read
    /// the whole utterance, so the rest from the first command verb after a few noise words is read on its own (see
    /// <see cref="NoisyTranscript.AfterJunk"/>). An app command counts only if it parses as one (not a guessed verb), and never a force close;
    /// a loose "message Tarun hi" does not count either, since in a chat that is usually talk.
    /// </summary>
    private static Intent? Salvage(string transcript)
    {
        var said = LeadingPoliteness().Replace(LeadingHesitations().Replace(transcript.Trim(), ""), "").Trim();
        foreach (var rest in NoisyTranscript.AfterJunk(said))
        {
            var intent = ParseWords(rest, salvage: false);
            // "so text me when you get home" is talk: a message with no clear boundary between name and words is not salvaged.
            if (intent is null or WhatsAppLooseIntent or InstantIntent or RepeatIntent) continue; // keys are pressed only for a whole, clean phrase
            if (intent is AppIntent && CommandParser.ParseWithoutSalvage(rest) is not { Verb: not CommandVerb.ForceClose }) continue;
            return intent;
        }
        return null;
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

    /// <summary>"send a message to Tarun hi how are you": the words after the name start like a message, so they are sent; otherwise MoonLeap asks for them.</summary>
    /// Politeness or a correction after the name is not a message: "send a message to Tarun please", "... Tarun sorry I mean Priya".
    private static Intent ComposeOrSay(string said) => ComposeOrSayTo(TrailingPlease().Replace(said, "").Trim() is { Length: > 0 } c ? c : said);

    [GeneratedRegex(@"(?:[\s,]+(?:please|pls|plz|thanks|thank\s+you))+$", Opt)]
    private static partial Regex TrailingPlease();

    private static Intent ComposeOrSayTo(string contact) =>
        SplitAtOpener(contact) is { } said && !NotAMessage().IsMatch(said.Text) ? new WhatsAppMessageIntent(said.Contact, said.Text) : new WhatsAppComposeIntent(contact);

    [GeneratedRegex(@"^(?:(?:please|pls|plz|thanks|thank\s+you|ok|okay)[\s,.!]*)+$|^(?:sorry|no\s+wait|actually|i\s+mean)\b", Opt)]
    private static partial Regex NotAMessage();

    /// <summary>"search about cricket score", "search cricket score on google", "search in google for cats": only the words to look for.</summary>
    private static string SearchQuery(string query)
    {
        var q = SearchQueryNoise().Replace(query, "").Trim();
        return q.Length == 0 ? query : q;
    }

    private static Match? Match(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
    private static string Name(Match m, string group) => m.Groups[group].Value.Trim().Trim('"', '\'', ',');
    private static string Body(Match m) => MessageText.Clean(m.Groups["m"].Value);
}
