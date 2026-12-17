using MoonLeap.Core.Audio;
using static MoonLeap.Core.Tests.SpeechEndpointTests;

namespace MoonLeap.Core.Tests;

public class PushToTalkRecorderTests
{
    private sealed class FakeMic : IAudioCapture
    {
        public event Action<float[]>? SamplesAvailable;
        public bool Recording { get; private set; }
        public bool Broken { get; set; }
        public int Starts { get; private set; }
        public void Start() { if (Broken) throw new InvalidOperationException("no microphone"); if (!Recording) Starts++; Recording = true; }
        public void Stop() => Recording = false;
        public void Dispose() { }

        /// <summary>Delivers audio in 30 ms buffers, as the real device does. Nothing arrives while it is closed.</summary>
        public void Feed(float[] audio)
        {
            if (!Recording) return;
            for (int i = 0; i < audio.Length; i += 480) SamplesAvailable?.Invoke(audio[i..Math.Min(audio.Length, i + 480)]);
        }
    }

    private static (FakeMic Mic, PushToTalkRecorder Recorder) Create(int tailMs = 150, double warmSeconds = 30)
    {
        var mic = new FakeMic();
        return (mic, new PushToTalkRecorder(mic, () => tailMs, TimeSpan.FromSeconds(warmSeconds)));
    }

    private static Utterance? Finished(PushToTalkRecorder r) => r.Utterances.TryRead(out var u) ? u : null;

    [Fact]
    public void ReleaseAfterTheWordEndsOnTheShortTail()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.Begin();
        mic.Feed(Join(Noise(120), Tone(300), Noise(210)));
        r.End();
        mic.Feed(Noise(120));
        Assert.Null(Finished(r)); // the shortest tail has not passed yet
        mic.Feed(Noise(60));
        var u = Finished(r);
        Assert.NotNull(u);
        Assert.InRange(u.Spoken, 16 * (630 + 150), 16 * (630 + 150 + 30));
        Assert.Equal(0, u.PreRoll);
    }

    [Fact]
    public void ReleasingMidWordKeepsRecordingUntilTheWordIsOut()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.Begin();
        mic.Feed(Join(Noise(90), Tone(150)));
        r.End();                       // keys up while "yes" is still being said
        mic.Feed(Tone(240));
        Assert.Null(Finished(r));      // past the 150 ms tail, but still talking
        mic.Feed(Noise(210));
        var u = Finished(r);
        Assert.NotNull(u);
        Assert.True(u.Spoken >= 16 * (90 + 150 + 240 + 150), "the rest of the word and the quiet after it are in the recording");
    }

    [Fact]
    public void SomeoneWhoNeverStopsTalkingIsCutOffAtTheLimit()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.Begin();
        mic.Feed(Join(Noise(90), Tone(300)));
        r.End();
        mic.Feed(Tone(150 + PushToTalkRecorder.ExtraTailMs - 30));
        Assert.Null(Finished(r));
        mic.Feed(Tone(60));
        Assert.NotNull(Finished(r));
    }

    [Fact]
    public void PressingAgainDuringTheTailEndsTheFirstAndStartsTheSecond()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.Begin();
        mic.Feed(Join(Noise(60), Tone(300)));
        r.End();
        mic.Feed(Tone(60));            // first one is still in its tail
        r.Begin();                     // ...when the keys go down again
        var first = Finished(r);
        Assert.NotNull(first);
        Assert.Equal(16 * 420, first.Samples.Length);

        mic.Feed(Join(Tone(300), Noise(150)));
        r.End();
        mic.Feed(Noise(180));
        var second = Finished(r);
        Assert.NotNull(second);
        Assert.Equal(0, second.PreRoll); // none of the first recording leaks into the second
        Assert.Equal(1, mic.Starts);     // the microphone was never closed in between
    }

    [Fact]
    public void AWarmMicrophoneGivesTheNextPressItsLeadIn()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.HoldWarm(true);              // a question is waiting
        Assert.True(mic.Recording);
        mic.Feed(Join(Noise(900), Tone(120))); // "ye-" starts a hair before the keys are down
        r.Begin();
        mic.Feed(Join(Tone(150), Noise(60)));
        r.End();
        mic.Feed(Noise(210));
        var u = Finished(r);
        Assert.NotNull(u);
        Assert.Equal(16 * PushToTalkRecorder.PreRollMs, u.PreRoll);
        Assert.True(u.Samples.Take(u.PreRoll).Max() > 0.05f, "the start of the word is in the lead-in");
    }

    [Fact]
    public void AbortDiscardsTheRecording()
    {
        var (mic, r) = Create();
        using var _ = r;
        r.Begin();
        mic.Feed(Tone(300));
        Assert.True(r.Abort());
        mic.Feed(Noise(900));
        Assert.Null(Finished(r));
        Assert.False(r.Abort());
    }

    [Fact]
    public void SnapshotIsOnlyAvailableWhileHeld()
    {
        var (mic, r) = Create();
        using var _ = r;
        Assert.Null(r.Snapshot(1000));
        r.Begin();
        mic.Feed(Tone(300));
        Assert.Equal(1000, r.Snapshot(1000)!.Length);
        r.End();
        Assert.Null(r.Snapshot(1000));
    }

    [Fact]
    public void AMissingMicrophoneIsReportedAndLeavesNothingHalfOpen()
    {
        var (mic, r) = Create();
        using var _ = r;
        mic.Broken = true;
        Assert.Throws<InvalidOperationException>(() => r.Begin());
        mic.Broken = false;
        r.Begin();                     // plugged in: works without a restart
        mic.Feed(Join(Tone(300), Noise(200)));
        r.End();
        mic.Feed(Noise(200));
        Assert.NotNull(Finished(r));
    }

    [Fact]
    public async Task AMicrophoneThatGoesQuietStillEndsTheRecording()
    {
        var (mic, r) = Create(tailMs: 0);
        using var _ = r;
        r.Begin();
        mic.Feed(Tone(300));
        r.End();                       // and then not one more buffer arrives
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var u = await r.Utterances.ReadAsync(timeout.Token);
        Assert.Equal(16 * 300, u.Samples.Length);
    }

    [Fact]
    public async Task TheMicrophoneClosesAgainAfterTheWarmPeriodButNotWhileAQuestionWaits()
    {
        var (mic, r) = Create(warmSeconds: 0.05);
        using var _ = r;
        r.HoldWarm(true);
        r.Begin();
        mic.Feed(Join(Tone(300), Noise(200)));
        r.End();
        mic.Feed(Noise(200));
        Assert.NotNull(Finished(r));
        await Task.Delay(300);
        Assert.True(mic.Recording, "held open for the answer");
        r.HoldWarm(false);
        for (int i = 0; i < 100 && mic.Recording; i++) await Task.Delay(20);
        Assert.False(mic.Recording);
    }
}
