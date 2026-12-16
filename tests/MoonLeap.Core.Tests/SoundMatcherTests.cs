using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class SoundMatcherTests
{
    private static readonly AppEntry[] Installed =
    [
        new("Google Chrome", "chrome"), new("Recovery Drive", "rd"), new("GPUView", "gpu"), new("Visual Studio Code", "code"),
        new("WhatsApp", "wa"), new("WezTerm", "wez"), new("Wuthering Waves", "ww"), new("Snipping Tool", "snip"),
        new("Microsoft Store", "ms"), new("Microsoft Edge", "edge"), new("Calculator", "calc"), new("Notepad", "np"),
        new("Spotify", "sp"), new("File Explorer", "fe"),
    ];

    // Real mishearings from the session logs, and the app that was meant.
    [Theory]
    [InlineData("grove", "Google Chrome")]
    [InlineData("probe", "Google Chrome")]
    [InlineData("room", "Google Chrome")]
    [InlineData("troom", "Google Chrome")]
    [InlineData("crow", "Google Chrome")]
    [InlineData("grow", "Google Chrome")]
    [InlineData("we escort", "Visual Studio Code")]
    [InlineData("watering waves", "Wuthering Waves")]
    [InlineData("muttering waves", "Wuthering Waves")]
    [InlineData("with the ring waves", "Wuthering Waves")]
    [InlineData("sipping tool", "Snipping Tool")]
    [InlineData("slipping tool", "Snipping Tool")]
    [InlineData("what's up", "WhatsApp")]
    [InlineData("spot a fly", "Spotify")]
    [InlineData("note pad", "Notepad")]
    public void RanksTheIntendedAppFirstBySound(string heard, string meant) =>
        Assert.Equal(meant, AppMatcher.Rank(heard, Installed)[0].App.DisplayName);

    [Fact]
    public void SimilarSoundsScoreHigherThanUnrelatedOnes()
    {
        Assert.True(SoundMatcher.Compare("chrome", "grove") > SoundMatcher.Compare("chrome", "code") + 0.2);
        Assert.True(SoundMatcher.Compare("claude", "cloud") > 0.8);
        Assert.Equal(1.0, SoundMatcher.Compare("chrome", "chrome"));
    }

    [Fact]
    public void UnknownNamesStillGetASensibleSound()
    {
        // Not in the dictionary: spelled out by rules.
        Assert.True(SoundMatcher.Compare("valorant", "valorent") > 0.85);
        Assert.True(SoundMatcher.Compare("zzzqx", "chrome") < 0.4);
    }

    [Fact]
    public void FrequentlyUsedAppOpensWithoutAskingWhenItClearlySoundsBest()
    {
        Func<AppEntry, double> prior = a => a.DisplayName == "Google Chrome" ? UsagePrior.Compute(20, TimeSpan.FromMinutes(1)) : 0;
        var heard = CommandInterpreter.Interpret("open probe", Installed, () => [], prior);
        Assert.Equal(InterpretationKind.Execute, heard.Kind);
        Assert.Equal("Google Chrome", heard.Apps[0].DisplayName);

        // Without that history it is only a suggestion.
        Assert.Equal(InterpretationKind.Confirm, CommandInterpreter.Interpret("open probe", Installed, () => []).Kind);
    }

    [Fact]
    public void AnAmbiguousSoundStillAsksWithoutRealHabit()
    {
        // "drove" sounds as much like Recovery Drive as like Chrome, and Chrome was used once, long ago.
        Func<AppEntry, double> prior = a => a.DisplayName == "Google Chrome" ? UsagePrior.Compute(1, TimeSpan.FromDays(2)) : 0;
        Assert.Equal(InterpretationKind.Confirm, CommandInterpreter.Interpret("open drove", Installed, () => [], prior).Kind);
        // A word that really is an app name is not overruled by a favourite.
        Func<AppEntry, double> fav = a => a.DisplayName == "Google Chrome" ? UsagePrior.Compute(20, TimeSpan.FromMinutes(1)) : 0;
        Assert.Equal("Recovery Drive", CommandInterpreter.Interpret("open drive", Installed, () => [], fav).Apps[0].DisplayName);
    }
}
