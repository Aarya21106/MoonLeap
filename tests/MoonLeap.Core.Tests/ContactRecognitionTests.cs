using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>A phone book where many names end in the same word ("... Class"), which is how the real one looks.</summary>
public class ContactRecognitionTests
{
    private static AppEntry[] Book() =>
    [
        new("Priyan Class", "1"), new("Julian Class", "2"), new("Tharun Class", "3"), new("Arjun Class", "4"), new("Hari Class", "5"),
        new("Rohan Class", "6"), new("Aanish Class", "7"), new("Kanishka Class", "8"), new("Srieesha Mam", "9"), new("Deva Priyan", "10"),
    ];

    [Theory]
    [InlineData("Julian Glass", "Julian Class")]
    [InlineData("julian plus", "Julian Class")]
    [InlineData("Anish Class", "Aanish Class")]
    public void ANameThatStandsApartIsUsedWithoutAsking(string spoken, string expected)
    {
        var r = ContactResolver.Resolve(spoken, Book());
        Assert.Equal(ContactResolution.Found, r.Kind);
        Assert.Equal(expected, r.Contact!.DisplayName);
    }

    [Fact]
    public void AnOddSpellingOfTheSharedWordStillFindsThePerson() =>
        Assert.Equal("Julian Class", ContactResolver.Resolve("Julian Klaas", Book()).Contact!.DisplayName);

    [Fact]
    public void ADoubtfulNameIsStillAsked()
    {
        var r = ContactResolver.Resolve("3n class", Book());
        Assert.NotEqual(ContactResolution.Found, r.Kind);
    }

    [Fact]
    public void ALearnedWayOfSayingANameResolvesIt()
    {
        var book = Book().Select(c => c.DisplayName == "Priyan Class" ? c with { Aliases = ["3n class", "free and class"] } : c).ToList();
        foreach (var heard in new[] { "3N Class", "free and class" })
        {
            var r = ContactResolver.Resolve(heard, book);
            Assert.Equal(ContactResolution.Found, r.Kind);
            Assert.Equal("Priyan Class", r.Contact!.DisplayName);
        }
    }

    [Fact]
    public void WhoIsMessagedOftenWinsATie()
    {
        var book = new[] { new AppEntry("Tharun Class", "3"), new AppEntry("Taran Class", "11"), new AppEntry("Julian Class", "2"), new AppEntry("Hari Class", "5") };
        var without = ContactResolver.Resolve("tarun class", book);
        var other = book.First(c => c.DisplayName != without.Contact!.DisplayName && c.DisplayName is "Tharun Class" or "Taran Class");
        var with = ContactResolver.Resolve("tarun class", book, c => c.DisplayName == other.DisplayName ? 0.18 : 0);
        Assert.Equal(other.DisplayName, with.Contact!.DisplayName);
    }

    [Theory]
    [InlineData("Message, Julian Klaas.", "whatsapp_loose")]
    [InlineData("Message, Julian, Klaas.", "whatsapp_loose")]
    [InlineData("Send, a message to Julian Klaas.", "whatsapp_compose")]
    [InlineData("Call, Julian Klaas.", "whatsapp_call")]
    [InlineData("Search, Chrome for best phones.", "web_search")]
    public void ACommaAfterTheVerbDoesNotHideTheCommand(string heard, string intent) => Assert.Equal(intent, ParseLabel.Of(heard).Intent);

    [Fact]
    public void WithPunctuationBetweenTheWordsTheMessageIsStillUnderstood()
    {
        Assert.IsType<WhatsAppLooseIntent>(IntentParser.Parse("Message, Rien, Class."));
        Assert.IsType<WhatsAppLooseIntent>(IntentParser.Parse("Message Rien Class"));
    }
}
