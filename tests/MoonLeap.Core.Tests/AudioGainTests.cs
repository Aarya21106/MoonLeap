using MoonLeap.Core.Audio;

namespace MoonLeap.Core.Tests;

public class AudioGainTests
{
    private static float[] Tone(float amplitude, int samples = 16000) =>
        Enumerable.Range(0, samples).Select(i => amplitude * MathF.Sin(i * 0.2f)).ToArray();

    [Fact]
    public void QuietSpeechIsLifted()
    {
        var audio = Tone(0.02f);
        var gain = AudioGain.Normalize(audio);
        Assert.InRange(gain, 4f, AudioGain.MaxGain);
        Assert.InRange(audio.Max(Math.Abs), 0.1f, 0.95f);
    }

    [Fact]
    public void LoudSpeechIsUntouched()
    {
        var audio = Tone(0.5f);
        var copy = (float[])audio.Clone();
        Assert.Equal(1f, AudioGain.Normalize(audio));
        Assert.Equal(copy, audio);
    }

    [Fact]
    public void NearSilenceIsNotAmplified()
    {
        var audio = Tone(0.001f);
        Assert.Equal(1f, AudioGain.Normalize(audio));
    }

    [Fact]
    public void GainNeverClips()
    {
        var audio = Tone(0.02f);
        audio[100] = 0.6f; // a click
        AudioGain.Normalize(audio);
        Assert.True(audio.Max(Math.Abs) <= 0.951f);
    }
}
