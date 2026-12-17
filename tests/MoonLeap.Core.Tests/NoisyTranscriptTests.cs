using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>
/// Transcripts from a noisy room (a fan, the TV, people talking): a few words of background talk before or after the command, an echoed
/// verb, and app names heard in pieces. Each repair has a row showing what it must leave alone: a wrong action is worse than "didn't understand".
/// </summary>
public class NoisyTranscriptTests
{
    private static readonly AppEntry[] Installed =
    [
        new("Google Chrome", "chrome-id"), new("WhatsApp", "wa-id"), new("Spotify", "spotify-id"), new("Notepad", "notepad-id"),
        new("Microsoft Edge", "edge-id"),
    ];

    private static readonly AppEntry[] Running =
    [
        new("Google Chrome", "chrome", ["chrome"]), new("Spotify", "Spotify", ["Spotify"]), new("Notepad", "notepad", ["notepad"]),
    ];

    private static Interpretation Run(string text) => CommandInterpreter.Interpret(text, Installed, () => Running);

    private static void AssertMessage(string said, string contact, string text)
    {
        var m = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, m.Contact);
        Assert.Equal(text, m.Text);
    }

    private static void AssertApp(string said, CommandVerb verb, string target)
    {
        var app = Assert.IsType<AppIntent>(IntentParser.Parse(said));
        Assert.Equal(verb, app.Command.Verb);
        Assert.Equal(target, app.Command.Target);
    }

    // 1. Noise before the command

    [Theory]
    [InlineData("the okay open Spotify", "spotify")]
    [InlineData("hello hello open chrome", "chrome")]
    [InlineData("Yeah, so, open Notepad.", "notepad")]
    [InlineData("oh well launch chrome", "chrome")]
    public void NoiseBeforeAnAppCommandIsSkipped(string said, string target)
    {
        AssertApp(said, CommandVerb.Open, target);
        Assert.Equal(target, CommandParser.Parse(said)?.Target);
    }

    [Theory]
    [InlineData("the okay open Spotify")]
    [InlineData("hello hello open chrome")]
    [InlineData("Yeah, so, open Notepad.")]
    [InlineData("so open spot if I")]
    [InlineData("yeah open what's up")]
    [InlineData("hello hello hello hello open Spotify")]                   // an echoed greeting counts once
    [InlineData("yeah so close notepad")]
    public void TheHostReadsTheSameCommandAsTheParser(string said) =>
        Assert.Equal(Assert.IsType<AppIntent>(IntentParser.Parse(said)).Command, CommandParser.Parse(said));

    [Theory]
    [InlineData("so open spot if I", "Spotify")]
    [InlineData("yeah open what's up", "WhatsApp")]
    public void NoiseBeforeAMisheardAppName(string said, string app) => Assert.Equal(app, Assert.Single(Run(said).Apps).DisplayName);

    [Theory]
    [InlineData("and tell your mom that I said hi")]
    [InlineData("so tell Tarun that I'm coming")]
    [InlineData("so text me when you get home")]
    [InlineData("yeah message Tarun hi")]
    [InlineData("What's up, text me when you're free")]
    [InlineData("What's up, send me the notes")]
    public void TalkInAChatIsNotSalvagedIntoAMessage(string said) =>
        Assert.False(IntentParser.Parse(said) is WhatsAppMessageIntent or WhatsAppLooseIntent or WhatsAppComposeIntent or WhatsAppSearchIntent);

    [Fact]
    public void NoiseBeforeAMessageIsSkipped() =>
        AssertMessage("and uh message Tarun on WhatsApp that I'm late", "Tarun", "I'm late");

    [Fact]
    public void NoiseBeforePlayIsSkipped() =>
        Assert.Equal(new PlayMusicIntent("Believer", "spotify"), IntentParser.Parse("yeah so play Believer on Spotify"));

    [Theory]
    [InlineData("you know pause the music", MediaAction.Pause)]
    [InlineData("the next song", MediaAction.Next)]
    [InlineData("yeah mute", MediaAction.Mute)]
    public void NoiseBeforeAMediaKeyIsSkipped(string said, MediaAction action) =>
        Assert.Equal(new MediaIntent(action), IntentParser.Parse(said));

    [Fact]
    public void NoiseBeforeTypingKeepsTheWordsToType() =>
        Assert.Equal(new DictateIntent("Hello, world."), IntentParser.Parse("Yeah, so, type Hello, world."));

    [Fact]
    public void NoiseBeforeASearchIsSkipped() =>
        Assert.Equal(new WebSearchIntent("cats"), IntentParser.Parse("okay so search for cats"));

    [Fact]
    public void NoiseBeforeAQuestionKeepsTheQuestionMark() =>
        AssertMessage("yeah message Tarun on WhatsApp are you coming?", "Tarun", "are you coming?");

    [Theory]
    [InlineData("the okay open Spotify", "Spotify", CommandVerb.Open)]
    [InlineData("hello hello open chrome", "Google Chrome", CommandVerb.Open)]
    [InlineData("yeah so close notepad", "Notepad", CommandVerb.Close)]
    public void TheInterpreterSkipsTheNoiseToo(string said, string app, CommandVerb verb)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(verb, r.Verb);
        Assert.Equal(app, Assert.Single(r.Apps).DisplayName);
    }

    [Theory]
    [InlineData("don't open Spotify")]
    [InlineData("do not open Spotify")]
    [InlineData("never open spotify")]
    [InlineData("why did you open Spotify")]
    [InlineData("I told him to open Spotify")]
    [InlineData("tell him to open Spotify")]
    [InlineData("we should open spotify")]
    [InlineData("yeah so okay well open Spotify")]                        // more noise than a few words: talk, not a command
    public void WordsThatChangeTheMeaningAreNotSkipped(string said)
    {
        Assert.Null(CommandParser.Parse(said));
        Assert.False(IntentParser.Parse(said) is AppIntent { Command.Target: "spotify" });
        Assert.NotEqual(InterpretationKind.Execute, Run(said).Kind);
    }

    [Theory]
    [InlineData("the okay force close chrome")]
    [InlineData("yeah so kill chrome")]
    [InlineData("so terminate notepad")]
    [InlineData("and uh end task chrome")]
    [InlineData("hello force quit spotify")]
    public void NoiseIsNeverSkippedIntoADestructiveCommand(string said)
    {
        Assert.False(CommandParser.Parse(said) is { Verb: CommandVerb.ForceClose });
        Assert.False(IntentParser.Parse(said) is AppIntent { Command.Verb: CommandVerb.ForceClose });
        var r = Run(said);
        Assert.False(r.Kind == InterpretationKind.Execute && r.Verb is CommandVerb.ForceClose or CommandVerb.Close or CommandVerb.Quit);
    }

    [Fact]
    public void ACleanForceCloseStillWorks() => Assert.Equal(CommandVerb.ForceClose, CommandParser.Parse("force close chrome")?.Verb);

    [Theory]
    [InlineData("go back")]
    [InlineData("yeah go ahead")]
    [InlineData("so go home")]
    [InlineData("I said open chrome")]
    public void NoVerbAfterTheNoiseMeansNoSalvage(string said) => Assert.Empty(NoisyTranscript.AfterJunk(said));

    [Fact]
    public void AfterJunkReturnsTheRestAsHeard() =>
        Assert.Equal(["message Tarun, like, \"Hi!\""], NoisyTranscript.AfterJunk("yeah so message Tarun, like, \"Hi!\"").ToList());

    // 2. Noise after the command

    [Theory]
    [InlineData("open Spotify yeah", "spotify")]
    [InlineData("open chrome thank you", "chrome")]
    [InlineData("open notepad uh", "notepad")]
    [InlineData("Open Chrome, okay.", "chrome")]
    [InlineData("open spotify yes", "spotify")]
    public void AcknowledgementsAfterAnAppCommandAreDropped(string said, string target) => AssertApp(said, CommandVerb.Open, target);

    [Theory]
    [InlineData("pause the music okay", MediaAction.Pause)]
    [InlineData("next song please", MediaAction.Next)]
    [InlineData("Next song, yeah.", MediaAction.Next)]
    public void AcknowledgementsAfterAMediaKeyAreDropped(string said, MediaAction action) =>
        Assert.Equal(new MediaIntent(action), IntentParser.Parse(said));

    [Fact]
    public void AcknowledgementsAfterThePlayerAreNotPartOfTheSong() =>
        Assert.Equal(new PlayMusicIntent("Believer", "spotify"), IntentParser.Parse("play Believer on Spotify yeah"));

    [Theory]
    [InlineData("message Tarun on WhatsApp I'm coming yeah", "Tarun", "I'm coming yeah")]
    [InlineData("message Tarun on WhatsApp okay thanks", "Tarun", "okay thanks")]
    [InlineData("tell Tarun that I'm fine thank you", "Tarun", "I'm fine thank you")]
    public void AMessageKeepsEveryWord(string said, string contact, string text) => AssertMessage(said, contact, text);

    [Fact]
    public void TypingKeepsEveryWord() => Assert.Equal(new DictateIntent("see you okay"), IntentParser.Parse("type see you okay"));

    [Theory]
    [InlineData("yes", Answer.Yes)]
    [InlineData("yes okay", Answer.Yes)]
    [InlineData("thats right", Answer.Yes)]
    [InlineData("okay", Answer.Yes)]
    [InlineData("no", Answer.No)]
    [InlineData("no okay", Answer.No)]
    public void YesAndNoAnswersAreUnchanged(string said, Answer answer) => Assert.Equal(answer, ConfirmationParser.Parse(said));

    // 3. An echoed verb

    [Fact]
    public void AnEchoedOpenIsOne() => AssertApp("open open Spotify", CommandVerb.Open, "spotify");

    [Theory]
    [InlineData("message message Tarun on WhatsApp hi")]
    [InlineData("Message, message Tarun on WhatsApp hi")]
    public void AnEchoedMessageIsOne(string said) => AssertMessage(said, "Tarun", "hi");

    [Fact]
    public void AnEchoedPlayIsOne() => Assert.Equal(new PlayMusicIntent("Believer", null), IntentParser.Parse("play play Believer"));

    [Fact]
    public void AnEchoedVerbOpensInTheInterpreter() => Assert.Equal("Spotify", Assert.Single(Run("open open Spotify").Apps).DisplayName);

    [Theory]
    [InlineData("message Tarun on WhatsApp bye bye", "Tarun", "bye bye")]
    [InlineData("message Tarun on WhatsApp no no no", "Tarun", "no no no")]
    public void RepeatsInsideAMessageAreKept(string said, string contact, string text) => AssertMessage(said, contact, text);

    [Fact]
    public void RepeatsInsideASongAreKept() => Assert.Equal(new PlayMusicIntent("Bye Bye Bye", null), IntentParser.Parse("play Bye Bye Bye"));

    // 4. App names and verbs heard wrong

    [Theory]
    [InlineData("message Tarun on what's up I'm late", "Tarun", "I'm late")]
    [InlineData("text Mom on what's app saying hi", "Mom", "hi")]
    [InlineData("message Priya on what sap that I'm outside", "Priya", "I'm outside")]
    [InlineData("send Rahul a message on watts app saying see you", "Rahul", "see you")]
    [InlineData("go to what's up and message Tarun hi", "Tarun", "hi")]
    [InlineData("What's up, message Tarun hi.", "Tarun", "hi")]
    [InlineData("message Tarun on whatsup that I'm late", "Tarun", "I'm late")]
    public void WhatsAppHeardWrongIsRepaired(string said, string contact, string text) => AssertMessage(said, contact, text);

    [Fact]
    public void MessageOnWhatsAppHeardWrongWithNoWordsAsksForThem() =>
        Assert.Equal(new WhatsAppComposeIntent("Tarun"), IntentParser.Parse("message Tarun on what's up"));

    [Theory]
    [InlineData("open what's app")]
    [InlineData("open what's up")]
    public void OpenWhatsAppHeardWrong(string said)
    {
        AssertApp(said, CommandVerb.Open, "whatsapp");
        Assert.Equal("WhatsApp", Assert.Single(Run(said).Apps).DisplayName);
    }

    [Theory]
    [InlineData("message Tarun on WhatsApp what's up", "Tarun", "what's up")]
    [InlineData("WhatsApp Rahul what's up", "Rahul", "what's up")]
    [InlineData("message Tarun saying what's up", "Tarun", "what's up")]
    [InlineData("message Tarun saying I'm on what's up", "Tarun", "I'm on what's up")]
    public void WhatsUpAsAGreetingIsKept(string said, string contact, string text) => AssertMessage(said, contact, text);

    [Theory]
    [InlineData("what's up")]
    [InlineData("what's up with you")]
    [InlineData("what's up guys welcome back to the channel")]
    public void WhatsUpOnItsOwnIsNotWhatsApp(string said) =>
        Assert.False(IntentParser.Parse(said) is WhatsAppMessageIntent or WhatsAppSearchIntent or WhatsAppComposeIntent or WhatsAppLooseIntent or WhatsAppChatIntent);

    [Theory]
    [InlineData("open spotty fy")]
    [InlineData("open spot if I")]
    [InlineData("open Spotify's")]
    [InlineData("launch spot a fly")]
    public void OpenSpotifyHeardWrong(string said) => AssertApp(said, CommandVerb.Open, "spotify");

    [Theory]
    [InlineData("play Believer on spot if I")]
    [InlineData("open spot a fly and play Believer")]
    [InlineData("play Believer on spotty fy")]
    public void PlayOnSpotifyHeardWrong(string said) => Assert.Equal(new PlayMusicIntent("Believer", "spotify"), IntentParser.Parse(said));

    [Theory]
    [InlineData("message Tarun on WhatsApp I'll be on the spot if I can", "Tarun", "I'll be on the spot if I can")]
    [InlineData("tell Mom that I saw a spot a fly", "Mom", "I saw a spot a fly")]
    public void SpotifyRepairStaysOutOfMessages(string said, string contact, string text) => AssertMessage(said, contact, text);

    [Fact]
    public void SpotifyRepairStaysOutOfSearches() =>
        Assert.Equal(new WebSearchIntent("spot a fly"), IntentParser.Parse("search for spot a fly"));

    [Theory]
    [InlineData("play lofi beats on you tube", "lofi beats")]
    [InlineData("open you tube and play lofi beats", "lofi beats")]
    public void YouTubeHeardAsTwoWords(string said, string query) => Assert.Equal(new PlayMusicIntent(query, "youtube"), IntentParser.Parse(said));

    [Fact]
    public void MassageBeforeANameIsMessage() => AssertMessage("massage Tarun on WhatsApp that I'm late", "Tarun", "I'm late");

    [Theory]
    [InlineData("book a massage for Tarun")]
    [InlineData("I need a massage")]
    public void MassageInASentenceIsNotAMessage(string said) =>
        Assert.False(IntentParser.Parse(said) is WhatsAppMessageIntent or WhatsAppLooseIntent or WhatsAppComposeIntent);

    [Theory]
    [InlineData("paws the music")]
    [InlineData("pores the song")]
    [InlineData("Pours the music.")]
    public void PauseHeardWrongBeforeTheMusic(string said) => Assert.Equal(new MediaIntent(MediaAction.Pause), IntentParser.Parse(said));

    [Theory]
    [InlineData("paws")]
    [InlineData("paws of the cat")]
    [InlineData("pours the water")]
    public void PawsElsewhereIsNotPause(string said) => Assert.False(IntentParser.Parse(said) is MediaIntent);

    // 5. Nobody named

    [Theory]
    [InlineData("message on WhatsApp")]
    [InlineData("Send a message on WhatsApp.")]
    [InlineData("yeah message on what's up")]
    public void AMessageToNobodyOpensWhatsAppSearchForTheName(string said) =>
        Assert.Equal(new WhatsAppSearchIntent(""), IntentParser.Parse(said));

    [Fact]
    public void AMessageToSomeoneStillAsksForTheWords() =>
        Assert.Equal(new WhatsAppComposeIntent("Mom"), IntentParser.Parse("message Mom on WhatsApp"));

    // Sequences still split after the repairs

    [Fact]
    public void AnEchoedSequenceSplits() =>
        Assert.Equal(["open open notepad", "close notepad"], CommandSequence.Split("open open notepad then close notepad"));

    [Theory]
    [InlineData("so call me when you're free")]
    [InlineData("call me when you're free")]
    [InlineData("okay call him back later")]
    [InlineData("yeah video call us tonight")]
    public void Talk_about_calling_never_becomes_a_call(string said) =>
        Assert.IsNotType<WhatsAppCallIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("call mom on WhatsApp", "mom")]
    [InlineData("call Tarun", "Tarun")]
    public void A_clean_call_still_works(string said, string contact) =>
        Assert.Equal(contact, Assert.IsType<WhatsAppCallIntent>(IntentParser.Parse(said)).Contact);
}
