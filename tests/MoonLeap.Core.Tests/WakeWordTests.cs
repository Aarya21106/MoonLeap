using MoonLeap.Core.Models;
using MoonLeap.Core.Speech;

namespace MoonLeap.Core.Tests;

public class WakeKeywordsTests
{
    private static readonly Dictionary<string, float> Pieces =
        WakeKeywords.ReadSentencePieceModel(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "kws-gigaspeech-bpe.model")));
    private static readonly HashSet<string> Tokens =
        WakeKeywords.ReadTokens(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Data", "kws-gigaspeech-tokens.txt")));

    // The model's own keywords.txt and test_keywords.txt, made by sherpa-onnx's text2token with SentencePiece.
    [Theory]
    [InlineData("HELLO WORLD", "▁HE LL O ▁WORLD")]
    [InlineData("HI GOOGLE", "▁HI ▁GO O G LE")]
    [InlineData("HEY SIRI", "▁HE Y ▁S I RI")]
    [InlineData("ALEXA", "▁A LE X A")]
    [InlineData("LOVE AND PEACE", "▁LOVE ▁AND ▁P E A CE")]
    [InlineData("PLAY MUSIC", "▁PLAY ▁MU S IC")]
    [InlineData("GO HOME", "▁GO ▁HOME")]
    [InlineData("HAPPY NEW YEAR", "▁HA PP Y ▁NEW ▁YEAR")]
    [InlineData("MERRY CHRISTMAS", "▁ME R RY ▁ CH R IST MA S")]
    [InlineData("LIGHT UP", "▁ L IGHT ▁UP")]
    [InlineData("LOVELY CHILD", "▁LOVE LY ▁CHI L D")]
    [InlineData("FOR EVER", "▁FOR ▁E VER")]
    public void EncodesLikeSentencePiece(string text, string expected)
    {
        var pieces = WakeKeywords.Encode(text, Pieces);
        Assert.NotNull(pieces);
        // test_keywords.txt writes "FOR EVER" as one word ("▁FOR E VER"); as two words SentencePiece gives "▁E".
        Assert.Equal(expected, string.Join(' ', pieces));
    }

    [Fact]
    public void ReadsEveryPieceOfTheModel()
    {
        Assert.Equal(497, Pieces.Count); // 500 minus <blk>, <sos/eos> and <unk>, which are not text
        Assert.All(Pieces.Keys, p => Assert.Contains(p, Tokens));
    }

    [Fact]
    public void SpellsHeyMoon()
    {
        Assert.Equal("▁HE Y ▁MO ON", string.Join(' ', WakeKeywords.Encode("hey moon", Pieces)!));
        Assert.Equal("▁HI ▁MO ON", string.Join(' ', WakeKeywords.Encode("Hi, Moon!", Pieces)!));
    }

    [Fact]
    public void VariantsCoverHiAndTheFullName()
    {
        Assert.Equal(["hey moon", "hi moon", "hey moon leap", "hi moon leap"], WakeKeywords.Variants("Hey Moon"));
        Assert.Equal(["ok computer"], WakeKeywords.Variants("ok computer"));
        Assert.Empty(WakeKeywords.Variants("  "));
    }

    [Fact]
    public void BuildsOneLinePerVariantUnderTheMainName()
    {
        var all = WakeKeywords.BuildKeywords("hey moon", Pieces, Tokens, 0.5).Split('\n');
        var lines = all.Where(l => !l.EndsWith("@" + WakeKeywords.DecoyTag, StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, lines.Length);
        Assert.Contains(all, l => l.EndsWith("@" + WakeKeywords.DecoyTag, StringComparison.Ordinal)); // "hey mona" and friends
        Assert.Equal("▁HE Y ▁MO ON :1.5 #0.2 @hey_moon", lines[0]);
        Assert.All(lines, l => Assert.EndsWith("@hey_moon", l));
    }

    [Fact]
    public void LeavesOutWhatTheModelCannotSpell()
    {
        // A line with an unknown piece would make sherpa-onnx end the process, so it must never be built.
        Assert.Equal("", WakeKeywords.BuildKeywords("привет", Pieces, Tokens, 0.5));
        Assert.Null(WakeKeywords.Encode("héllo", Pieces));
    }

    [Theory]
    [InlineData(0.1, 0.04)]
    [InlineData(0.5, 0.20)]
    [InlineData(0.9, 0.36)]
    [InlineData(5.0, 0.36)]
    public void SensitivityMapsToTheThreshold(double sensitivity, double threshold) =>
        Assert.Equal(threshold, WakeKeywords.Threshold(sensitivity), 3);

    [Fact]
    public void StricterMeansLessBoost() => Assert.True(WakeKeywords.BoostScore(0.9) < WakeKeywords.BoostScore(0.1));

    [Theory]
    [InlineData("Hey Moon, open Notepad.", "Open Notepad.")]
    [InlineData("moon open notepad", "Open notepad")]
    [InlineData("Moon. Open notepad.", "Open notepad.")]
    [InlineData("Hey Moonleap, what time is it?", "What time is it?")]
    [InlineData("leap open chrome", "Open chrome")]
    [InlineData("Boon, Open Notepad", "Open Notepad")]   // the tail of "moon", as Parakeet heard it in the SAPI test
    [InlineData("noon open chrome", "Open chrome")]
    [InlineData("hey, moons, open chrome", "Open chrome")]
    [InlineData("money transfer", "money transfer")]
    [InlineData("open notepad", "open notepad")]
    [InlineData("a new tab", "a new tab")]          // "a" alone is a real word
    [InlineData("hi there", "hi there")]
    [InlineData("Hey Moon.", "")]
    [InlineData("", "")]
    public void StripsTheWakePhraseOffTheCommand(string transcript, string expected) =>
        Assert.Equal(expected, WakeKeywords.StripWakePhrase(transcript, "hey moon"));

    [Fact]
    public void TheModelIsPinned()
    {
        var info = WakeWordModel.Info;
        Assert.Equal("https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/sherpa-onnx-kws-zipformer-gigaspeech-3.3M-2024-01-01.tar.bz2", info.Url.ToString());
        Assert.Equal(64, info.Sha256.Length);
        Assert.Equal("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2",
            ModelCatalog.Find("parakeet-v2")!.Url.ToString()); // speech models are unchanged
    }

    [Fact]
    public void FindsTheModelOnlyWhenComplete()
    {
        var root = Path.Combine(Path.GetTempPath(), "moonleap-kws-test-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(root, WakeWordModel.Id);
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var f in new[] { "encoder-x.int8.onnx", "decoder-x.int8.onnx", "joiner-x.int8.onnx", "tokens.txt" }) File.WriteAllText(Path.Combine(dir, f), "");
            Assert.Null(WakeWordModel.Find(root, root));
            File.WriteAllText(Path.Combine(dir, "bpe.model"), "");
            Assert.Equal(dir, WakeWordModel.Find(root, root));
            Assert.Empty(ModelLocations.Installed(root, root)); // never offered as a speech model
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}

public class WakeCommandRecorderTests
{
    private const int Rate = 16000;

    private static float[] Quiet(int ms, float level = 0.001f)
    {
        var rnd = new Random(ms);
        var a = new float[Rate * ms / 1000];
        for (int i = 0; i < a.Length; i++) a[i] = (float)(rnd.NextDouble() * 2 - 1) * level;
        return a;
    }

    /// <summary>Speech-like: 220 ms syllables with 40 ms gaps (real speech always has short quiet moments).</summary>
    private static float[] Voice(int ms)
    {
        var a = new float[Rate * ms / 1000];
        for (int i = 0; i < a.Length; i++) a[i] = i % (Rate * 260 / 1000) < Rate * 220 / 1000 ? 0.2f * MathF.Sin(2 * MathF.PI * 220 * i / Rate) : 0.0005f;
        return a;
    }

    /// <summary>Feeds in 30 ms buffers, as the microphone does; returns the first finished command.</summary>
    private static WakeCommand? Feed(WakeCommandRecorder r, float[] audio)
    {
        WakeCommand? done = null;
        for (int i = 0; i < audio.Length; i += 480) done ??= r.Push(audio.AsSpan(i, Math.Min(480, audio.Length - i)));
        return done;
    }

    [Fact]
    public void SameBreathKeepsTheLookBackAndEndsOnSilence()
    {
        var r = new WakeCommandRecorder(lookbackMs: 700, endSilenceSeconds: 1.0);
        Feed(r, Quiet(2000));
        Feed(r, Voice(800));              // "hey moon open…" up to the detection
        r.Wake();
        Assert.True(r.Recording);
        Assert.Null(Feed(r, Voice(900))); // "…notepad"
        Assert.True(r.HeardSpeech);
        Assert.Null(Feed(r, Quiet(900)));
        var done = Feed(r, Quiet(200));
        Assert.NotNull(done);
        Assert.Equal(WakeRecordEnd.Silence, done.End);
        Assert.True(done.HeardSpeech);
        Assert.InRange(done.Samples.Length, Rate * (700 + 900 + 1000) / 1000, Rate * (700 + 900 + 1050) / 1000); // look-back, speech, end silence
        Assert.False(r.Recording);
    }

    [Fact]
    public void ThePauseBetweenThePhraseAndTheCommandCutsTheLookBack()
    {
        var r = new WakeCommandRecorder(lookbackMs: 700, endSilenceSeconds: 1.0);
        Feed(r, Quiet(2000));
        Feed(r, Voice(300));               // "…moon"
        Feed(r, Quiet(200));               // the comma
        Feed(r, Voice(150));               // "o…" of "open", before the detection
        r.Wake();
        Feed(r, Voice(600));
        var done = Feed(r, Quiet(1100));
        Assert.NotNull(done);
        // 60 ms of the pause, then "open…" and the end silence; not "moon".
        Assert.InRange(done.Samples.Length, Rate * (60 + 150 + 600 + 1000) / 1000, Rate * (60 + 150 + 600 + 1050) / 1000);
        Assert.True(done.Samples.Take(Rate * 50 / 1000).All(v => Math.Abs(v) < 0.01f));
    }

    [Fact]
    public void APauseAfterThePhraseDropsTheLookBack()
    {
        var r = new WakeCommandRecorder(lookbackMs: 700, endSilenceSeconds: 1.0);
        Feed(r, Quiet(2000));
        Feed(r, Voice(600));              // "hey moon"
        Feed(r, Quiet(300));
        r.Wake();                         // detected in the pause
        Assert.Null(Feed(r, Quiet(1500)));// thinking: not the end, nothing has been said yet
        Assert.Null(Feed(r, Voice(1000)));
        var done = Feed(r, Quiet(1100));
        Assert.NotNull(done);
        Assert.Equal(WakeRecordEnd.Silence, done.End);
        // 250 ms lead-in + 1000 ms of command + 1000 ms of end silence, not "moon" and the pause.
        Assert.InRange(done.Samples.Length, Rate * 2200 / 1000, Rate * 2350 / 1000);
        Assert.True(done.Samples.Take(Rate / 10).All(v => Math.Abs(v) < 0.01f)); // starts in the lead-in, not in "moon"
    }

    [Fact]
    public void NothingSaidEndsAfterTheWait()
    {
        var r = new WakeCommandRecorder(endSilenceSeconds: 1.0, waitForSpeechSeconds: 3);
        Feed(r, Quiet(1000));
        r.Wake();
        Assert.Null(Feed(r, Quiet(2900)));
        var done = Feed(r, Quiet(200));
        Assert.NotNull(done);
        Assert.Equal(WakeRecordEnd.NothingSaid, done.End);
        Assert.False(done.HeardSpeech);
    }

    [Fact]
    public void ALongCommandStopsAtTheLimit()
    {
        var r = new WakeCommandRecorder(maxSeconds: 10);
        Feed(r, Quiet(1000));
        r.Wake();
        var done = Feed(r, Voice(10_500));
        Assert.NotNull(done);
        Assert.Equal(WakeRecordEnd.MaxLength, done.End);
    }

    [Fact]
    public void EndSilenceFollowsTheSetting()
    {
        var r = new WakeCommandRecorder(endSilenceSeconds: 2.0);
        Feed(r, Quiet(1000));
        r.Wake();
        Feed(r, Voice(500));
        Assert.Null(Feed(r, Quiet(1500)));
        Assert.NotNull(Feed(r, Quiet(600)));
    }

    [Fact]
    public void SteadyRoomNoiseIsNotSpeech()
    {
        var r = new WakeCommandRecorder(waitForSpeechSeconds: 2);
        Feed(r, Quiet(3000, level: 0.03f)); // a loud fan, heard before the phrase
        r.Wake();
        var done = Feed(r, Quiet(2100, level: 0.03f));
        Assert.NotNull(done);
        Assert.Equal(WakeRecordEnd.NothingSaid, done.End);
    }

    [Fact]
    public void CancelStopsAndNothingIsRecordedBeforeTheWake()
    {
        var r = new WakeCommandRecorder();
        Assert.Null(r.Cancel());
        Assert.Null(Feed(r, Voice(3000))); // speech without a wake phrase is never a command
        r.Wake();
        var cancelled = r.Cancel();
        Assert.NotNull(cancelled);
        Assert.Equal(WakeRecordEnd.Cancelled, cancelled.End);
        Assert.False(r.Recording);
    }
}
