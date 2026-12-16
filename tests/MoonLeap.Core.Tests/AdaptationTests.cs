using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class AdaptationTests
{
    [Fact]
    public void NicknameIsLearnedOnTheSecondConfirmationOnly()
    {
        var counter = new ConfirmationCounter();
        Assert.False(counter.Record("this file", "Discord"));
        Assert.True(counter.Record("This  file", "Discord"));   // same phrase, same target
        Assert.False(counter.Record("this file", "Discord"));   // counting starts over after it is learned
    }

    [Fact]
    public void DifferentTargetsDoNotAddUp()
    {
        var counter = new ConfirmationCounter();
        Assert.False(counter.Record("this file", "Discord"));
        Assert.False(counter.Record("this file", "File Explorer"));
    }

    [Theory]
    [InlineData("open this one")]
    [InlineData("close it")]
    [InlineData("open that")]
    public void VagueTargetsAreNotLookedUp(string said)
    {
        var apps = new[] { new AppEntry("Word", "w"), new AppEntry("Visual Studio", "vs") };
        var r = CommandInterpreter.Interpret(said, apps, () => apps);
        Assert.Equal(InterpretationKind.NotUnderstood, r.Kind);
    }
}
