using MoonLeap.Core.Audio;

namespace MoonLeap.Core.Tests;

public class AudioFramingTests
{
    private static float[] Tone(double seconds, float amplitude = 0.3f) =>
        Enumerable.Range(0, (int)(seconds * AudioFraming.SampleRate)).Select(i => amplitude * MathF.Sin(i * 0.2f)).ToArray();

    [Fact]
    public void PadPutsSilenceOnBothSidesAndKeepsTheSpeech()
    {
        var audio = Tone(1);
        var padded = AudioFraming.Pad(audio, leadMs: 250, tailMs: 400);
        Assert.Equal(4000 + audio.Length + 6400, padded.Length);
        Assert.All(padded[..4000], v => Assert.Equal(0f, v));
        Assert.All(padded[^6400..], v => Assert.Equal(0f, v));
        Assert.Equal(audio, padded[4000..^6400]);
    }

    [Fact]
    public void ShortAudioIsNotSplit()
    {
        var audio = Tone(8);
        var pieces = AudioFraming.SplitAtPauses(audio, maxSeconds: 15);
        Assert.Same(audio, Assert.Single(pieces));
    }

    [Fact]
    public void LongAudioIsSplitWithoutLosingSamples()
    {
        var audio = Tone(50);
        var pieces = AudioFraming.SplitAtPauses(audio, maxSeconds: 15);
        Assert.True(pieces.Count >= 4);
        Assert.All(pieces, p => Assert.InRange(p.Length, 1, 15 * AudioFraming.SampleRate));
        Assert.Equal(audio, pieces.SelectMany(p => p).ToArray());
    }

    [Fact]
    public void CutLandsInThePause()
    {
        // 12 s of speech, a 0.5 s pause, then 10 s more: the only quiet spot in the second half of the first 15 s.
        var audio = Tone(12).Concat(new float[8000]).Concat(Tone(10)).ToArray();
        var pieces = AudioFraming.SplitAtPauses(audio, maxSeconds: 15);
        Assert.Equal(2, pieces.Count);
        Assert.InRange(pieces[0].Length, 12 * 16000, 12 * 16000 + 8000);
    }
}
