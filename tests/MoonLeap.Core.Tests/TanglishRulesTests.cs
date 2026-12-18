using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>
/// The most common Tamil-English (Tanglish) command forms: the verb last with "pannu", "podu" to play, "anuppu" to send. Plain
/// English must never be read as Tanglish, and a message keeps the user's own words.
/// </summary>
public class TanglishRulesTests
{
    private static void AssertUnderstood(string said, string expected)
    {
        var intent = IntentParser.Parse(said);
        Assert.Equal(expected, EverydayEnglishTests.Describe(intent));
        if (intent is AppIntent app) Assert.Equal(app.Command, CommandParser.Parse(said));
    }

    [Theory]
    [InlineData("notepad open pannu", "open notepad")]
    [InlineData("chrome close pannu", "close chrome")]
    [InlineData("chrome ah close pannunga", "close chrome")]
    [InlineData("spotify open pannu da", "open spotify")]
    [InlineData("calculator open panni vidu", "open calculator")]
    [InlineData("chrome minimize pannu", "minimize chrome")]
    [InlineData("chrome full screen pannu", "fullscreen chrome")]
    [InlineData("bluetooth settings open pannu", "open settings:Bluetooth Settings")]
    [InlineData("notepad ah thora", "open notepad")]
    [InlineData("chrome a moodu", "close chrome")]
    public void Apps(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("spotify la believer podu", "play believer @spotify")]
    [InlineData("da konjam spotify la arijit songs podu", "play arijit songs @spotify")]
    [InlineData("machan believer song podu", "play believer")]
    [InlineData("believer song podu", "play believer")]
    [InlineData("Believer song podu", "play Believer")]
    [InlineData("youtube la lofi beats podu", "play lofi beats @youtube")]
    [InlineData("oru song podu", "media play")]
    [InlineData("spotify la oru song podu", "play  @spotify")]
    [InlineData("next song podu", "media next")]
    [InlineData("adutha song podu", "media next")]
    [InlineData("previous song podu", "media previous")]
    [InlineData("song niruthu", "media stop")]
    [InlineData("song stop pannu", "media stop")]
    [InlineData("song pause pannu", "media pause")]
    [InlineData("volume koraiyi", "media volumedown")]
    [InlineData("volume korai", "media volumedown")]
    [InlineData("volume yethu", "media volumeup")]
    [InlineData("sound athigam pannu", "media volumeup")]
    [InlineData("volume increase pannu", "media volumeup")]
    [InlineData("volume mute pannu", "media mute")]
    public void Music(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("tarun ku whatsapp la message anuppu hi da", "msg tarun: hi da")]
    [InlineData("tarun ku whatsapp la message anuppu naan late ah varen", "msg tarun: naan late ah varen")]
    [InlineData("Tarun ku message anuppu I am coming", "msg Tarun: I am coming")]
    [InlineData("amma ku msg podu Late aagum", "msg amma: Late aagum")]
    [InlineData("whatsapp la amma ku message anuppu reached home", "msg amma: reached home")]
    [InlineData("tarun ku hi da nu message anuppu", "msg tarun: hi da")]
    [InlineData("tarun ku call pannu", "call tarun")]
    [InlineData("amma ku whatsapp la video call pannu", "video call amma")]
    [InlineData("text amma on whatsapp paatu podu", "msg amma: paatu podu")]
    [InlineData("message amma on whatsapp light moodu", "msg amma: light moodu")]
    [InlineData("message tarun on whatsapp dinner ready pannu", "msg tarun: dinner ready pannu")]
    [InlineData("type saapadu ready pannu", "type saapadu ready pannu")]
    public void WhatsApp(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("chrome la cricket score search pannu", "search cricket score")]
    [InlineData("google la weather search pannu", "search weather")]
    [InlineData("cricket score thedu", "search cricket score")]
    public void Search(string said, string expected) => AssertUnderstood(said, expected);

    // Plain English is never Tanglish, and Tanglish talk without a command verb is nothing.
    [Theory]
    [InlineData("the panel was open")]
    [InlineData("i told tarun about the podcast")]
    [InlineData("the la lakers won")]
    [InlineData("pannu")]
    [InlineData("podu")]
    [InlineData("enna pannura")]
    [InlineData("saapadu aacha")]
    [InlineData("tarun ku message")]
    [InlineData("tarun ku message podu")]
    public void NotTanglishCommands(string said)
    {
        Assert.Null(TanglishRules.Rewrite(said));
        var intent = IntentParser.Parse(said);
        Assert.False(EverydayEnglishTests.Acts(said, intent), $"\"{said}\" was taken as {EverydayEnglishTests.Describe(intent)}");
    }

    [Theory]
    [InlineData("open notepad")]
    [InlineData("play believer on spotify")]
    [InlineData("message tarun on whatsapp hi")]
    [InlineData("i opened the notepad yesterday")]
    [InlineData("the song was nice")]
    [InlineData("volume up")]
    public void EnglishIsLeftToTheEnglishRules(string said) => Assert.Null(TanglishRules.Rewrite(said));
}
