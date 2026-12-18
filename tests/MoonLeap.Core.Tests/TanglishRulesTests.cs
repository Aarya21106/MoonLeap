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

    // The English speech model writes Tamil words as the English words they sound like ("pannu" -> "pane").
    [Theory]
    [InlineData("Notepad open pane…", "open notepad")]
    [InlineData("Notepad open pane...", "open notepad")]
    [InlineData("notepad open pane", "open notepad")]
    [InlineData("notepad open pan", "open notepad")]
    [InlineData("notepad open panu", "open notepad")]
    [InlineData("notepad open pannoo", "open notepad")]
    [InlineData("notepad open pano", "open notepad")]
    [InlineData("notepad open panna", "open notepad")]
    [InlineData("notepad open pan you", "open notepad")]
    [InlineData("notepad open funny", "open notepad")]
    [InlineData("notepad open pannu.", "open notepad")]
    [InlineData("\"chrome close pannu.\"", "close chrome")]
    [InlineData("chrome close pan unga", "close chrome")]
    [InlineData("chrome close panunga", "close chrome")]
    [InlineData("chrome ah close pane", "close chrome")]
    [InlineData("chrome minimize pane", "minimize chrome")]
    [InlineData("notepad open venum", "open notepad")]
    [InlineData("notepad open panna venum", "open notepad")]
    [InlineData("notepad ah tora", "open notepad")]
    [InlineData("notepad ah thorah", "open notepad")]
    [InlineData("notepad torah", "open notepad")]
    [InlineData("chrome mood", "close chrome")]
    [InlineData("chrome a mood", "close chrome")]
    [InlineData("chrome moo do", "close chrome")]
    public void AppsAsTheSpeechModelWritesThem(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("believer song podo", "play believer")]
    [InlineData("believer song podhu", "play believer")]
    [InlineData("believer song pod", "play believer")]
    [InlineData("believer song put", "play believer")]
    [InlineData("believer song poor do", "play believer")]
    [InlineData("spotify lah believer put", "play believer @spotify")]
    [InlineData("spotify lar believer podu", "play believer @spotify")]
    [InlineData("oru song venum", "media play")]
    [InlineData("believer song venom", "play believer")]
    [InlineData("next song put", "media next")]
    [InlineData("song stop pane", "media stop")]
    [InlineData("volume increase pan", "media volumeup")]
    [InlineData("volume kor eye", "media volumedown")]
    [InlineData("volume korayi", "media volumedown")]
    [InlineData("volume ethu", "media volumeup")]
    [InlineData("volume yeah tu", "media volumeup")]
    [InlineData("volume eat oo", "media volumeup")]
    [InlineData("song nirthu", "media stop")]
    [InlineData("song nirutu", "media stop")]
    public void MusicAsTheSpeechModelWritesIt(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("tarun koo message anuppu hi da", "msg tarun: hi da")]
    [InlineData("tarun ku message anoop hi da", "msg tarun: hi da")]
    [InlineData("tarun ku message anup hi da", "msg tarun: hi da")]
    [InlineData("tarun ku message a new poo hi da", "msg tarun: hi da")]
    [InlineData("tarun to message anuppu hi da", "msg tarun: hi da")]
    [InlineData("tarun ku whatsapp lah message anupu hi da", "msg tarun: hi da")]
    [InlineData("tarun ku call pane", "call tarun")]
    [InlineData("tarun to call pannu", "call tarun")]
    public void WhatsAppAsTheSpeechModelWritesIt(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("google la weather search pane", "search weather")]
    [InlineData("cricket score search pan", "search cricket score")]
    public void SearchAsTheSpeechModelWritesIt(string said, string expected) => AssertUnderstood(said, expected);

    // English sentences made of the same sounding-alike words stay English.
    [Theory]
    [InlineData("put the kettle on")]
    [InlineData("my pan is hot")]
    [InlineData("the mood is good")]
    [InlineData("i am in a good mood")]
    [InlineData("good mood")]
    [InlineData("party mood")]
    [InlineData("in a mood")]
    [InlineData("what a mood")]
    [InlineData("the window open pane")]
    [InlineData("the glass pane")]
    [InlineData("a frying pan")]
    [InlineData("read the torah")]
    [InlineData("study torah")]
    [InlineData("that was funny")]
    [InlineData("the door is open funny")]
    [InlineData("where did i put")]
    [InlineData("where should i put")]
    [InlineData("i lost my pod")]
    [InlineData("the snake venom")]
    [InlineData("eminem venom")]
    [InlineData("remind tarun to message anoop about dinner")]
    [InlineData("remember to call pan")]
    [InlineData("chrome close panna venam")]
    [InlineData("chrome close pannu when um")]
    [InlineData("chrome close pannu venam")]
    [InlineData("we need to put a song")]
    public void SoundAlikeEnglishIsNotTanglish(string said)
    {
        Assert.Null(TanglishRules.Rewrite(said));
        var intent = IntentParser.Parse(said);
        Assert.False(EverydayEnglishTests.Acts(said, intent), $"\"{said}\" was taken as {EverydayEnglishTests.Describe(intent)}");
    }

    [Theory]
    [InlineData("open notepad")]
    [InlineData("play believer on spotify")]
    [InlineData("message tarun on whatsapp hi")]
    [InlineData("open pane")]
    [InlineData("close the pane")]
    [InlineData("i want to call pan")]
    [InlineData("i opened the notepad yesterday")]
    [InlineData("the song was nice")]
    [InlineData("volume up")]
    public void EnglishIsLeftToTheEnglishRules(string said) => Assert.Null(TanglishRules.Rewrite(said));
}
