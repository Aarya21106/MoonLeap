using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>Cases found by running another recogniser's transcripts of the same recordings through the resolver.</summary>
public class ResolverRegressionTests
{
    private static readonly IReadOnlyList<AppEntry> Installed = UtteranceAccuracyTests.LoadCatalog();
    private static readonly IReadOnlyList<AppEntry> Running =
        UtteranceAccuracyTests.RunningNames.Select(n => Installed.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();

    private static string Do(string heard) => UtteranceAccuracyTests.Run(heard, Installed, Running).Action;

    [Theory]
    [InlineData("open vsc", "open|app:Visual Studio Code")]
    [InlineData("open v s c", "open|app:Visual Studio Code")]
    [InlineData("quit vsc", "quit|app:Visual Studio Code")]
    [InlineData("open system environments", "open|settings:Environment Variables")]
    [InlineData("open system environment", "open|settings:Environment Variables")]
    public void ShorthandAndSettingNamesResolve(string heard, string expected) => Assert.Equal(expected, Do(heard));

    [Theory]
    [InlineData("advanced display settings")]
    [InlineData("display settings")]
    [InlineData("environment variables")]
    public void ABareSettingsNameIsNotAGuessedCloseOrOpen(string heard) => Assert.Equal("none", Do(heard));

    [Fact]
    public void AMumbledVerbBeforeASettingsNameIsStillRepaired() => Assert.Equal("close|settings:Display Settings", Do("claude display settings"));

    private static readonly AppEntry[] Contacts = [new("Raghul Class", "1"), new("Julian Class", "3"), new("Priyan Class", "4")];

    [Fact]
    public void ANameFollowedByTheMessageIsSplit()
    {
        var split = ContactResolver.SplitNameAndMessage("Julian Class hi from MoonLeap", Contacts);
        Assert.Equal(("Julian Class", "hi from MoonLeap"), split);
    }

    [Fact]
    public void AMishearingOfTheNameIsStillSplit()
    {
        var split = ContactResolver.SplitNameAndMessage("pre end class hi from moonleap", Contacts);
        Assert.Equal("Priyan Class", ContactResolver.Resolve(split!.Value.Name, Contacts).Contact!.DisplayName);
        Assert.Equal("hi from moonleap", split.Value.Body);
    }

    [Fact]
    public void JustANameIsNotSplit()
    {
        Assert.Null(ContactResolver.SplitNameAndMessage("Julian Class", Contacts));
        Assert.Null(ContactResolver.SplitNameAndMessage("Priyan Class", Contacts));
    }

    [Fact]
    public void NoContactsMeansNoSplit() => Assert.Null(ContactResolver.SplitNameAndMessage("Julian Class hi from MoonLeap", []));
}
