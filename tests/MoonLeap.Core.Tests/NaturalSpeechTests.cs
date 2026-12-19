using MoonLeap.Core.Agent;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Dictation;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

/// <summary>Self-corrections, polite wrappers, direction and gesture commands, and misheard command words.</summary>
public class NaturalSpeechTests
{
    private static readonly IReadOnlyList<AppEntry> Installed = UtteranceAccuracyTests.LoadCatalog();
    private static readonly List<AppEntry> Running = UtteranceAccuracyTests.RunningNames.Select(n => Installed.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();

    private static string Act(string said) => UtteranceAccuracyTests.Run(said, Installed, Running).Action;
    private static string Steps(Intent? intent) => intent is InstantIntent i ? string.Join(" ; ", i.Steps.Select(CommandGrammar.Format)) : $"not instant: {intent}";

    // ---- self-corrections in commands ----

    [Theory]
    [InlineData("open chrome no no open notepad", "open notepad")]
    [InlineData("open chrome no no notepad", "open notepad")]
    [InlineData("open spotify, actually, open youtube", "open youtube")]
    [InlineData("play believer, sorry, play thunder", "play thunder")]
    [InlineData("open chrome, I mean notepad", "open notepad")]
    [InlineData("open not chrome, edge", "open edge")]
    [InlineData("open edge, not chrome", "open edge")]
    [InlineData("go to desktop 2, no, 3", "go to desktop 3")]
    [InlineData("go to desktop 2, no, 3, no no, 4", "go to desktop 4")]
    [InlineData("play believer on spotify, no no, on youtube", "play believer on youtube")]
    [InlineData("No, open notepad", "open notepad")]
    [InlineData("open chrome sorry open edge", "open edge")]
    [InlineData("message mom hi no no message dad hi", "message dad hi")]
    [InlineData("close chrome scratch that close notepad", "close notepad")]
    public void ChangesOfMind(string said, string meant) => Assert.Equal(meant, SelfCorrection.Apply(said));

    [Theory]
    [InlineData("no no no")]
    [InlineData("No. No.")]
    [InlineData("never mind")]
    [InlineData("forget it")]
    [InlineData("message mom, no wait.")]
    [InlineData("Message... no wait")]
    [InlineData("open chrome, no wait")]
    [InlineData("play believer, sorry")]
    public void TakenBack(string said)
    {
        Assert.IsType<CancelIntent>(IntentParser.Parse(said));
        Assert.True(SelfCorrection.Cancels(said));
        Assert.Equal("none", Act(said));
    }

    [Theory]
    // Everyday words that are not corrections, and words that are sent or typed: unchanged.
    [InlineData("message mom sorry I'm late")]
    [InlineData("play sorry")]
    [InlineData("play Sorry.")]
    [InlineData("open no man's sky")]
    [InlineData("tell him I mean it")]
    [InlineData("message mom I'm late, sorry, call me later")]
    [InlineData("tell him I'm sorry play it cool")]
    [InlineData("message Tarun on WhatsApp no no no")]
    [InlineData("search for no code tools")]
    [InlineData("type I actually liked it")]
    [InlineData("play wait for it")]
    [InlineData("no need to open chrome")]
    public void LeftAlone(string said) => Assert.Equal(said, SelfCorrection.Apply(said));

    [Fact]
    public void AMessageKeepsItsWords()
    {
        var m = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse("message Tarun on WhatsApp sorry, I mean it"));
        Assert.Equal("sorry, I mean it", m.Text);
    }

    [Theory]
    [InlineData("open chrome no no open notepad", "open|app:Notepad")]
    [InlineData("open chrome, I mean notepad", "open|app:Notepad")]
    [InlineData("close spotify, actually, close notepad", "close|app:Notepad")]
    public void CorrectionsReachTheApp(string said, string action) => Assert.Equal(action, Act(said));

    [Fact]
    public void PlayCorrectionPlaysTheLastSong() =>
        Assert.Equal("thunder", Assert.IsType<PlayMusicIntent>(IntentParser.Parse("play believer, sorry, play thunder")).Query);

    // ---- polite wrappers ----

    [Theory]
    [InlineData("can you see if you can open notepad")]
    [InlineData("could you please try to open notepad")]
    [InlineData("would you mind opening notepad")]
    [InlineData("I was wondering if you could open notepad")]
    [InlineData("do me a favour and open notepad")]
    [InlineData("do me a favor, open notepad")]
    [InlineData("hey moon can you open notepad")]
    [InlineData("is it possible to open notepad")]
    [InlineData("let's open notepad")]
    [InlineData("go ahead and open notepad")]
    [InlineData("are you able to open notepad?")]
    public void WrappersComeOff(string said) => Assert.Equal("open|app:Notepad", Act(said));

    [Theory]
    [InlineData("can you see the error?")]
    [InlineData("could you tell me what this says?")]
    [InlineData("is it possible that chrome crashed?")]
    [InlineData("can you see what's wrong")]
    public void QuestionsKeepTheirWords(string said) => Assert.Equal(said, PoliteWrappers.Strip(said));

    // ---- direction and gesture control ----

    [Theory]
    [InlineData("go left", "press left")]
    [InlineData("go right", "press right")]
    [InlineData("go up", "press up")]
    [InlineData("go down", "press down")]
    [InlineData("move left", "press left")]
    [InlineData("move down 3", "press down ; press down ; press down")]
    [InlineData("press down 3 times", "press down ; press down ; press down")]
    [InlineData("go right two times", "press right ; press right")]
    [InlineData("press tab twice", "press tab ; press tab")]
    [InlineData("tab", "press tab")]
    [InlineData("shift tab", "press shift+tab")]
    [InlineData("next", "press right")]
    [InlineData("previous", "press left")]
    [InlineData("select", "press enter")]
    [InlineData("enter", "press enter")]
    [InlineData("scroll left", "scroll left 5")]
    [InlineData("scroll right a bit", "scroll right 2")]
    [InlineData("swipe up", "press win+tab")]
    [InlineData("move down", "scroll down 5")]
    [InlineData("can you go left", "press left")]
    public void Directions(string said, string steps) => Assert.Equal(steps, Steps(IntentParser.Parse(said)));

    [Fact]
    public void RepeatsAreCapped() => Assert.Equal(InstantCommands.MaxRepeat, Assert.IsType<InstantIntent>(IntentParser.Parse("press down 99 times")).Steps.Count);

    [Theory]
    [InlineData("swipe left", DesktopWhere.Previous)]
    [InlineData("swipe right", DesktopWhere.Next)]
    public void SwipesSwitchDesktops(string said, DesktopWhere where) =>
        Assert.Equal(where, Assert.IsType<DesktopIntent>(IntentParser.Parse(said)).Target.Where);

    [Theory]
    [InlineData("I'll go left at the signal")]
    [InlineData("turn right after the bridge")]
    [InlineData("we should go left here")]
    [InlineData("the next one")]
    [InlineData("go left at the light")]
    [InlineData("press down hard")]
    [InlineData("select a file")]
    [InlineData("swipe right on him")]
    public void TalkIsNotAKey(string said) => Assert.False(IntentParser.Parse(said) is InstantIntent or DesktopIntent, $"{said} -> {IntentParser.Parse(said)}");

    // ---- misheard command words ----

    [Theory]
    [InlineData("open notebook", "open|app:Notepad")]
    [InlineData("open note pad", "open|app:Notepad")]
    [InlineData("open crome", "open|app:Google Chrome")]
    [InlineData("open chrom", "open|app:Google Chrome")]
    [InlineData("clothes chrome", "close|app:Google Chrome")]
    [InlineData("open calculate her", "open|app:Calculator")]
    [InlineData("get rid of chrome", "close|app:Google Chrome")]
    public void MisheardApps(string said, string action) => Assert.Equal(action, Act(said));

    [Fact]
    public void ARealNotebookAppStillWins()
    {
        var installed = Installed.Append(new AppEntry("Notebook", "notebook-app")).ToList();
        var r = CommandInterpreter.Interpret("open notebook", installed, () => Running);
        Assert.Equal("Notebook", r.Apps[0].DisplayName);
    }

    [Fact]
    public void SpotifyInPieces() => Assert.Equal("spotify", Assert.IsType<AppIntent>(IntentParser.Parse("open spot ify")).Command.Target.ToLowerInvariant());

    [Theory]
    [InlineData("new tap", "press ctrl+t")]
    [InlineData("close the tap", "press ctrl+w")]
    [InlineData("scroll town", "scroll down 5")]
    [InlineData("zoom in to", "press ctrl+plus")]
    [InlineData("zoom out too", "press ctrl+minus")]
    public void MisheardKeys(string said, string steps) => Assert.Equal(steps, Steps(IntentParser.Parse(said)));

    [Theory]
    [InlineData("put on believer", "believer")]
    [InlineData("queue up believer", "believer")]
    [InlineData("listen to believer", "believer")]
    [InlineData("start playing believer", "believer")]
    [InlineData("play believer for me", "believer")]
    [InlineData("play right now", "right now")]
    public void OtherWaysToPlay(string said, string query) => Assert.Equal(query, Assert.IsType<PlayMusicIntent>(IntentParser.Parse(said)).Query);

    [Theory]
    [InlineData("put on your shoes")]
    [InlineData("listen to me")]
    [InlineData("put on weight")]
    public void NotMusic(string said) => Assert.IsNotType<PlayMusicIntent>(IntentParser.Parse(said));

    // ---- dictation ----

    private static string Dictate(string said, bool fix = true) =>
        DictationFormatter.Format(said, new DictationOptions(DictationStyle.Default, true, true, [], [], false, fix)).PlainText;

    [Theory]
    [InlineData("Let's meet at 5, no, 6 pm.", "Let's meet at 6 pm.")]
    [InlineData("The report is due Monday, I mean Tuesday.", "The report is due Tuesday.")]
    [InlineData("We need 5, sorry, 6 chairs.", "We need 6 chairs.")]
    [InlineData("It's red, I mean blue.", "It's blue.")]
    [InlineData("Send it to John, I mean Mike.", "Send it to Mike.")]
    [InlineData("Hi Sam. Scratch that. Hello Sam.", "Hello Sam.")]
    [InlineData("First line. Hi Sam. Scratch that. Hello Sam.", "First line. Hello Sam.")]
    public void DictationFixesChangesOfMind(string said, string typed) => Assert.Equal(typed, Dictate(said));

    [Theory]
    [InlineData("No, I don't think so.")]
    [InlineData("I'm sorry, I can't make it.")]
    [InlineData("I mean, it's fine.")]
    [InlineData("Well, I mean, it's fine.")]
    [InlineData("I actually liked it.")]
    [InlineData("I'd rather stay.")]
    [InlineData("Wait for me at the gate.")]
    [InlineData("I love you, I mean it.")]
    [InlineData("I said, no, thanks.")]
    [InlineData("I want to scratch that itch.")]
    [InlineData("It was, actually, pretty good.")]
    public void DictationLeavesOrdinaryWords(string said) => Assert.Equal(said, Dictate(said));

    [Fact]
    public void DictationCorrectionsCanBeTurnedOff() => Assert.Equal("Let's meet at 5, no, 6 pm.", Dictate("Let's meet at 5, no, 6 pm.", fix: false));

    [Fact]
    public void DictationSettingDefaultsOn() => Assert.True(new DictationSettings().FixCorrections);
}
