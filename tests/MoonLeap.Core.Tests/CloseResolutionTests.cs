using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class CloseResolutionTests
{
    // The running apps from a real session.
    private static readonly AppEntry[] Running =
    [
        new("WhatsApp", "WhatsApp.Root", ["WhatsApp.Root"]), new("Google Chrome", "chrome", ["chrome"]),
        new("Visual Studio Code", "Code", ["Code"]), new("Terminal", "WindowsTerminal"), new("Gemini", "gemini"),
        new("Cursor", "Cursor"), new("Settings", "SystemSettings"), new("Microsoft Store", "uwp:1"),
        new("WezTerm", "wezterm-gui"), new("Everything", "Everything"), new("Services", "services"),
    ];

    private static Interpretation Close(string said, Func<AppEntry, double>? prior = null) =>
        CommandInterpreter.Interpret(said, [], () => Running, prior);

    [Theory]
    [InlineData("Yes", Answer.Yes)]
    [InlineData("yeah, do it", Answer.Yes)]
    [InlineData("Yep.", Answer.Yes)]
    [InlineData("go ahead", Answer.Yes)]
    [InlineData("No.", Answer.No)]
    [InlineData("nope", Answer.No)]
    [InlineData("never mind", Answer.No)]
    [InlineData("cancel", Answer.No)]
    [InlineData("close chrome", Answer.None)]
    [InlineData("yes please close the other one as well now", Answer.None)] // too long: treated as a command
    [InlineData("", Answer.None)]
    public void ReadsSpokenYesAndNo(string said, Answer expected) =>
        Assert.Equal(expected, ConfirmationParser.Parse(said));

    [Theory]
    [InlineData("Yes.", true)]
    [InlineData("no no", true)]
    [InlineData("Okay, sure", true)]
    [InlineData("stop", true)]
    [InlineData("stop Spotify", false)] // a command that happens to start with a no-word
    [InlineData("send it", false)]
    [InlineData("close chrome", false)]
    [InlineData("", false)]
    public void TellsAStrayAnswerFromACommand(string said, bool bare) =>
        Assert.Equal(bare, ConfirmationParser.IsBareAnswer(said));

    [Theory]
    [InlineData("Close what's up.")]      // real mishearings of "WhatsApp" from the session logs
    [InlineData("Close watch up.")]
    public void ClosesTheRunningAppForCommonMishearings(string said)
    {
        var r = Close(said);
        Assert.NotEqual(InterpretationKind.NotFound, r.Kind);
        Assert.Equal("WhatsApp", r.Apps[0].DisplayName);
    }

    [Fact]
    public void RecentlyUsedAppWinsAnAmbiguousMishearing()
    {
        // "drove" sounds about as much like Recovery Drive as like Chrome; Chrome is what the user opens all the time.
        AppEntry[] installed = [new("Recovery Drive", "rd"), new("Google Chrome", "chrome")];
        Func<AppEntry, double> prior = a => a.DisplayName == "Google Chrome" ? UsagePrior.Compute(20, TimeSpan.FromMinutes(1)) : 0;
        Assert.Equal("Recovery Drive", AppMatcher.Rank("drove", installed)[0].App.DisplayName);
        Assert.Equal("Google Chrome", AppMatcher.Rank("drove", installed, prior)[0].App.DisplayName);
    }

    [Fact]
    public void PriorNeverRescuesAnUnrelatedApp()
    {
        Func<AppEntry, double> prior = a => a.DisplayName == "Gemini" ? 0.18 : 0;
        Assert.Equal(InterpretationKind.NotFound, Close("close zzzqx", prior).Kind);
    }

    [Fact]
    public void ClearCloseMatchRunsWithoutAsking()
    {
        Assert.Equal(InterpretationKind.Execute, Close("close chrome").Kind);
        Assert.Equal(InterpretationKind.Execute, CommandInterpreter.Interpret("quit chrome", [], () => Running).Kind);
    }

    [Fact]
    public void UsagePriorGrowsWithRecencyAndFrequencyButIsCapped()
    {
        Assert.True(UsagePrior.Compute(1, TimeSpan.FromMinutes(1)) > UsagePrior.Compute(1, TimeSpan.FromHours(5)));
        Assert.True(UsagePrior.Compute(20, null) > UsagePrior.Compute(1, null));
        Assert.True(UsagePrior.Compute(1000, TimeSpan.FromMinutes(1)) <= 0.18 + 1e-9);
        Assert.Equal(0, UsagePrior.Compute(0, null));
    }
}
