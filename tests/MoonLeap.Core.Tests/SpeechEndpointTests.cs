using MoonLeap.Core.Audio;

namespace MoonLeap.Core.Tests;

public class SpeechEndpointTests
{
    private static readonly Random Rng = new(7);

    internal static float[] Noise(int ms, float level = 0.004f)
    {
        var a = new float[16 * ms];
        for (int i = 0; i < a.Length; i++) a[i] = (float)(Rng.NextDouble() * 2 - 1) * level * 1.7f;
        return a;
    }

    internal static float[] Tone(int ms, float level = 0.05f)
    {
        var a = new float[16 * ms];
        for (int i = 0; i < a.Length; i++) a[i] = MathF.Sin(i * 0.2f) * level * 1.4f;
        return a;
    }

    internal static float[] Join(params float[][] parts) => parts.SelectMany(p => p).ToArray();

    [Fact]
    public void RoomNoiseAloneIsNotSpeech()
    {
        Assert.False(SpeechEndpoint.HasSpeech(Noise(1200)));
        Assert.False(SpeechEndpoint.HasSpeech(new float[16000]));
        Assert.False(SpeechEndpoint.HasSpeech([]));
    }

    [Fact]
    public void AWordInNoiseIsSpeech() => Assert.True(SpeechEndpoint.HasSpeech(Join(Noise(300), Tone(300), Noise(300))));

    [Fact]
    public void QuietSpeechFarFromTheMicStillCounts() => Assert.True(SpeechEndpoint.HasSpeech(Join(Noise(300), Tone(300, 0.015f), Noise(200))));

    [Fact]
    public void StillTalkingAtTheEndIsNotSilence() => Assert.False(SpeechEndpoint.EndsInSilence(Join(Noise(300), Tone(400))));

    [Fact]
    public void AShortGapBetweenWordsIsNotTheEnd() => Assert.False(SpeechEndpoint.EndsInSilence(Join(Tone(300), Noise(80))));

    [Fact]
    public void QuietAfterTheWordIsTheEnd() => Assert.True(SpeechEndpoint.EndsInSilence(Join(Noise(200), Tone(300), Noise(200))));

    [Fact]
    public void NothingSaidAtAllCountsAsEnded() => Assert.True(SpeechEndpoint.EndsInSilence(Noise(600)));
}
