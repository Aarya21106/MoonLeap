using MoonLeap.Core.Settings;
using MoonLeap.Core.Speech;
using Xunit;

namespace MoonLeap.Core.Tests;

public class ConversationTests
{
    static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void FullCycle_WakeHeardReplyDoneListen()
    {
        var c = new ConversationSession(S(20));
        Assert.Equal(ConversationState.Idle, c.State);
        c.Wake(S(0));
        Assert.Equal(ConversationState.Listening, c.State);
        Assert.Equal(ConversationStep.Route, c.Heard("hi how are you", S(2)));
        Assert.Equal(ConversationState.Thinking, c.State);
        c.Replied("I'm good!", spoken: true, S(3));
        Assert.Equal(ConversationState.Speaking, c.State);
        c.TurnDone(S(4));
        Assert.Equal(ConversationState.Awake, c.State);
        Assert.True(c.Listen(S(4)));
        Assert.Equal(ConversationState.Listening, c.State);
        Assert.Equal(2, c.Turns().Count);
    }

    [Fact]
    public void QuietTimesOut_ButThinkingAndSpeakingDoNot()
    {
        var c = new ConversationSession(S(20));
        c.Wake(S(0));
        c.Heard("open notepad", S(1));
        Assert.False(c.Tick(S(100))); // a long command is not silence
        c.TurnDone(S(100));
        Assert.False(c.Tick(S(119)));
        Assert.True(c.Tick(S(120)));
        Assert.Equal(ConversationState.Idle, c.State);
        Assert.False(c.Listen(S(121)));
        Assert.Equal(ConversationStep.Ignored, c.Heard("hello", S(122)));
    }

    [Fact]
    public void GoodbyeEndsAndNewWakeForgetsTurns()
    {
        var c = new ConversationSession(S(20));
        c.Wake(S(0));
        c.Heard("open chrome", S(1));
        c.TurnDone(S(2));
        Assert.Equal(ConversationStep.Goodbye, c.Heard("ok thanks bye", S(3)));
        Assert.False(c.IsActive);
        c.Wake(S(10));
        Assert.Empty(c.Turns());
    }

    [Fact]
    public void KeepsOnlyLastSixTurns()
    {
        var c = new ConversationSession(S(20));
        c.Wake(S(0));
        for (int i = 0; i < 10; i++) { c.Heard($"question {i}", S(i)); c.Replied($"answer {i}", false, S(i)); c.TurnDone(S(i)); }
        var turns = c.Turns();
        Assert.Equal(ConversationSession.MaxTurns, turns.Count);
        Assert.Equal("answer 9", turns[^1].Text);
    }

    [Theory]
    [InlineData("bye")]
    [InlineData("Bye bye!")]
    [InlineData("ok thanks bye")]
    [InlineData("that's all")]
    [InlineData("Thanks, that's all.")]
    [InlineData("go to sleep")]
    [InlineData("stop listening")]
    [InlineData("seri bye")]
    [InlineData("podhum")]
    [InlineData("pothum da")]
    [InlineData("bye moon")]
    [InlineData("okay that's it")]
    public void Goodbyes(string said) => Assert.True(ConversationPhrases.IsGoodbye(said));

    [Theory]
    [InlineData("say bye to Ravi on WhatsApp")]
    [InlineData("stop the music")]
    [InlineData("open notepad")]
    [InlineData("that's all the files I need to open")]
    [InlineData("")]
    [InlineData("hi how are you")]
    public void NotGoodbyes(string said) => Assert.False(ConversationPhrases.IsGoodbye(said));

    [Fact]
    public void LocalReplies()
    {
        var at = new DateTime(2026, 12, 19, 15, 5, 0);
        Assert.Contains("doing great", ConversationPhrases.LocalReply("hi how are you", at));
        Assert.Contains("What can I do", ConversationPhrases.LocalReply("hello", at));
        Assert.Equal("You're welcome!", ConversationPhrases.LocalReply("thank you", at));
        Assert.Equal("It's 3:05 PM.", ConversationPhrases.LocalReply("what time is it", at));
        Assert.Equal("It's Saturday, December 19.", ConversationPhrases.LocalReply("what's the date today", at));
        Assert.Equal("It's 3:05 PM.", ConversationPhrases.LocalReply("hey moon what time is it", at));
        Assert.Null(ConversationPhrases.LocalReply("hi can you tell me a joke", at));
        Assert.Null(ConversationPhrases.LocalReply("what is the capital of France", at));
        Assert.Null(ConversationPhrases.LocalReply("open notepad", at));
    }

    [Fact]
    public void RequestCarriesContextAndIsSmall()
    {
        var c = new ConversationSession(S(20));
        c.Wake(S(0));
        c.Heard("what's the weather like in Chennai", S(1));
        c.Replied("I can't check live weather, sorry.", false, S(2));
        c.TurnDone(S(2));
        c.Heard("what about tomorrow", S(3));
        var req = ConversationPhrases.BuildRequest(c.Turns(), "what about tomorrow", DateTime.Now);
        Assert.Equal("system", req.Messages[0].Role);
        Assert.Equal(4, req.Messages.Count); // system, user, assistant, user (the question once)
        Assert.Equal("what about tomorrow", req.Messages[^1].Content);
        Assert.True(req.MaxTokens <= 100);
    }

    [Fact]
    public void CleanForSpeech_StripsMarkdownEmojisAndKeepsTwoSentences()
    {
        var clean = ConversationPhrases.CleanForSpeech("**Sure!** 😊 Paris is the capital. It is lovely. Also see [this](http://x.y).");
        Assert.Equal("Sure! Paris is the capital.", clean);
        Assert.Equal("", ConversationPhrases.CleanForSpeech("  "));
        Assert.Equal("Hi there.", ConversationPhrases.CleanForSpeech("<think>hmm</think>Moon: \"Hi there.\""));
    }

    [Fact]
    public void SettingsClampStayAwake()
    {
        var s = new MoonLeapSettings();
        Assert.Equal(20, s.WakeWord.StayAwakeSeconds);
        Assert.True(s.WakeWord.SpokenReplies);
        s.WakeWord.StayAwakeSeconds = 2; s.Normalize();
        Assert.Equal(5, s.WakeWord.StayAwakeSeconds);
        s.WakeWord.StayAwakeSeconds = 999; s.Normalize();
        Assert.Equal(120, s.WakeWord.StayAwakeSeconds);
        s.WakeWord.StayAwakeSeconds = -3; s.Normalize();
        Assert.Equal(0, s.WakeWord.StayAwakeSeconds);
    }

    [Fact]
    public void FollowUpRecorder_StartsWithoutLookbackAndTimesOutQuietly()
    {
        var r = new WakeCommandRecorder();
        var noise = new float[16000];
        r.Push(noise);
        r.WaitForSpeechSeconds = 1;
        r.Listen();
        var done = r.Push(new float[16000 * 2]);
        Assert.NotNull(done);
        Assert.True(done!.FollowUp);
        Assert.Equal(WakeRecordEnd.NothingSaid, done.End);
    }

    [Fact]
    public void StripsMisheardMoonlip() =>
        Assert.Equal("Open notepad", WakeKeywords.StripWakePhrase("hey moonlip open notepad", "hey moon"));

    [Fact]
    public void DecoyTagIsRecognised()
    {
        Assert.True(WakeKeywords.IsDecoy("not wake"));
        Assert.False(WakeKeywords.IsDecoy("hey moon"));
        Assert.Contains("hey mona", WakeKeywords.Decoys("hey moon"));
    }
}

public class WakeLookbackTests
{
    static float[] Tone(int samples, float amp)
    {
        var a = new float[samples];
        for (int i = 0; i < samples; i++) a[i] = amp * MathF.Sin(i * 0.3f);
        return a;
    }

    [Fact]
    public void FastCommandInLookbackCountsWhenTrusted()
    {
        foreach (var trust in new[] { false, true })
        {
            var r = new WakeCommandRecorder { TrustLookback = trust };
            r.Push(new float[16000]);            // quiet room
            r.Push(Tone(16000, 0.2f));           // "hey moon pause" in one breath, still sounding when reported
            r.Wake();
            var done = r.Push(new float[16000 * 6]);
            Assert.NotNull(done);
            Assert.Equal(trust ? WakeRecordEnd.Silence : WakeRecordEnd.NothingSaid, done!.End);
        }
    }
}
