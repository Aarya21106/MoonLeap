using MoonLeap.Core.Ui;

namespace MoonLeap.Core.Tests;

public class NotchPolicyTests
{
    [Theory]
    [InlineData(NotchKind.Listening, true)]
    [InlineData(NotchKind.Thinking, true)]
    [InlineData(NotchKind.Working, true)]
    [InlineData(NotchKind.Idle, false)]
    [InlineData(NotchKind.Success, false)]
    [InlineData(NotchKind.Question, false)]
    public void OnlyLiveStatesRepaintContinuously(NotchKind kind, bool animated) =>
        Assert.Equal(animated, NotchPolicy.IsAnimated(kind));

    [Fact]
    public void ResultsShrinkBackButQuestionsAndWorkStay()
    {
        Assert.Equal(TimeSpan.FromSeconds(2.5), NotchPolicy.Linger(NotchKind.Success, 2.5));
        Assert.Null(NotchPolicy.Linger(NotchKind.Question, 2.5)); // waits for the answer
        Assert.Null(NotchPolicy.Linger(NotchKind.Working, 2.5));
        Assert.Null(NotchPolicy.Linger(NotchKind.Listening, 2.5));
    }

    [Fact]
    public void ProblemsStayLongerThanSuccess()
    {
        Assert.True(NotchPolicy.Linger(NotchKind.Error, 2.5) > NotchPolicy.Linger(NotchKind.Success, 2.5));
        Assert.True(NotchPolicy.Linger(NotchKind.Warning, 2.5) > NotchPolicy.Linger(NotchKind.Success, 2.5));
    }

    [Fact]
    public void ShortTextIsKeptAsIs() => Assert.Equal("open chrome", NotchPolicy.TailForDisplay("  open chrome ", 40));

    [Fact]
    public void LongLiveTranscriptKeepsTheNewestWordsAtAWordBoundary()
    {
        var shown = NotchPolicy.TailForDisplay("please open the settings for the display and also night light now", 30);
        Assert.StartsWith("…", shown);
        Assert.EndsWith("night light now", shown);
        Assert.True(shown.Length <= 30);
        Assert.DoesNotContain("  ", shown);
    }
}
