using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class ShortTalkTests
{
    private static readonly AppEntry[] Apps =
    [
        new("Google Chrome", "chrome"), new("Recovery Drive", "rd"), new("Visual Studio Code", "code"), new("WhatsApp", "wa"),
        new("WezTerm", "wez"), new("Wuthering Waves", "ww"), new("Snipping Tool", "snip"), new("Microsoft Store", "ms"),
        new("Calculator", "calc"), new("Notepad", "np"), new("Spotify", "sp"), new("File Explorer", "fe"), new("Settings", "set"),
    ];

    // Short everyday phrases that start with a command word: MoonLeap may ask "did you mean ...?" (nothing runs without a yes), but must never act on its own.
    [Theory]
    [InlineData("hope that works")]
    [InlineData("start the day")]
    [InlineData("run away from it")]
    [InlineData("stop it now")]
    [InlineData("end of story")]
    [InlineData("cost of living")]
    [InlineData("close the door")]
    [InlineData("open the window")]
    [InlineData("shut up")]
    [InlineData("exit strategy")]
    public void EverydayPhrasesNeverRunAnApp(string said)
    {
        var r = CommandInterpreter.Interpret(said, Apps, () => Apps, a => a.DisplayName == "Google Chrome" ? 0.18 : 0);
        Assert.True(r.Kind != InterpretationKind.Execute, $"{said}: {r.Kind} {r.Message}");
    }
}
