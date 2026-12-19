using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

/// <summary>
/// Everyday, imperfect English as a speech-to-text engine writes it: no punctuation, Indian-English grammar, the verb last
/// ("notepad open"), polite wrappers ("can u please open chrome for me"), desire forms ("i want to listen believer") and
/// synonyms ("volume increase", "make a whatsapp call to tarun"). Each row is what the local parser must make of it, with no
/// cloud help. The negative rows matter most: a sentence that is not a command must never act.
/// </summary>
public class EverydayEnglishTests
{
    /// <summary>One line for what the parser made of a sentence, so a row reads as "said → understood".</summary>
    internal static string Describe(Intent? intent) => intent switch
    {
        null => "none",
        AppIntent a => $"{a.Command.Verb.ToString().ToLowerInvariant()} {a.Command.Target}{(a.Command.Then is { } t ? " then " + t.ToString().ToLowerInvariant() : "")}",
        MediaIntent m => "media " + m.Action.ToString().ToLowerInvariant(),
        PlayMusicIntent p => $"play {p.Query}{(p.App is null ? "" : " @" + p.App)}",
        WhatsAppMessageIntent m => $"msg {m.Contact}: {m.Text}",
        WhatsAppComposeIntent k => "compose " + k.Contact,
        WhatsAppLooseIntent l => "loose " + l.Words,
        WhatsAppCallIntent c => $"{(c.Video ? "video call" : "call")} {c.Contact}",
        WhatsAppChatIntent c => "chat " + c.Contact,
        WhatsAppSearchIntent q => "wasearch " + q.Query,
        WebSearchIntent w => "search " + w.Query,
        SystemSettingsIntent s => $"{(s.Close ? "close" : "open")} settings:{s.Target.Name}",
        DesktopIntent d => $"desktop {d.Action.ToString().ToLowerInvariant()} {d.Target.Where.ToString().ToLowerInvariant()}{(d.Target.Number > 0 ? d.Target.Number : "")}",
        ShowDesktopIntent => "show desktop",
        DictateIntent d => "type " + d.Text,
        _ => intent.GetType().Name,
    };

    private static void AssertUnderstood(string said, string expected)
    {
        var intent = IntentParser.Parse(said);
        Assert.Equal(expected, Describe(intent));
        // The host re-reads an app command with CommandParser, so both must agree on it.
        if (intent is AppIntent app) Assert.Equal(app.Command, CommandParser.Parse(said));
    }

    // 1. App commands: the verb last, wrappers, desire forms

    [Theory]
    [InlineData("notepad open", "open notepad")]
    [InlineData("Notepad open.", "open notepad")]
    [InlineData("chrome close", "close chrome")]
    [InlineData("the chrome close", "close chrome")]
    [InlineData("calculator open please", "open calculator")]
    [InlineData("spotify quit", "quit spotify")]
    [InlineData("settings open", "open settings:Settings")]
    [InlineData("vs code open", "open vs code")]
    [InlineData("close the chrome one", "close chrome")]
    [InlineData("can you please open notepad for me", "open notepad")]
    [InlineData("i want to open chrome", "open chrome")]
    [InlineData("I want to open Chrome.", "open chrome")]
    [InlineData("i wanna open spotify", "open spotify")]
    [InlineData("i need to open calculator", "open calculator")]
    [InlineData("i would like to open notepad", "open notepad")]
    [InlineData("kindly close notepad", "close notepad")]
    [InlineData("could u open calculator", "open calculator")]
    [InlineData("can u open chrome pls", "open chrome")]
    [InlineData("will you open settings", "open settings:Settings")]
    [InlineData("help me open notepad", "open notepad")]
    [InlineData("help me to open notepad", "open notepad")]
    [InlineData("just open spotify bro", "open spotify")]
    [InlineData("open notepad na", "open notepad")]
    [InlineData("open chrome yaar", "open chrome")]
    [InlineData("please open the notepad for me na", "open notepad")]
    [InlineData("plz plz open chrome", "open chrome")]
    [InlineData("hey can you close spotify for me please", "close spotify")]
    [InlineData("bro close chrome", "close chrome")]
    [InlineData("please notepad open", "open notepad")]
    [InlineData("can you notepad open", "open notepad")]
    [InlineData("go and open chrome", "open chrome")]
    [InlineData("quickly open notepad", "open notepad")]
    [InlineData("i want to close the chrome", "close chrome")]
    [InlineData("open the calculator app", "open calculator")]
    public void AppCommands(string said, string expected) => AssertUnderstood(said, expected);

    // 2. Window size

    [Theory]
    [InlineData("this window minimize", "minimize this window")]
    [InlineData("minimise this", "minimize this")]
    [InlineData("maximise chrome", "maximize chrome")]
    [InlineData("make chrome full screen", "fullscreen chrome")]
    [InlineData("chrome full screen", "fullscreen chrome")]
    [InlineData("chrome maximize", "maximize chrome")]
    [InlineData("small the window", "shrink window")]
    [InlineData("small this window", "shrink this window")]
    [InlineData("big the window", "maximize window")]
    [InlineData("can you minimize chrome", "minimize chrome")]
    [InlineData("i want to minimize spotify", "minimize spotify")]
    [InlineData("go to desktop 2", "desktop go number2")]
    [InlineData("show the desktop", "show desktop")]
    public void WindowCommands(string said, string expected) => AssertUnderstood(said, expected);

    // 3. Music and media keys

    [Theory]
    [InlineData("i want to listen believer", "play believer")]
    [InlineData("i want to listen to believer", "play believer")]
    [InlineData("i wanna hear believer song", "play believer")]
    [InlineData("I want to hear Believer.", "play Believer")]
    [InlineData("let me listen believer song", "play believer")]
    [InlineData("i would like to listen kesariya song", "play kesariya")]
    [InlineData("listen to believer song", "play believer")]
    [InlineData("play me believer", "play believer")]
    [InlineData("put believer song", "play believer")]
    [InlineData("put some music", "media play")]
    [InlineData("put a song", "media play")]
    [InlineData("can you play some song", "media play")]
    [InlineData("song believer play", "play believer")]
    [InlineData("believer song play", "play believer")]
    [InlineData("believer song play in spotify", "play believer @spotify")]
    [InlineData("play the believer song in spotify", "play believer @spotify")]
    [InlineData("play the believer song", "play believer")]
    [InlineData("i want to listen believer in spotify", "play believer @spotify")]
    [InlineData("start the music", "media play")]
    [InlineData("music play", "media play")]
    [InlineData("song play", "media play")]
    [InlineData("stop the song", "media stop")]
    [InlineData("song stop", "media stop")]
    [InlineData("music pause", "media pause")]
    [InlineData("pause the song please", "media pause")]
    [InlineData("change the song", "media next")]
    [InlineData("change this song", "media next")]
    [InlineData("song change", "media next")]
    [InlineData("skip this song", "media next")]
    [InlineData("play another song", "media next")]
    [InlineData("next song please", "media next")]
    [InlineData("play next song", "media next")]
    [InlineData("go to next song", "media next")]
    [InlineData("go to previous song", "media previous")]
    [InlineData("volume increase", "media volumeup")]
    [InlineData("increase the volume", "media volumeup")]
    [InlineData("increase volume", "media volumeup")]
    [InlineData("increase the volume a little", "media volumeup")]
    [InlineData("sound up", "media volumeup")]
    [InlineData("volume up little bit", "media volumeup")]
    [InlineData("volume high", "media volumeup")]
    [InlineData("make it louder", "media volumeup")]
    [InlineData("make the sound louder", "media volumeup")]
    [InlineData("reduce volume", "media volumedown")]
    [InlineData("reduce the sound", "media volumedown")]
    [InlineData("volume down little", "media volumedown")]
    [InlineData("volume reduce", "media volumedown")]
    [InlineData("volume decrease", "media volumedown")]
    [InlineData("volume low", "media volumedown")]
    [InlineData("low the volume", "media volumedown")]
    [InlineData("sound down", "media volumedown")]
    [InlineData("decrease the sound a bit", "media volumedown")]
    [InlineData("mute the sound", "media mute")]
    [InlineData("volume mute", "media mute")]
    [InlineData("sound mute", "media mute")]
    [InlineData("can you increase the volume", "media volumeup")]
    [InlineData("please reduce the volume little", "media volumedown")]
    public void Music(string said, string expected) => AssertUnderstood(said, expected);

    // 4. WhatsApp messages: the words kept exactly as said

    [Theory]
    [InlineData("send message to tarun hi", "msg tarun: hi")]
    [InlineData("send a message to tarun hi how are you", "msg tarun: hi how are you")]
    [InlineData("send message to tarun i am coming", "msg tarun: i am coming")]
    [InlineData("send tarun a message saying i'm late", "msg tarun: i'm late")]
    [InlineData("send tarun a message i'm late", "msg tarun: i'm late")]
    [InlineData("send tarun message the cab is here", "msg tarun: the cab is here")]
    [InlineData("send Tarun a message, Call Me Back", "msg Tarun: Call Me Back")]
    [InlineData("send message tarun hi", "msg tarun: hi")]
    [InlineData("msg tarun on whatsapp i am coming", "msg tarun: i am coming")]
    [InlineData("tell tarun i'm late on whatsapp", "msg tarun: i'm late")]
    [InlineData("tell tarun on whatsapp i'm late", "msg tarun: i'm late")]
    [InlineData("whatsapp message to amma that i will come late", "msg amma: i will come late")]
    [InlineData("whatsapp message to amma i will come late", "msg amma: i will come late")]
    [InlineData("send hi to tarun on whatsapp", "msg tarun: hi")]
    [InlineData("say hi to tarun on whatsapp", "msg tarun: hi")]
    [InlineData("send tarun hi on whatsapp", "msg tarun: hi")]
    [InlineData("can you message tarun that i will be late", "msg tarun: i will be late")]
    [InlineData("could u message tarun that i will be late", "msg tarun: i will be late")]
    [InlineData("i want to send a message to tarun saying good night", "msg tarun: good night")]
    [InlineData("inform tarun that the meeting is cancelled", "msg tarun: the meeting is cancelled")]
    [InlineData("please send message to Amma I reached home", "msg Amma: I reached home")]
    [InlineData("send whatsapp message to tarun hi da", "msg tarun: hi da")]
    [InlineData("message to tarun that i'm late", "msg tarun: i'm late")]
    public void WhatsAppMessages(string said, string expected) => AssertUnderstood(said, expected);

    [Theory]
    [InlineData("text tarun", "loose tarun")]
    [InlineData("message to tarun", "compose tarun")]
    [InlineData("send message to tarun", "compose tarun")]
    [InlineData("msg to tarun", "compose tarun")]
    [InlineData("send a message to Tarun please", "compose Tarun")]
    [InlineData("message to amma please", "compose amma")]
    [InlineData("send a message to Tarun sorry I mean Priya", "compose Tarun sorry I mean Priya")]
    [InlineData("i want to message tarun on whatsapp", "compose tarun")]
    public void WhatsAppWithoutWords(string said, string expected) => AssertUnderstood(said, expected);

    // 5. Calls

    [Theory]
    [InlineData("call tarun on whatsapp", "call tarun")]
    [InlineData("make a whatsapp call to tarun", "call tarun")]
    [InlineData("make a call to tarun on whatsapp", "call tarun")]
    [InlineData("make a video call to amma", "video call amma")]
    [InlineData("make a whatsapp video call to amma", "video call amma")]
    [InlineData("video call amma on whatsapp", "video call amma")]
    [InlineData("phone tarun on whatsapp", "call tarun")]
    [InlineData("call to tarun", "call tarun")]
    [InlineData("whatsapp call to tarun", "call tarun")]
    [InlineData("give a call to tarun", "call tarun")]
    [InlineData("give tarun a call", "call tarun")]
    [InlineData("put a call to amma", "call amma")]
    [InlineData("can you call tarun", "call tarun")]
    [InlineData("i want to call amma", "call amma")]
    public void Calls(string said, string expected) => AssertUnderstood(said, expected);

    // 6. Web search

    [Theory]
    [InlineData("search cats video in chrome", "search cats video")]
    [InlineData("google cats videos", "search cats videos")]
    [InlineData("search about cricket score", "search cricket score")]
    [InlineData("find cricket score on google", "search cricket score")]
    [InlineData("search cricket score on google", "search cricket score")]
    [InlineData("search in google for cricket score", "search cricket score")]
    [InlineData("look up weather in chennai", "search weather in chennai")]
    [InlineData("check cricket score on google", "search cricket score")]
    [InlineData("i want to search cats video", "search cats video")]
    [InlineData("can you google best phones", "search best phones")]
    public void Search(string said, string expected) => AssertUnderstood(said, expected);

    // 7. Windows settings pages

    [Theory]
    [InlineData("open the bluetooth settings", "open settings:Bluetooth Settings")]
    [InlineData("bluetooth settings open", "open settings:Bluetooth Settings")]
    [InlineData("open bluetooth setting", "open settings:Bluetooth Settings")]
    [InlineData("i want to open wifi settings", "open settings:Wi-Fi Settings")]
    [InlineData("can you open display settings for me", "open settings:Display Settings")]
    public void Settings(string said, string expected) => AssertUnderstood(said, expected);

    // 8. Never a command: talk, past tense, negation, questions, statements about apps

    [Theory]
    [InlineData("i opened the notepad yesterday")]
    [InlineData("don't open chrome")]
    [InlineData("do not open chrome")]
    [InlineData("never close spotify")]
    [InlineData("why is chrome so slow")]
    [InlineData("the song was nice")]
    [InlineData("tarun sent me a message")]
    [InlineData("i will call you later")]
    [InlineData("open minded people are nice")]
    [InlineData("what is the time zone of london")]
    [InlineData("play time is over")]
    [InlineData("my volume of work is high")]
    [InlineData("i want to sleep")]
    [InlineData("i need a break")]
    [InlineData("i need some help")]
    [InlineData("i listened to believer yesterday")]
    [InlineData("chrome is open")]
    [InlineData("is notepad open")]
    [InlineData("notepad is closed")]
    [InlineData("the window is small")]
    [InlineData("can you hear me")]
    [InlineData("i can't hear you")]
    [InlineData("i will open chrome later")]
    [InlineData("did you close chrome")]
    [InlineData("do not play music")]
    [InlineData("who called me")]
    [InlineData("the volume is too low")]
    [InlineData("i love this song")]
    [InlineData("tell me a joke")]
    [InlineData("keep the door open")]
    [InlineData("the shop is open")]
    [InlineData("i want you to listen to me")]
    [InlineData("the music was too loud")]
    [InlineData("my friend will message you")]
    [InlineData("he told me to call him")]
    [InlineData("why did the song stop")]
    [InlineData("i don't want to open chrome")]
    [InlineData("should i close chrome")]
    [InlineData("we went to the open market")]
    [InlineData("i want to open a bank account")]
    [InlineData("i want to play cricket")]
    [InlineData("lets play a game")]
    [InlineData("i want to type faster")]
    [InlineData("i want to write a letter")]
    [InlineData("i need to start studying")]
    [InlineData("listen carefully")]
    [InlineData("give me a call")]
    [InlineData("please don't close chrome")]
    [InlineData("the door open")]
    [InlineData("i want food")]
    [InlineData("i need money")]
    [InlineData("i want pizza")]
    [InlineData("i need sugar")]
    [InlineData("i need chrome")]
    [InlineData("college open")]
    [InlineData("office close")]
    [InlineData("i like to listen music")]
    [InlineData("the music is on")]
    [InlineData("the song is playing")]
    [InlineData("i want to listen")]
    [InlineData("let me hear it")]
    [InlineData("can you open")]
    [InlineData("help me")]
    [InlineData("send me the file")]
    [InlineData("make a call")]
    [InlineData("give it a try")]
    [InlineData("put it on")]
    [InlineData("chrome open aagala")]
    [InlineData("why did you open chrome")]
    [InlineData("i think chrome closed")]
    [InlineData("the volume is high")]
    [InlineData("volume is low")]
    [InlineData("my sound is not working")]
    [InlineData("i want to hear your voice")]
    [InlineData("listen to me carefully")]
    [InlineData("she wants to call you")]
    [InlineData("tell him i'm late")]
    [InlineData("i need you")]
    [InlineData("i want it")]
    [InlineData("we need to talk")]
    [InlineData("you need to close the door")]
    [InlineData("the app will open")]
    [InlineData("keep chrome open")]
    [InlineData("leave it open")]
    [InlineData("sound is too loud")]
    [InlineData("i increased the volume")]
    [InlineData("tell me on whatsapp")]
    [InlineData("put spotify on")]
    [InlineData("who is calling")]
    [InlineData("i wanna go home")]
    [InlineData("let me think")]
    public void TalkIsNotACommand(string said)
    {
        var intent = IntentParser.Parse(said);
        Assert.True(!Acts(said, intent), $"\"{said}\" was taken as {Describe(intent)}");
        // The new layer stays out of talk entirely: no plain command is made from it.
        Assert.Null(EverydayEnglish.Rewrite(said) is { } plain && CommandParser.Parse(said) is { } app ? $"{plain} -> {app}" : null);
    }

    private static readonly IReadOnlyList<AppEntry> Catalog = UtteranceAccuracyTests.LoadCatalog();
    private static readonly IReadOnlyList<AppEntry> CatalogRunning =
        UtteranceAccuracyTests.RunningNames.Select(n => Catalog.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();

    /// <summary>
    /// Whether MoonLeap would act on the sentence (or ask about it): any intent but an app command that names nothing it can find.
    /// Judged against the full evaluation catalog, where a stray word is most likely to land on some app.
    /// </summary>
    internal static bool Acts(string said, Intent? intent) => intent switch
    {
        null => false,
        AppIntent => CommandInterpreter.Interpret(said, Catalog, () => CatalogRunning, null, SystemSettings.Entries).Kind is InterpretationKind.Execute or InterpretationKind.Confirm,
        _ => true,
    };
}
