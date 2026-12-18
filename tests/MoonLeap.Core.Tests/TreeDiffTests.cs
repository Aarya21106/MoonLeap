using MoonLeap.Core.Agent;
using static MoonLeap.Core.Tests.TreePrunerTests;

namespace MoonLeap.Core.Tests;

public class TreeDiffTests
{
    private static UiSnapshot Snap(string title, params UiElement[] elements) =>
        new("chrome", title, 42, elements.Select((e, i) => e with { Ref = i + 1 }).ToList(), DateTimeOffset.UnixEpoch);

    [Fact]
    public void NoChangeSaysSo()
    {
        var a = Snap("Inbox", E("button", "Send", 1), E("link", "Pricing", 1));
        Assert.Equal("(no change)\n", TreeDiff.Diff(a, a));
    }

    [Fact]
    public void ReportsAddedRemovedAndChangedRowsOnly()
    {
        var before = Snap("Inbox", E("button", "Send", 1), E("edit", "Search", 1, value: "cats"), E("link", "Old", 1));
        var after = Snap("Inbox", E("edit", "Search", 1, value: "dogs", focused: true), E("button", "Send", 1), E("link", "New", 1));
        var diff = TreeDiff.Diff(before, after);
        Assert.Equal(
            "~ #1 edit \"Search\" value=\"dogs\" focused (was value=\"cats\", not focused)\n" +
            "+ #3 link \"New\"\n" +
            "- #3 link \"Old\"\n", diff);
        Assert.DoesNotContain("Send", diff); // only moved (renumbered), not changed
    }

    [Fact]
    public void NewTitleAddsHeader()
    {
        var diff = TreeDiff.Diff(Snap("Inbox", E("button", "Send", 1)), Snap("Compose", E("button", "Send", 1)));
        Assert.StartsWith("App: chrome · Title: \"Compose\"\n", diff);
    }

    [Fact]
    public void RepeatedSelectorsMatchInOrder()
    {
        var before = Snap("T", E("button", "Connect", 1), E("button", "Connect", 1));
        var after = Snap("T", E("button", "Connect", 1), E("button", "Connect", 1, enabled: false));
        Assert.Equal("~ #2 button \"Connect\" disabled (was enabled)\n", TreeDiff.Diff(before, after));
    }

    [Fact]
    public void PasswordValuesNeverAppearInADiff()
    {
        var before = Snap("Login", E("edit", "Password", 1, value: "abc", password: true));
        var after = Snap("Login", E("edit", "Password", 1, value: "abcdef", password: true));
        var diff = TreeDiff.Diff(before, after);
        Assert.DoesNotContain("abc", diff);
    }
}
