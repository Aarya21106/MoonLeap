using MoonLeap.Core.Audio;

namespace MoonLeap.Core.Tests;

public class CloudAudioPrepTests
{
    private const int Rate = 16000;
    private static float[] Tone(double hz, double seconds, float amp = 0.3f) =>
        Enumerable.Range(0, (int)(Rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate))).ToArray();
    private static double Rms(float[] x, int from, int count) => Math.Sqrt(x.Skip(from).Take(count).Sum(v => (double)v * v) / count);

    [Fact]
    public void RumbleIsRemovedAndVoiceBandsAreKept()
    {
        var rumble = CloudAudioPrep.HighPass(Tone(20, 1), 80);
        var voice = CloudAudioPrep.HighPass(Tone(1000, 1), 80);
        Assert.True(Rms(rumble, 8000, 4000) < 0.3 / Math.Sqrt(2) * 0.1);   // at least 20 dB down at 20 Hz
        Assert.InRange(Rms(voice, 8000, 4000), 0.3 / Math.Sqrt(2) * 0.95, 0.3 / Math.Sqrt(2) * 1.05);
    }

    [Fact]
    public void LongSilenceAroundASpeechIsTrimmedToTheMargin()
    {
        var x = new float[Rate * 2].Concat(Tone(300, 0.5)).Concat(new float[Rate * 3]).ToArray();
        var trimmed = CloudAudioPrep.TrimSilence(x, 200);
        int expected = (int)(Rate * 0.5) + 2 * Rate * 200 / 1000;
        Assert.InRange(trimmed.Length, expected - 700, expected + 700);
    }

    private sealed class FixedSpan((int, int)? span) : ISpeechSpanDetector { public (int Start, int End)? Find(float[] samples) => span; }
    private sealed class Throwing : ISpeechSpanDetector { public (int Start, int End)? Find(float[] samples) => throw new InvalidOperationException(); }

    [Fact]
    public void ASoftWordTheLoudnessCheckMissedIsKeptWhenTheVoiceDetectorHearsIt()
    {
        // speech at 3.0 to 3.5 s that the loudness check finds, plus a faint word from 2.4 s that only the voice detector reports
        var x = new float[Rate * 8]; Tone(300, 0.5).CopyTo(x, Rate * 3);
        var energyOnly = CloudAudioPrep.TrimSilence(x, 200);
        var withVoice = CloudAudioPrep.TrimSilence(x, 200, new FixedSpan((Rate * 24 / 10, Rate * 35 / 10)));
        Assert.True(withVoice.Length > energyOnly.Length + Rate / 2);   // the extra 0.6 s of the early word is kept
    }

    [Fact]
    public void TheVoiceDetectorNeverCutsWhatTheLoudnessCheckKeeps()
    {
        var x = new float[Rate * 6]; Tone(300, 0.5).CopyTo(x, Rate * 3);
        var narrow = CloudAudioPrep.TrimSilence(x, 200, new FixedSpan((Rate * 31 / 10, Rate * 32 / 10)));
        Assert.True(narrow.Length >= CloudAudioPrep.TrimSilence(x, 200).Length);
    }

    [Fact]
    public void ADetectorThatFailsOrFindsNothingChangesNothing()
    {
        var x = new float[Rate * 6]; Tone(300, 0.5).CopyTo(x, Rate * 3);
        var plain = CloudAudioPrep.TrimSilence(x, 200);
        Assert.Equal(plain.Length, CloudAudioPrep.TrimSilence(x, 200, new Throwing()).Length);
        Assert.Equal(plain.Length, CloudAudioPrep.TrimSilence(x, 200, new FixedSpan(null)).Length);
    }

    [Fact]
    public void AudioWithNoSpeechIsLeftWhole()
    {
        var quiet = new float[Rate];
        Assert.Same(quiet, CloudAudioPrep.TrimSilence(quiet, 200));
    }

    [Fact]
    public void ASteadyNoisyRoomIsNotTakenForSpeech()
    {
        var rnd = new Random(1);
        var noise = Enumerable.Range(0, Rate * 2).Select(_ => (float)(rnd.NextDouble() - 0.5) * 0.02f).ToArray();
        Assert.Equal(noise.Length, CloudAudioPrep.TrimSilence(noise, 200).Length);
    }

    [Fact]
    public void StandardKeepsTheCommandAndOnlyALittleSilence()
    {
        var x = new float[Rate * 3].Concat(Tone(300, 0.6)).Concat(new float[Rate * 3]).ToArray();
        var original = (float[])x.Clone();
        var prepared = CloudAudioPrep.Prepare(x, CloudPrepMode.Standard);
        Assert.Equal(original, x);                                  // the input is not changed
        Assert.InRange(prepared.Length, (int)(Rate * 1.0), (int)(Rate * 1.6)); // 0.6 s speech + 2 x 200 ms margin + 2 x 150 ms pad
        Assert.True(Rms(prepared, prepared.Length / 2 - 800, 1600) > 0.05); // the speech is still in the middle
    }

    [Fact]
    public void TheOtherModesAreWhatTheyAreCalled()
    {
        var x = Tone(300, 1);
        Assert.Equal(x.Length, CloudAudioPrep.Prepare(x, CloudPrepMode.Raw).Length);
        Assert.Equal(x.Length + Rate * 650 / 1000, CloudAudioPrep.Prepare(x, CloudPrepMode.Padded).Length);
        Assert.Equal(x.Length + Rate * 300 / 1000, CloudAudioPrep.Prepare(x, CloudPrepMode.Light).Length);
    }
}
