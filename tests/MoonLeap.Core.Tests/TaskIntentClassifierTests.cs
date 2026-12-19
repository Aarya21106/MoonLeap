using MoonLeap.Core.Agent;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;
using Xunit;

namespace MoonLeap.Core.Tests;

public class TaskIntentClassifierTests
{
    [Theory]
    [InlineData("i opened chrome yesterday")]
    [InlineData("the song was nice")]
    [InlineData("my friend closed notepad")]
    [InlineData("opened chrome")]
    [InlineData("did i close chrome")]
    [InlineData("what time is it")]
    [InlineData("thanks")]
    [InlineData("hello moon")]
    [InlineData("lol")]
    public void NotATaskNeverStartsTheAgentOrARewrite(string said)
    {
        var v = TaskIntentClassifier.Classify(said);
        Assert.False(v.MayStartAgent);
        Assert.False(v.MayRewrite);
    }

    [Theory]
    [InlineData("could you get the calculator up")]
    [InlineData("throw on some taylor swift")]
    [InlineData("take a screenshot")]
    [InlineData("please fill in the form with my name")]
    [InlineData("i want to open the file i downloaded yesterday")]
    [InlineData("spotify la believer podu")]
    [InlineData("amma ku whatsapp la message anuppu naan late ah varen")]
    public void OrdersAreTasks(string said) => Assert.True(TaskIntentClassifier.Classify(said).MayStartAgent);

    [Fact]
    public void SmallTalkGetsAShortReply() => Assert.Equal("You're welcome", TaskIntentClassifier.Classify("thank you").Reply);

    [Theory]
    [InlineData("fill in the form", "chrome", true)]
    [InlineData("fill in this form", "chrome", false)]
    [InlineData("click submit here", "chrome", false)]
    [InlineData("add a row in excel", "EXCEL", false)]
    [InlineData("search tabs in edge", "msedge", false)]
    [InlineData("press equals in calculator", "CalculatorApp", false)]
    public void ConfirmsAWindowTheUserDidNotName(string said, string app, bool expected) =>
        Assert.Equal(expected, TaskIntentClassifier.NeedsWindowConfirm(said, app));

    [Theory]
    [InlineData("take a screenshot", "win+printscreen")]
    [InlineData("screenshot", "win+printscreen")]
    [InlineData("snip", "win+shift+s")]
    public void ScreenshotIsAnInstantCommand(string said, string keys)
    {
        var i = InstantCommands.Parse(said);
        Assert.NotNull(i);
        Assert.Equal(keys, Assert.IsType<MoonLeap.Core.Agent.PressCommand>(Assert.IsType<InstantIntent>(i).Command).Keys);
    }

    [Fact]
    public void RewritePromptKeepsTheFrontAppAsContextOnly()
    {
        var r = CommandRewriter.BuildRequest("could you get the calculator up", "Antigravity");
        var system = r.Messages[0].Content;
        Assert.Contains("context only", system);
        Assert.Contains("never as the app to open or play on", system);
        Assert.Contains("-> open calculator", system);
        Assert.Contains("-> play taylor swift on spotify", system);
        Assert.Contains("App in front (only for this/it/here): Antigravity", r.Messages[1].Content);
        Assert.NotNull(IntentParser.Parse("open calculator"));
        Assert.NotNull(IntentParser.Parse("play taylor swift on spotify"));
    }
}
