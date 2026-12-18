using MoonLeap.Core.Agent;
using static MoonLeap.Core.Tests.TreePrunerTests;

namespace MoonLeap.Core.Tests;

public class TreeTextTests
{
    private static UiSnapshot Snap(params UiElement[] elements) =>
        new("chrome", "Inbox - Gmail", 42, elements.Select((e, i) => e with { Ref = i + 1 }).ToList(), DateTimeOffset.UnixEpoch);

    [Fact]
    public void RendersHeaderAndRows()
    {
        var text = TreeText.Render(Snap(
            E("link", "Pricing", 1),
            E("edit", "Search", 1, value: "cats", focused: true),
            E("button", "Send", 1, enabled: false)));
        Assert.Equal(
            "App: chrome · Title: \"Inbox - Gmail\"\n" +
            "#1 link \"Pricing\"\n" +
            "#2 edit \"Search\" value=\"cats\" focused\n" +
            "#3 button \"Send\" disabled\n", text);
    }

    [Fact]
    public void BoundsAreOptional()
    {
        var snap = Snap(E("button", "Send", 1, 5, 6, 70, 30));
        Assert.DoesNotContain("@", TreeText.Render(snap));
        Assert.Contains("#1 button \"Send\" @5,6 70x30", TreeText.Render(snap, withBounds: true));
    }

    [Fact]
    public void PasswordValueIsNeverRenderedEvenIfTheSnapshotHoldsOne()
    {
        var text = TreeText.Render(Snap(E("edit", "Password", 1, value: "hunter2", password: true)));
        Assert.DoesNotContain("hunter2", text);
        Assert.Contains("#1 edit \"Password\" password", text);
    }

    [Fact]
    public void QuotesAndNewlinesCannotBreakARow()
    {
        var row = TreeText.Row(E("text", "say \"hi\"\nnow", 1) with { Ref = 3 });
        Assert.Equal("#3 text \"say 'hi' now\"", row);
    }

    [Fact]
    public void EstimatesAboutFourCharactersPerToken()
    {
        Assert.Equal(0, TreeText.EstimateTokens(""));
        Assert.Equal(1, TreeText.EstimateTokens("abcd"));
        Assert.Equal(25, TreeText.EstimateTokens(new string('x', 100)));
    }
}
