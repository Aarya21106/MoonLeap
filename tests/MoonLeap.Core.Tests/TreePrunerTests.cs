using MoonLeap.Core.Agent;

namespace MoonLeap.Core.Tests;

public class TreePrunerTests
{
    internal static UiElement E(string role, string name, int depth, int x = 10, int y = 10, int w = 50, int h = 20, string? value = null,
        bool focused = false, bool password = false, bool enabled = true, string id = "") =>
        new(0, role, name, value, x, y, w, h, enabled, focused, password, id, TreePruner.MakeSelector([], role, id, name), depth);

    [Fact]
    public void KeepsControlsAndTextDropsUnnamedContainers()
    {
        var raw = new[]
        {
            E("window", "App", 0, 0, 0, 800, 600),
            E("pane", "", 1, 0, 0, 800, 600),
            E("button", "Send", 2, 10, 10),
            E("text", "Hello there", 2, 10, 50),
            E("pane", "Sidebar", 2, 0, 100, 100, 400),
            E("edit", "", 2, 10, 80), // unnamed typing field still counts
        };
        var kept = TreePruner.Prune(raw);
        Assert.Equal(["button", "text", "edit"], kept.Select(e => e.Role));
        Assert.Equal([1, 2, 3], kept.Select(e => e.Ref));
    }

    [Fact]
    public void DropsZeroSizeOffWindowAndUnnamedButtons()
    {
        var raw = new[]
        {
            E("window", "App", 0, 0, 0, 800, 600),
            E("button", "Zero", 1, 10, 10, 0, 0),
            E("button", "Elsewhere", 1, 2000, 2000),
            E("button", "", 1, 10, 40),
            E("button", "Ok", 1, 10, 70),
        };
        var kept = TreePruner.Prune(raw, window: new UiRect(0, 0, 800, 600));
        Assert.Equal(["Ok"], kept.Select(e => e.Name));
    }

    [Fact]
    public void CollapsesLabelRepeatingItsButtonAndNestedTwins()
    {
        var raw = new[]
        {
            E("window", "App", 0, 0, 0, 800, 600),
            E("button", "Send", 1, 10, 10),
            E("text", "Send", 2, 12, 12, 30, 15),
            E("button", "Send", 2, 10, 10),    // same box, same name: the inner twin of a wrapper
            E("link", "Pricing", 1, 10, 100),
            E("text", "Pricing", 1, 10, 100),  // a sibling label overlapping the link (web pages)
            E("text", "…", 1, 10, 200),        // decoration
        };
        var kept = TreePruner.Prune(raw);
        Assert.Equal(["button Send", "link Pricing"], kept.Select(e => $"{e.Role} {e.Name}"));
    }

    [Fact]
    public void PasswordValueIsNeverKept()
    {
        var raw = new[] { E("window", "Login", 0, 0, 0, 800, 600), E("edit", "Password", 1, value: "hunter2", password: true) };
        var kept = Assert.Single(TreePruner.Prune(raw));
        Assert.True(kept.IsPassword);
        Assert.Null(kept.Value);
    }

    [Fact]
    public void CapIsRespectedAndKeepsFocusAndControlsFirst()
    {
        var raw = new List<UiElement> { E("window", "App", 0, 0, 0, 2000, 4000) };
        for (int i = 0; i < 300; i++) raw.Add(E("text", $"Line {i}", 1, 10, 10 + i * 12));
        raw.Add(E("button", "Save", 1, 10, 3900));
        raw.Add(E("edit", "Body", 1, 10, 3950, focused: true));
        var kept = TreePruner.Prune(raw, maxElements: 150);
        Assert.Equal(150, kept.Count);
        Assert.Contains(kept, e => e.Name == "Save");
        Assert.Contains(kept, e => e.Name == "Body" && e.Focused);
        Assert.Equal(Enumerable.Range(1, 150), kept.Select(e => e.Ref));
        Assert.Equal(148, kept.Count(e => e.Role == "text"));
    }

    [Fact]
    public void DefaultCapIsTheContractMaximum()
    {
        var raw = new List<UiElement> { E("window", "App", 0, 0, 0, 2000, 9000) };
        for (int i = 0; i < 400; i++) raw.Add(E("button", $"B{i}", 1, 10, 10 + i * 20));
        Assert.Equal(UiSnapshot.MaxElements, TreePruner.Prune(raw).Count);
    }

    [Fact]
    public void ReadingOrderIsTopToBottomThenLeftToRightWithinALine()
    {
        var raw = new[]
        {
            E("window", "App", 0, 0, 0, 800, 600),
            E("button", "Below", 1, 10, 200),
            E("button", "Right", 1, 300, 13), // 3 px lower than "Left": same visual line
            E("button", "Left", 1, 10, 10),
            E("button", "Middle", 1, 150, 11),
        };
        var kept = TreePruner.Prune(raw);
        Assert.Equal(["Left", "Middle", "Right", "Below"], kept.Select(e => e.Name));
        Assert.Equal([1, 2, 3, 4], kept.Select(e => e.Ref));
    }

    [Fact]
    public void ClipFoldsWhitespaceAndCutsAtEighty()
    {
        Assert.Equal("a b c", TreePruner.Clip("  a\n\tb   c  "));
        var clipped = TreePruner.Clip(new string('x', 200));
        Assert.Equal(TreePruner.MaxTextLength, clipped.Length);
        var raw = new[] { E("window", "App", 0, 0, 0, 800, 600), E("edit", new string('n', 120), 1, value: new string('v', 300)) };
        var kept = Assert.Single(TreePruner.Prune(raw));
        Assert.Equal(80, kept.Name.Length);
        Assert.Equal(80, kept.Value!.Length);
    }

    [Fact]
    public void SelectorIsStableAndUsesRoleChainIdAndName()
    {
        var a = TreePruner.MakeSelector(["window", "pane", "list", "group"], "listitem", "Row3", "Pricing");
        Assert.Equal("pane/list/group/listitem#Row3\"Pricing\"", a);
        Assert.Equal(a, TreePruner.MakeSelector(["window", "pane", "list", "group"], "listitem", "Row3", "Pricing"));
    }

    [Theory]
    [InlineData(50000, "button")]
    [InlineData(50004, "edit")]
    [InlineData(50005, "link")]
    [InlineData(50019, "tabitem")]
    [InlineData(50030, "document")]
    [InlineData(50020, "text")]
    [InlineData(50025, "other")]
    public void MapsControlTypes(int controlType, string role) => Assert.Equal(role, TreePruner.RoleOf(controlType));
}
