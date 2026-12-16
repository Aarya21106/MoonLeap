using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class CommandInterpreterTests
{
    private static readonly AppEntry[] Installed =
    [
        new("Google Chrome", "chrome-id"), new("Visual Studio Code", "code-id"), new("WhatsApp", "wa-id"),
        new("Claude", "claude-id"), new("ChatGPT", "gpt-id"), new("Microsoft Store", "store-id"),
        new("File Explorer", "fe-id"), new("Microsoft Edge", "edge-id"), new("Spotify", "spotify-id"),
        new("WinUI 3 Gallery", "winui-id"), new("Terminal", "term-id"), new("Settings", "set-id"),
    ];

    private static readonly AppEntry[] Running =
    [
        new("Google Chrome", "chrome", ["chrome"]), new("Microsoft Edge", "msedge", ["msedge"]),
        new("Visual Studio Code", "Code", ["Code"]), new("Spotify", "Spotify", ["Spotify"]),
    ];

    private static Interpretation Run(string text) =>
        CommandInterpreter.Interpret(text, Installed, () => Running);

    [Theory]
    [InlineData("Open V S Code.", "Visual Studio Code")]          // spelled-out letters from the real recording
    [InlineData("open vs code", "Visual Studio Code")]
    [InlineData("Launch chrome please", "Google Chrome")]
    [InlineData("Can you open WhatsApp?", "WhatsApp")]
    [InlineData("um, open, uh, Spotify", "Spotify")]
    [InlineData("open the chat GPT app", "ChatGPT")]
    [InlineData("open edge", "Microsoft Edge")]
    [InlineData("Open Cloud", "Claude")]                          // heard "Cloud" for "Claude"
    [InlineData("open Claud", "Claude")]
    public void OpensTheRightApp(string said, string expected)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(CommandVerb.Open, r.Verb);
        Assert.Equal(expected, Assert.Single(r.Apps).DisplayName);
    }

    [Theory]
    [InlineData("open chrome, no wait, edge", "Microsoft Edge")]
    [InlineData("open Chrome. Actually, Spotify.", "Spotify")]
    [InlineData("open chrome I mean open WhatsApp", "WhatsApp")]
    public void SelfCorrectionUsesTheLastTarget(string said, string expected)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(expected, r.Apps[0].DisplayName);
    }

    [Fact]
    public void MisheardChromeIsConfirmedNotGuessed()
    {
        var r = Run("Open Clome.");                               // real mis-hearing of "Chrome"
        Assert.NotEqual(InterpretationKind.NotFound, r.Kind);
        Assert.Contains(r.Apps, a => a.DisplayName == "Google Chrome");
    }

    [Theory]
    [InlineData("close chrome", "chrome")]
    [InlineData("Close V S Code", "Code")]
    [InlineData("close the vs code app", "Code")]
    public void ClosesRunningApps(string said, string processName)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(CommandVerb.Close, r.Verb);
        Assert.Equal(processName, Assert.Single(r.Apps).Id);
    }

    [Theory]
    [InlineData("Closed Microsoft Store.", CommandVerb.Close)]                        // real transcripts that failed
    [InlineData("I want you to close Microsoft's store.", CommandVerb.Close)]
    [InlineData("I need you to open Spotify", CommandVerb.Open)]
    [InlineData("Go ahead and launch chrome", CommandVerb.Open)]
    [InlineData("opening WhatsApp", CommandVerb.Open)]
    public void UnderstandsNaturalPhrasing(string said, CommandVerb verb)
    {
        var parsed = CommandParser.Parse(said);
        Assert.NotNull(parsed);
        Assert.Equal(verb, parsed.Verb);
    }

    [Fact]
    public void PossessiveStoreNameStillFindsTheStore()
    {
        AppEntry[] running = [new("Microsoft Store", "uwp:1"), new("Google Chrome", "chrome")];
        var r = CommandInterpreter.Interpret("I want you to close Microsoft's store.", Installed, () => running);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal("uwp:1", Assert.Single(r.Apps).Id);
    }

    [Fact]
    public void CloseAllBrowsersTargetsEveryRunningBrowser()
    {
        var r = Run("close all browsers");
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(["chrome", "msedge"], r.Apps.Select(a => a.Id).Order().ToArray());
    }

    [Fact]
    public void ClosingSomethingNotRunningIsNotFound()
    {
        Assert.Equal(InterpretationKind.NotFound, Run("close WhatsApp").Kind);
    }

    [Theory]
    [InlineData("quit spotify")]
    [InlineData("exit spotify")]
    public void QuitEndsTheAppCompletely(string said)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(CommandVerb.Quit, r.Verb);
        Assert.Equal("Spotify", Assert.Single(r.Apps).Id);
    }

    [Fact]
    public void KillIsAForceClose() => Assert.Equal(CommandVerb.ForceClose, Run("kill chrome").Verb);

    [Theory]
    [InlineData("open app")]
    [InlineData("what's the weather")]
    [InlineData("")]
    public void UnparseableInputIsNotUnderstood(string said) =>
        Assert.Equal(InterpretationKind.NotUnderstood, Run(said).Kind);

    [Fact]
    public void UnknownAppIsNotFoundRatherThanAWildGuess() =>
        Assert.Equal(InterpretationKind.NotFound, Run("open zzzqx").Kind);

    [Theory]
    [InlineData("claude", "cloud")]
    [InlineData("winget", "vinget")]
    public void SoundAlikesShareASkeleton(string a, string b) =>
        Assert.Equal(Phonetics.Skeleton(a), Phonetics.Skeleton(b));

    [Fact]
    public void ProcessTreeIncludesGrandchildrenButNotSiblings()
    {
        ProcessNode[] all =
        [
            new(10, 1, "RiotClientServices"), new(11, 10, "RiotClientUx"), new(12, 11, "VALORANT-Win64-Shipping"),
            new(20, 1, "chrome"), new(21, 20, "chrome"),
        ];
        var pids = ProcessTree.WithDescendants(all, [10]);
        Assert.Equal([10u, 11u, 12u], pids.Order().ToArray());
    }
}
