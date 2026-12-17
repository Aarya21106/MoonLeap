using MoonLeap.Core.Dictation;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

/// <summary>
/// The many ways people actually say the same thing, as the speech model writes them (capitals, commas, quotes). Each row is one
/// utterance and what the local parser must make of it, with no cloud help.
/// </summary>
public class PhrasingVariantsTests
{
    // WhatsApp messages: contact and words

    [Theory]
    [InlineData("Message Tarun on WhatsApp that I will be busy today.", "Tarun", "I will be busy today")]
    [InlineData("Message Tarun on WhatsApp, like, \"Hi Haida, how are you doing? I am very good.\"", "Tarun", "Hi Haida, how are you doing? I am very good.")]
    [InlineData("Go to WhatsApp and message Tarun, like, \"I am very busy today.\"", "Tarun", "I am very busy today.")]
    [InlineData("Open WhatsApp and message Tarun that I'm busy.", "Tarun", "I'm busy")]
    [InlineData("On WhatsApp, message Tarun saying I'll be late.", "Tarun", "I'll be late")]
    [InlineData("Go to WhatsApp and text Tarun, I'm outside.", "Tarun", "I'm outside")]
    [InlineData("Open WhatsApp and send Tarun a message saying call me", "Tarun", "call me")]
    [InlineData("open WhatsApp and send Tarun hi how are you", "Tarun", "hi how are you")]
    [InlineData("Open WhatsApp, then message Rahul I'm on my way", "Rahul", "I'm on my way")]
    [InlineData("send a WhatsApp to Tarun saying call me", "Tarun", "call me")]
    [InlineData("Send a WhatsApp message to Tarun that the meeting is at five.", "Tarun", "the meeting is at five")]
    [InlineData("send Tarun a WhatsApp saying good night", "Tarun", "good night")]
    [InlineData("send a message to Tarun on WhatsApp saying I reached home", "Tarun", "I reached home")]
    [InlineData("Send Tarun a message on WhatsApp saying I'm downstairs.", "Tarun", "I'm downstairs")]
    [InlineData("tell Tarun on WhatsApp that I'm running late", "Tarun", "I'm running late")]
    [InlineData("Tell Tarun that I'm running late on WhatsApp.", "Tarun", "I'm running late")]
    [InlineData("let Tarun know on WhatsApp that the cab is here", "Tarun", "the cab is here")]
    [InlineData("Let Priya know that I reached.", "Priya", "I reached")]
    [InlineData("ask Tarun on WhatsApp if he is free", "Tarun", "if he is free")]
    [InlineData("Ask Rahul whether he is coming on WhatsApp.", "Rahul", "whether he is coming")]
    [InlineData("whatsapp Tarun hi how are you", "Tarun", "hi how are you")]
    [InlineData("WhatsApp Rahul, are you coming tonight?", "Rahul", "are you coming tonight?")]
    [InlineData("can you message Tarun on WhatsApp I'll be late", "Tarun", "I'll be late")]
    [InlineData("message Tarun I'm late on WhatsApp", "Tarun", "I'm late")]
    [InlineData("pls message mom on whatsapp I'll call later", "mom", "I'll call later")]
    [InlineData("hey moon can you tell dad on whatsapp that dinner is ready", "dad", "dinner is ready")]
    [InlineData("Message Appa on WhatsApp saying I'll be home by nine.", "Appa", "I'll be home by nine")]
    [InlineData("text Bhaiya on WhatsApp, \"bring the charger\"", "Bhaiya", "bring the charger")]
    [InlineData("Message Didi on WhatsApp: happy birthday!", "Didi", "happy birthday!")]
    [InlineData("message Amma on whatsapp telling her I ate", "Amma", "I ate")]
    [InlineData("message Rahul on WhatsApp and say see you tomorrow", "Rahul", "see you tomorrow")]
    [InlineData("Send Priya a WhatsApp message saying 'on my way'", "Priya", "on my way")]
    [InlineData("message Tarun via WhatsApp I'll call you back", "Tarun", "I'll call you back")]
    [InlineData("Hey Moon, message Haida on WhatsApp like, \"Where are you?\"", "Haida", "Where are you?")]
    [InlineData("Message Tarun saying “I am on my way.”", "Tarun", "I am on my way.")]
    [InlineData("message Tarun, like, I am very busy today", "Tarun", "I am very busy today")]
    [InlineData("Message Tarun \"see you at the gate\"", "Tarun", "see you at the gate")]
    [InlineData("text mom saying call me", "mom", "call me")]
    [InlineData("message Brian that he is late", "Brian", "he is late")]
    [InlineData("Okay Moon, please text Priya on WhatsApp that the cake is in the fridge.", "Priya", "the cake is in the fridge")]
    [InlineData("yo message Bhaiya on whatsapp saying where are you", "Bhaiya", "where are you")]
    [InlineData("message Rahul on WhatsApp like the photo I sent is ready", "Rahul", "like the photo I sent is ready")]
    public void WhatsAppMessage(string said, string contact, string text)
    {
        var intent = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, intent.Contact);
        Assert.Equal(text, intent.Text);
    }

    [Theory]
    [InlineData("message dad on WhatsApp", "dad")]
    [InlineData("send a message to Bhaiya on WhatsApp", "Bhaiya")]
    [InlineData("Send a WhatsApp to Didi.", "Didi")]
    [InlineData("message Tarun Kumar on WhatsApp", "Tarun Kumar")]
    public void WhatsAppAsksForTheWords(string said, string contact) =>
        Assert.Equal(contact, Assert.IsType<WhatsAppComposeIntent>(IntentParser.Parse(said)).Contact);

    [Theory]
    [InlineData("yo text Tarun I'm outside", "Tarun I'm outside")]                // no WhatsApp said: split against saved contacts later
    [InlineData("message Julian Class", "Julian Class")]
    [InlineData("Open WhatsApp and message Tarun.", "Tarun")]
    public void LooseMessagesAreSplitLater(string said, string words) =>
        Assert.Equal(words, Assert.IsType<WhatsAppLooseIntent>(IntentParser.Parse(said)).Words);

    [Theory]
    [InlineData("open WhatsApp and call Amma", "Amma")]
    [InlineData("Go to WhatsApp and call Appa.", "Appa")]
    public void WhatsAppFirstThenCall(string said, string contact) =>
        Assert.Equal(contact, Assert.IsType<WhatsAppCallIntent>(IntentParser.Parse(said)).Contact);

    [Fact]
    public void WhatsAppFirstThenSearch() =>
        Assert.Equal("invoice", Assert.IsType<WhatsAppSearchIntent>(IntentParser.Parse("open WhatsApp and search for invoice")).Query);

    [Theory]
    [InlineData("whatsapp Tarun Kumar")]        // no clear boundary between name and words: left as it was
    [InlineData("ask Google what time it is")]  // not a message
    [InlineData("let me know")]
    public void NotReadAsAMessage(string said) =>
        Assert.IsNotType<WhatsAppMessageIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("send a WhatsApp to Tarun saying call me")]
    [InlineData("tell Tarun on WhatsApp that I'm running late")]
    [InlineData("Send Tarun a message on WhatsApp saying hi")]
    [InlineData("send Rahul a WhatsApp message saying hi")]
    [InlineData("text Priya via WhatsApp that I'm here")]
    [InlineData("tell Didi through WhatsApp that I'm here")]
    public void ContactNeverIncludesTheAppOrTheNoun(string said)
    {
        var contact = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said)).Contact.ToLowerInvariant();
        Assert.DoesNotContain("whatsapp", contact);
        Assert.DoesNotContain("message", contact);
        Assert.False(contact.StartsWith("a ", StringComparison.Ordinal));
    }

    // Media keys

    [Theory]
    [InlineData("pause the music", MediaAction.Pause)]
    [InlineData("Pause.", MediaAction.Pause)]
    [InlineData("pause music", MediaAction.Pause)]
    [InlineData("pause spotify", MediaAction.Pause)]
    [InlineData("stop the music", MediaAction.Stop)]
    [InlineData("Stop playing.", MediaAction.Stop)]
    [InlineData("resume", MediaAction.Play)]
    [InlineData("Resume the music.", MediaAction.Play)]
    [InlineData("continue playing", MediaAction.Play)]
    [InlineData("play music", MediaAction.Play)]
    [InlineData("play some music", MediaAction.Play)]
    [InlineData("play the music", MediaAction.Play)]
    [InlineData("play", MediaAction.Play)]
    [InlineData("next song", MediaAction.Next)]
    [InlineData("Next track, please.", MediaAction.Next)]
    [InlineData("skip this song", MediaAction.Next)]
    [InlineData("skip", MediaAction.Next)]
    [InlineData("previous song", MediaAction.Previous)]
    [InlineData("last song", MediaAction.Previous)]
    [InlineData("go back a song", MediaAction.Previous)]
    [InlineData("volume up", MediaAction.VolumeUp)]
    [InlineData("turn it up", MediaAction.VolumeUp)]
    [InlineData("Louder!", MediaAction.VolumeUp)]
    [InlineData("turn the volume up", MediaAction.VolumeUp)]
    [InlineData("volume down", MediaAction.VolumeDown)]
    [InlineData("turn it down", MediaAction.VolumeDown)]
    [InlineData("quieter", MediaAction.VolumeDown)]
    [InlineData("mute", MediaAction.Mute)]
    [InlineData("Unmute.", MediaAction.Mute)]
    [InlineData("hey moon, pause the song", MediaAction.Pause)]
    [InlineData("play pause", MediaAction.PlayPause)]
    [InlineData("play me a song", MediaAction.Play)]
    [InlineData("play something", MediaAction.Play)]
    [InlineData("play anything", MediaAction.Play)]
    [InlineData("play me some music", MediaAction.Play)]
    public void MediaKeys(string said, MediaAction action) =>
        Assert.Equal(action, Assert.IsType<MediaIntent>(IntentParser.Parse(said)).Action);

    [Theory]
    [InlineData("next")]
    [InlineData("stop")]
    [InlineData("go back")]
    [InlineData("next tab")]
    [InlineData("start")]
    [InlineData("continue")]
    public void BareWordsAreNotMediaKeys(string said) =>
        Assert.IsNotType<MediaIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("next desktop")]
    [InlineData("previous desktop")]
    public void DesktopsStillSwitch(string said) =>
        Assert.IsType<DesktopIntent>(IntentParser.Parse(said));

    [Fact]
    public void StopAnAppStillQuitsIt() =>
        Assert.Equal(CommandVerb.Quit, Assert.IsType<AppIntent>(IntentParser.Parse("stop Spotify")).Command.Verb);

    [Fact]
    public void VolumeSettingsStillOpen() =>
        Assert.IsType<SystemSettingsIntent>(IntentParser.Parse("open volume mixer"));

    // Playing something

    [Theory]
    [InlineData("play Believer on Spotify", "Believer", "spotify")]
    [InlineData("Play Believer by Imagine Dragons on Spotify.", "Believer by Imagine Dragons", "spotify")]
    [InlineData("open Spotify and play Believer", "Believer", "spotify")]
    [InlineData("on Spotify play Believer", "Believer", "spotify")]
    [InlineData("play the song Believer", "Believer", null)]
    [InlineData("play Believer", "Believer", null)]
    [InlineData("play Believer on YouTube", "Believer", "youtube")]
    [InlineData("Play Kesariya on YouTube Music.", "Kesariya", "youtube")]
    [InlineData("play some lofi beats", "lofi beats", null)]
    [InlineData("hey moon, play Tum Hi Ho on spotify", "Tum Hi Ho", "spotify")]
    [InlineData("can you play Shape of You", "Shape of You", null)]
    [InlineData("play Believer song", "Believer", null)]
    [InlineData("play some music on Spotify", "", "spotify")]       // nothing particular: open the app and play
    [InlineData("on Spotify play some music", "", "spotify")]
    [InlineData("play music on YouTube", "", "youtube")]
    public void PlaysSomething(string said, string query, string? app)
    {
        var intent = Assert.IsType<PlayMusicIntent>(IntentParser.Parse(said));
        Assert.Equal(query, intent.Query);
        Assert.Equal(app, intent.App);
    }

    // Two commands joined by "and"

    [Theory]
    [InlineData("open Spotify and play some music", "open Spotify", "play some music")]
    [InlineData("Open Spotify and play this music.", "Open Spotify", "play this music")]
    [InlineData("open notepad and close chrome", "open notepad", "close chrome")]
    [InlineData("open chrome and maximize it", "open chrome", "maximize it")]
    [InlineData("open notepad and type salt and pepper", "open notepad", "type salt and pepper")]
    [InlineData("pause the music and open notepad", "pause the music", "open notepad")]
    public void SplitsOnAndBeforeACommand(string said, string first, string second) =>
        Assert.Equal([first, second], CommandSequence.Split(said));

    [Fact]
    public void SplitsThreeOnAnd() =>
        Assert.Equal(["open notepad", "maximize it", "close chrome"], CommandSequence.Split("open notepad and maximize it and close chrome"));

    [Theory]
    [InlineData("open Command and Conquer")]
    [InlineData("open Pen and Ink")]
    [InlineData("search for salt and pepper")]
    [InlineData("open notepad and chrome")]
    [InlineData("open Spotify and play Believer")]
    [InlineData("Go to WhatsApp and message Tarun, like, \"I am very busy today.\"")]
    [InlineData("message Mom on WhatsApp saying open the door and close the window")]
    [InlineData("tell Rahul that I'll call and then come over")]
    public void LeavesAndSentencesWhole(string said) =>
        Assert.Equal([said], CommandSequence.Split(said));

    // Dictation: "period" as a word

    [Theory]
    [InlineData("my trial period.", "My trial period.")]
    [InlineData("It ends after the grace period.", "It ends after the grace period.")]
    [InlineData("We are in the waiting period", "We are in the waiting period")]
    [InlineData("The notice period", "The notice period")]
    [InlineData("I have a free period.", "I have a free period.")]
    [InlineData("see you after lunch period", "See you after lunch period")]
    public void PeriodAfterANounWordStaysAWord(string said, string typed) =>
        Assert.Equal(typed, DictationFormatter.Format(said, new DictationOptions(DictationStyle.Default, true, true, [], [], false)).PlainText);

    [Theory]
    [InlineData("I'll be there at five period", "I'll be there at five.")]
    [InlineData("done period", "Done.")]
    public void SpokenPeriodIsStillAFullStop(string said, string typed) =>
        Assert.Equal(typed, DictationFormatter.Format(said, new DictationOptions(DictationStyle.Default, true, true, [], [], false)).PlainText);

    [Theory]
    [InlineData("WhatsApp Rahul, are you coming tonight?", "Rahul", "are you coming tonight?")]
    [InlineData("Message Tarun on WhatsApp that I made it!", "Tarun", "I made it!")]
    [InlineData("Message Tarun on WhatsApp that I will be busy today.", "Tarun", "I will be busy today")]
    public void A_question_or_exclamation_at_the_end_of_a_message_is_kept(string said, string contact, string text)
    {
        var intent = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, intent.Contact);
        Assert.Equal(text, intent.Text);
    }
}
