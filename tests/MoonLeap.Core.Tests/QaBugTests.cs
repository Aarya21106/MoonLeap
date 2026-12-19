using MoonLeap.Core.Apps;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>The live QA bug list: each line is a sentence that did the wrong thing.</summary>
public class QaBugTests
{
    private static readonly IReadOnlyList<AppEntry> Installed = UtteranceAccuracyTests.LoadCatalog();
    private static readonly List<AppEntry> Running = UtteranceAccuracyTests.RunningNames.Select(n => Installed.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();
    private static string Act(string said) => UtteranceAccuracyTests.Run(said, Installed, Running).Action;

    [Theory]
    [InlineData("lock the computer", PowerAction.Lock)]
    [InlineData("lock my pc", PowerAction.Lock)]
    [InlineData("put the computer to sleep", PowerAction.Sleep)]
    [InlineData("shut down the computer", PowerAction.ShutDown)]
    [InlineData("restart the pc", PowerAction.Restart)]
    [InlineData("sign out", PowerAction.SignOut)]
    public void Power(string said, PowerAction action)
    {
        var p = Assert.IsType<PowerIntent>(IntentParser.Parse(said));
        Assert.Equal(action, p.Action);
        Assert.Equal(action != PowerAction.Lock, p.NeedsConfirmation);
    }

    [Theory]
    [InlineData("i locked the computer")]
    [InlineData("should i restart the pc")]
    [InlineData("restart")]
    public void NotPower(string said) => Assert.IsNotType<PowerIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("close computer")]
    [InlineData("close music")]
    [InlineData("open volume")]
    [InlineData("close it")]
    [InlineData("open pc")]
    public void GenericWordsNameNoApp(string said) => Assert.Equal("none", Act(said));

    [Theory]
    [InlineData("crank up the volume", MediaAction.VolumeUp)]
    [InlineData("bump up the volume", MediaAction.VolumeUp)]
    [InlineData("kill the music", MediaAction.Stop)]
    public void MediaBeforeApps(string said, MediaAction action) => Assert.Equal(action, Assert.IsType<MediaIntent>(IntentParser.Parse(said)).Action);

    [Theory]
    [InlineData("set volume to 40", 40)]
    [InlineData("set the volume to 75 percent", 75)]
    [InlineData("volume 20", 20)]
    public void VolumeLevel(string said, int percent) => Assert.Equal(percent, Assert.IsType<VolumeSetIntent>(IntentParser.Parse(said)).Percent);

    [Theory]
    [InlineData("open youtube", "https://www.youtube.com")]
    [InlineData("open spotify actually open youtube", "https://www.youtube.com")]
    [InlineData("open gmail", "https://mail.google.com")]
    public void KnownSites(string said, string url) =>
        Assert.Equal(url, EverydayIntents.SiteFor(Assert.IsType<AppIntent>(IntentParser.Parse(said)).Command)!.Url);

    [Fact]
    public void ADomainWithoutABrowserOpensTheSite()
    {
        Assert.Equal("https://example.com", Assert.IsType<OpenSiteIntent>(IntentParser.ParseWithoutInstant("go to example.com")).Url);
        Assert.IsType<OpenSiteIntent>(Assert.IsType<InstantIntent>(IntentParser.Parse("go to example.com")).Fallback);
    }

    [Theory]
    [InlineData("search youtube for cat videos", "YouTube", "cat videos")]
    [InlineData("youtube la search pannu tamil songs", "YouTube", "tamil songs")]
    [InlineData("search amazon for headphones", "Amazon", "headphones")]
    [InlineData("search for linux on wikipedia", "Wikipedia", "linux")]
    [InlineData("github search moonleap", "GitHub", "moonleap")]
    public void SiteSearch(string said, string site, string query)
    {
        var s = Assert.IsType<SiteSearchIntent>(IntentParser.Parse(said));
        Assert.Equal(site, s.Site);
        Assert.Equal(query, s.Query);
        Assert.StartsWith("https://", s.Url);
    }

    [Theory]
    [InlineData("find hello")]
    [InlineData("search this page for hello")]
    public void FindOnPage(string said) => Assert.Equal("press ctrl+f", MoonLeap.Core.Agent.CommandGrammar.Format(Assert.IsType<InstantIntent>(IntentParser.Parse(said)).Command));

    [Theory]
    [InlineData("find my resume")]
    [InlineData("find the report.pdf")]
    public void FindingFilesIsNotFindOnPage(string said) => Assert.IsNotType<InstantIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("should i open chrome")]
    [InlineData("i opened chrome yesterday")]
    [InlineData("my friend closed notepad")]
    [InlineData("i hate opening calculator")]
    [InlineData("the song was nice")]
    [InlineData("did you close spotify")]
    public void TalkNeverActsNorReachesABrain(string said)
    {
        Assert.Equal("none", Act(said));
        Assert.True(Talk.IsTalk(said));
        Assert.False(CommandRewriter.WorthAsking(said));
    }

    [Theory]
    [InlineData("i want to open chrome")]
    [InlineData("open chrome")]
    [InlineData("can you open chrome")]
    [InlineData("what time is it")]
    public void RequestsAreNotTalk(string said) => Assert.False(Talk.IsTalk(said));

    [Fact]
    public void TheObjectCarriesAcrossACorrection() => Assert.Equal("minimize|app:Google Chrome", Act("close chrome wait no minimize it"));

    [Theory]
    [InlineData("open calculater")]
    [InlineData("um uh open the uh calculator thing")]
    public void ThePlainAppWinsOverALongerName(string said)
    {
        var installed = Installed.Append(new AppEntry("Calculator Tools 9.0", "calc-tools")).ToList();
        var r = CommandInterpreter.Interpret(said, installed, () => Running);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal("Calculator", r.Apps[0].DisplayName);
    }

    [Theory]
    [InlineData("what time is it", false)]
    [InlineData("what's the time", false)]
    [InlineData("what's the date today", true)]
    public void TimeAndDate(string said, bool date) => Assert.Equal(date, Assert.IsType<TimeIntent>(IntentParser.Parse(said)).Date);

    [Theory]
    [InlineData("open the thing i use for music")]
    [InlineData("open my music app")]
    public void MusicAppMeansSpotify(string said)
    {
        var installed = Installed.Append(new AppEntry("Spotify", "spotify")).ToList();
        var r = CommandInterpreter.Interpret(said, installed, () => Running);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal("Spotify", r.Apps[0].DisplayName);
    }
}
