using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class SafetyTests
{
    [Theory]
    [InlineData("node")]
    [InlineData("git")]
    [InlineData("icacls")]
    [InlineData("mmc")]
    [InlineData("python.exe")]
    [InlineData("powershell")]
    public void SharedProgramsAreNeverTreatedAsPartOfAnApp(string name) => Assert.True(SharedProcesses.IsShared(name));

    [Theory]
    [InlineData("Cursor")]
    [InlineData("WhatsApp.Root")]
    [InlineData("Riot Client")]
    public void RealAppProcessesAreNotShared(string name) => Assert.False(SharedProcesses.IsShared(name));

    [Theory]
    [InlineData("water", true)]            // plausible mishearing of an app name
    [InlineData("closer", true)]
    [InlineData("what up", true)]
    [InlineData("close it", false)]         // a command, learned by mistake in a real session
    [InlineData("open", false)]
    [InlineData("it", false)]
    [InlineData("the app", false)]
    [InlineData("open the thing and close that", false)]
    public void OnlySensibleNicknamesAreLearned(string spoken, bool expected) =>
        Assert.Equal(expected, AliasPolicy.IsLearnable(spoken));

    [Fact]
    public void TwoSoundMatchesAreNotCertain()
    {
        // "what" and "with" share only the consonants "vt"; this launched Windows Firewall in a real session.
        AppEntry[] apps = [new("Windows Defender Firewall with Advanced Security", "fw"), new("WhatsApp", "wa")];
        var ranked = AppMatcher.Rank("what", apps);
        Assert.True(ranked[0].Score < CommandInterpreter.ExecuteThreshold);
    }

    [Fact]
    public void OpenWhatAppDoesNotLaunchFirewall()
    {
        AppEntry[] apps = [new("Windows Defender Firewall with Advanced Security", "fw"), new("WhatsApp", "wa")];
        var r = CommandInterpreter.Interpret("open What app", apps, () => []);
        Assert.NotEqual(InterpretationKind.Execute, r.Kind);
    }

    [Fact]
    public void ProperNamesStillMatchWithShortSkeletons()
    {
        AppEntry[] apps = [new("Visual Studio Code", "c"), new("Microsoft Edge", "e")];
        Assert.Equal("Visual Studio Code", CommandInterpreter.Interpret("open code", apps, () => []).Apps[0].DisplayName);
        Assert.Equal("Microsoft Edge", CommandInterpreter.Interpret("open edge", apps, () => []).Apps[0].DisplayName);
    }
}
