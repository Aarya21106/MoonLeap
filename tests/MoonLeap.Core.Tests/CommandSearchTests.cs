using MoonLeap.Core.Nlu;
using Xunit;

namespace MoonLeap.Core.Tests;

public class CommandSearchTests
{
    private static readonly CommandSearchIndex Index = new(CommandCatalog.All);

    [Fact]
    public void EverySettingsTargetIsListed()
    {
        foreach (var t in SystemSettings.All)
            Assert.Contains(CommandCatalog.All, e => e.Title == t.Name);
        Assert.All(CommandCatalog.All, e => Assert.NotEmpty(e.Examples));
    }

    [Theory]
    [InlineData("task manager", "Task Manager")]
    [InlineData("open task manager", "Task Manager")]
    [InlineData("close the device manager", "Device Manager")]
    [InlineData("wifi", "Wi-Fi Settings")]
    [InlineData("hey moon wifi", "Wi-Fi Settings")]
    [InlineData("wi-fi", "Wi-Fi Settings")]
    [InlineData("bluetoth", "Bluetooth Settings")]          // typo
    [InlineData("device manger", "Device Manager")]         // typo
    [InlineData("devcie manager", "Device Manager")]        // swapped letters
    [InlineData("crash", "Reliability Monitor")]            // problem, not a name
    [InlineData("blurry text", "ClearType Text Tuner")]
    [InlineData("forget wifi network", "Known Networks")]
    [InlineData("hidden files", "File Explorer Options")]
    [InlineData("night", "Night Light")]
    [InlineData("regedit", "Registry Editor")]
    [InlineData("exclusions", "Security Exclusions")]
    [InlineData("whatsapp", "WhatsApp: message a contact")]
    public void TheRightEntryIsInTheTopThree(string query, string title) =>
        Assert.Contains(title, Index.Search(query).Take(3).Select(e => e.Title));

    [Theory]
    [InlineData("task manager", "Task Manager")]
    [InlineData("services", "Services")]
    [InlineData("registry editor", "Registry Editor")]
    [InlineData("night light", "Night Light")]
    public void AnExactNameIsFirst(string query, string title) => Assert.Equal(title, Index.Search(query)[0].Title);

    [Fact]
    public void EmptyQueryReturnsEverythingAndNonsenseReturnsNothing()
    {
        Assert.Equal(CommandCatalog.All.Count, Index.Search("").Count);
        Assert.Empty(Index.Search("zxqvj"));
        Assert.Empty(Index.Search("open"));
    }

    [Fact]
    public void GroupFilterLimitsResults() =>
        Assert.All(Index.Search("", CommandCatalog.GroupPages), e => Assert.Equal(CommandCatalog.GroupPages, e.Group));

    [Fact]
    public void WeakWordsAloneDoNotFloodTheList()
    {
        var hits = Index.Search("wifi settings");
        Assert.Equal("Wi-Fi Settings", hits[0].Title);
    }
}
