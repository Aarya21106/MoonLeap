using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class CommandSequenceTests
{
    [Theory]
    [InlineData("open notepad then force close notepad", "open notepad", "force close notepad")]   // said by the user on 2026-12-16
    [InlineData("Open Notepad, then force close Notepad.", "Open Notepad", "force close Notepad")]
    [InlineData("open chrome and then maximize it", "open chrome", "maximize it")]
    [InlineData("open spotify after that go to desktop 2", "open spotify", "go to desktop 2")]
    [InlineData("hey moon open notepad then close notepad", "hey moon open notepad", "close notepad")]
    public void SplitsTwoCommands(string said, string first, string second) =>
        Assert.Equal([first, second], CommandSequence.Split(said));

    [Fact]
    public void SplitsThreeCommands() =>
        Assert.Equal(["open notepad", "maximize it", "close notepad"], CommandSequence.Split("open notepad then maximize it then close notepad"));

    [Theory]
    [InlineData("open notepad")]
    [InlineData("message Mom on WhatsApp saying I'll eat then leave")]       // the message keeps its words
    [InlineData("search chrome for then and now")]                          // so does a search
    [InlineData("tell Rahul that I'll call then come over")]
    [InlineData("open chrome and search for weather then news")]
    [InlineData("open notepad then")]                                       // nothing after "then"
    [InlineData("open notepad then something blah")]                        // the second piece is not a command
    public void LeavesOtherSentencesWhole(string said) =>
        Assert.Equal([said], CommandSequence.Split(said));
}

public class MoonLeapSettingsIntentTests
{
    [Theory]
    [InlineData("open moonleap settings")]
    [InlineData("Open MoonLeap settings.")]
    [InlineData("moon settings")]
    [InlineData("hey moon, open moon settings")]
    [InlineData("show moon leap settings")]
    [InlineData("open your settings")]
    public void OpensMoonLeapsOwnSettings(string said) =>
        Assert.IsType<MoonLeapSettingsIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("open settings")]
    [InlineData("open display settings")]
    [InlineData("hey moon open settings")]
    public void WindowsSettingsAreUnchanged(string said) =>
        Assert.IsNotType<MoonLeapSettingsIntent>(IntentParser.Parse(said));
}

public class SendBodyToOnWhatsAppTests
{
    [Theory]
    [InlineData("send hi to Rahul on WhatsApp", "Rahul", "hi")]
    [InlineData("text good morning to Mom on whatsapp", "Mom", "good morning")]
    [InlineData("hey moon, send I'm running late to Priya on WhatsApp", "Priya", "I'm running late")]
    public void Words_first_then_the_contact(string said, string contact, string text)
    {
        var intent = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, intent.Contact);
        Assert.Equal(text, intent.Text, ignoreCase: true);
    }

    [Fact]
    public void A_message_to_someone_still_opens_a_draft() =>
        Assert.IsType<WhatsAppComposeIntent>(IntentParser.Parse("send a message to Mom on WhatsApp"));
}

public class MoonLeapSettingsMishearingTests
{
    [Theory]
    [InlineData("Open Moonlight settings.")]
    [InlineData("Open moon lip settings")]
    [InlineData("open moon leaf settings")]
    [InlineData("Open Moon Leaps settings")]
    public void Common_mishearings_still_open_our_settings(string said) =>
        Assert.IsType<MoonLeapSettingsIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("open settings")]
    [InlineData("open wifi settings")]
    public void Windows_settings_are_untouched(string said) =>
        Assert.IsNotType<MoonLeapSettingsIntent>(IntentParser.Parse(said));
}
