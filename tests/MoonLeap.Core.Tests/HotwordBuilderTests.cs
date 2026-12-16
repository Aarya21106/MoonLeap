using MoonLeap.Speech;

namespace MoonLeap.Core.Tests;

public class HotwordBuilderTests
{
    [Fact]
    public void WritesSpellingVariantsWithScore()
    {
        var lines = HotwordBuilder.PlainLines(["WhatsApp"], 2.0f);
        Assert.Equal(["WhatsApp :2.0", "whatsapp :2.0", "Whatsapp :2.0"], lines);
    }

    [Fact]
    public void LongNamesAlsoBoostTheirDistinctiveWords()
    {
        var lines = HotwordBuilder.PlainLines(["Visual Studio Code", "Spotify Premium"], 1.5f);
        Assert.Contains("Spotify :1.5", lines);          // distinctive word
        Assert.DoesNotContain(lines, l => l.StartsWith("Visual :")); // common words are skipped
    }

    [Fact]
    public void IgnoresTinyNamesAndDuplicatesAndHonoursTheCap()
    {
        var lines = HotwordBuilder.PlainLines(["Go", "Zoom", "zoom", "Zoom"], 2f, maxLines: 4);
        Assert.DoesNotContain(lines, l => l.StartsWith("Go "));
        Assert.Equal(lines.Count, lines.Distinct().Count());
        Assert.True(lines.Count <= 4);
    }

    [Theory]
    [InlineData("Claude", true)]   // "Close" gets heard as "Claude" when it is boosted
    [InlineData("Opener", true)]
    [InlineData("Discord", false)]
    [InlineData("Chrome", false)]
    [InlineData("Opera", false)]
    public void NamesThatSoundLikeACommandWordAreNotBoosted(string name, bool skipped)
    {
        Assert.Equal(skipped, HotwordBuilder.SoundsLikeCommandWord(name));
        Assert.Equal(skipped, HotwordBuilder.PlainLines([name], 1.0f).Count == 0);
    }
}
