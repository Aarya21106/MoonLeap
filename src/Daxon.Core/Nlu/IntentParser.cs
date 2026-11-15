using System.Text.RegularExpressions;

namespace Daxon.Core.Nlu;

public abstract record Intent;
public sealed record AppIntent(ParsedCommand Command) : Intent;
public sealed record WebSearchIntent(string Query) : Intent;
public sealed record WhatsAppMessageIntent(string Contact, string Text) : Intent;
public sealed record WhatsAppChatIntent(string Contact) : Intent;
public sealed record WhatsAppSearchIntent(string Query) : Intent;
/// <summary>A group (or anyone without a saved number) found by name in WhatsApp's chat search; Text, if any, is only drafted.</summary>
/// <summary>"message Julian Class hi from Daxon": a contact name followed by an optional message, with no WhatsApp or "saying" to mark the boundary. Split against the saved contacts later.</summary>
public sealed record WhatsAppLooseIntent(string Words) : Intent;
/// <summary>"send a message to Julian": open the chat, then listen for what to say.</summary>
public sealed record WhatsAppComposeIntent(string Contact) : Intent;
/// <summary>"call Mom", "video call Mom": a WhatsApp call to a saved contact, started only after the user confirms.</summary>
public sealed record WhatsAppCallIntent(string Contact, bool Video) : Intent;
public sealed record WhatsAppGroupIntent(string Group, string? Text) : Intent;
public sealed record SystemSettingsIntent(SettingsTarget Target, bool Close = false) : Intent;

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

    // "call Julian Class", "call Mom on WhatsApp", "video call Mom", "call Mom with video"
    [GeneratedRegex(@"^(?<v>video\s+call|video\s+chat|whats\s?app\s+video\s+call)\s+(?<c>.+?)(?:\s+(?:on|in|via|using|over|through)\s+whats\s?app)?$", Opt)]
    private static partial Regex VideoCall();

    [GeneratedRegex(@"^(?:(?:voice|whats\s?app)\s+)?(?:call|ring|dial|phone)\s+(?<c>.+?)(?:\s+(?:on|in|via|using|over|through)\s+whats\s?app)?(?<v>\s+(?:with|on|using|over)\s+video)?$", Opt)]
    private static partial Regex VoiceCall();

    // "send a message to Julian Class", "send a message to Mom. Tell her I'm late", "write a WhatsApp message to Mom saying hi"
    [GeneratedRegex(@"^(?:send|write|compose|draft)\s+(?:an?\s+)?(?:whats\s?app\s+)?(?:message|text|msg)\s+(?:to|for)\s+(?<c>.+?)(?:\s+(?:on|in|via)\s+whats\s?app)?(?:[.,]?\s+(?<m>(?:(?:and\s+)?(?:say|saying|says|that says)|tell\s+(?:him|her|them)(?:\s+(?:that|to))?|that)\s+\S.*))?$", Opt)]
    private static partial Regex ComposeMessage();

    // "message Mom on WhatsApp" (no words to send yet: Daxon asks for them)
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

    // "message Julian Class", "message Julian Class hi from Daxon"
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

    [GeneratedRegex(@"[\s.,!?;:]+$")] private static partial Regex TrailingPunctuation();
    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay)[,\s]+)?(?:daxon[,\s]+)?(?:(?:please|kindly)[,\s]+)?(?:(?:can|could|would|will) you\s+)?(?:(?:i (?:want|need|would like|wanna|['’]d like) you to|go ahead and|let['’]?s|just)\s+)?(?:(?:please|kindly)[,\s]+)?", Opt)]
    private static partial Regex LeadingPoliteness();

    public static Intent? Parse(string transcript)
    {
        var raw = TrailingPunctuation().Replace(LeadingPoliteness().Replace(transcript.Trim(), ""), "").Trim();
        if (raw.Length == 0) return null;

        if (Match(VideoCall(), raw) is { } v1) return new WhatsAppCallIntent(Name(v1, "c"), true);
        if (Match(VoiceCall(), raw) is { } v2) return new WhatsAppCallIntent(Name(v2, "c"), v2.Groups["v"].Success);
        if (Match(ComposeMessage(), raw) is { } k1)
            return k1.Groups["m"].Success ? new WhatsAppMessageIntent(Name(k1, "c"), Body(k1)) : new WhatsAppComposeIntent(Name(k1, "c"));
        if (Match(MessageGroup(), raw) is { } g1) return new WhatsAppGroupIntent(Name(g1, "g"), Body(g1));
        if (Match(OpenGroup(), raw) is { } g2) return new WhatsAppGroupIntent(Name(g2, "g"), null);
        if (Match(OpenWhatsAppGroup(), raw) is { } g3) return new WhatsAppGroupIntent(Name(g3, "g"), null);
        if (Match(MessageOnWhatsApp(), raw) is { } m1) return new WhatsAppMessageIntent(Name(m1, "c"), Body(m1));
        if (Match(MessageSaying(), raw) is { } m2) return new WhatsAppMessageIntent(Name(m2, "c"), Body(m2));
        if (Match(MessageSayingBare(), raw) is { } m3) return new WhatsAppMessageIntent(Name(m3, "c"), Body(m3));
        if (Match(ComposeOnWhatsApp(), raw) is { } k2) return new WhatsAppComposeIntent(Name(k2, "c"));
        if (Match(OpenChat(), raw) is { } c1) return new WhatsAppChatIntent(Name(c1, "c"));
        if (Match(ChatOnWhatsApp(), raw) is { } c2) return new WhatsAppChatIntent(Name(c2, "c"));
        if (Match(SearchWhatsApp(), raw) is { } w1) return new WhatsAppSearchIntent(Name(w1, "q"));
        if (Match(SearchForOnWhatsApp(), raw) is { } w2) return new WhatsAppSearchIntent(Name(w2, "q"));

        foreach (var rx in new[] { OpenChromeAndSearch(), SearchChromeFor(), SearchForOnChrome(), SearchGeneric() })
            if (Match(rx, raw) is { } s) return new WebSearchIntent(Name(s, "q"));

        if (Match(MessageLoose(), raw) is { } l1) return new WhatsAppLooseIntent(Name(l1, "w"));

        if (SystemSettings.FromUtterance(transcript) is { } settings) return new SystemSettingsIntent(settings.Target, settings.Close);

        var app = CommandParser.Parse(transcript);
        if (app is not null) return new AppIntent(app);
        // The first word is not a verb: it may be a mumbled one ("Claude display settings"); the interpreter decides which verb fits.
        return CommandParser.GuessVerbs(transcript) is [var guess, ..] ? new AppIntent(guess.Command) : null;
    }

    private static Match? Match(Regex rx, string text) => rx.Match(text) is { Success: true } m ? m : null;
    private static string Name(Match m, string group) => m.Groups[group].Value.Trim().Trim('"', '\'', ',');
    private static string Body(Match m) => MessageText.Clean(m.Groups["m"].Value);
}
