using MoonLeap.Core.Audio;

namespace MoonLeap.Core.Tests;

public class SnapDetectorTests
{
    private const int Rate = 16000;

    /// <summary>Quiet room noise, then a snap (bright noise burst, 1 ms rise, ~8 ms decay) at each given time in ms.</summary>
    private static float[] Signal(int totalMs, int[] snapsAtMs, float amplitude = 0.5f, int seed = 1, Func<int, float>? under = null)
    {
        var rng = new Random(seed);
        var x = new float[totalMs * Rate / 1000];
        for (int i = 0; i < x.Length; i++) x[i] = (float)(rng.NextDouble() * 2 - 1) * 0.001f + (under?.Invoke(i) ?? 0);
        foreach (var at in snapsAtMs)
        {
            int start = at * Rate / 1000;
            for (int k = 0; k < 50 * Rate / 1000 && start + k < x.Length; k++)
            {
                double t = k / (double)Rate;
                double env = t < 0.001 ? t / 0.001 : Math.Exp(-(t - 0.001) / 0.008);
                x[start + k] += (float)((rng.NextDouble() * 2 - 1) * amplitude * env);
            }
        }
        return x;
    }

    private static int Fires(float[] signal)
    {
        var d = new SnapDetector();
        int fired = 0;
        d.DoubleSnap += () => fired++;
        for (int i = 0; i < signal.Length; i += 480) d.Process(signal.AsSpan(i, Math.Min(480, signal.Length - i)));
        return fired;
    }

    [Theory]
    [InlineData(260)]
    [InlineData(400)]
    [InlineData(650)]
    public void TwoSnapsFireOnce(int gap) => Assert.Equal(1, Fires(Signal(3000, [1000, 1000 + gap])));

    [Fact] public void OneSnapDoesNothing() => Assert.Equal(0, Fires(Signal(3000, [1000])));
    [Fact] public void ThreeSnapsDoNothing() => Assert.Equal(0, Fires(Signal(3500, [1000, 1400, 1800])));
    [Fact] public void TooQuickDoesNothing() => Assert.Equal(0, Fires(Signal(3000, [1000, 1150])));
    [Fact] public void TooSlowDoesNothing() => Assert.Equal(0, Fires(Signal(3500, [1000, 1900])));
    [Fact] public void QuietClicksDoNothing() => Assert.Equal(0, Fires(Signal(3000, [1000, 1400], amplitude: 0.03f)));

    [Fact]
    public void TypingRunDoesNothing()
    {
        var clicks = Enumerable.Range(0, 12).Select(i => 800 + i * 160).ToArray();
        Assert.Equal(0, Fires(Signal(4000, clicks, amplitude: 0.4f)));
    }

    [Fact]
    public void VoiceDoesNothing()
    {
        // 150 Hz voice with harmonics, in syllables, loud.
        float Voice(int i)
        {
            double t = i / (double)Rate;
            double syllable = Math.Max(0, Math.Sin(2 * Math.PI * 3 * t));
            return (float)(0.3 * syllable * (Math.Sin(2 * Math.PI * 150 * t) + 0.5 * Math.Sin(2 * Math.PI * 300 * t) + 0.3 * Math.Sin(2 * Math.PI * 450 * t)));
        }
        Assert.Equal(0, Fires(Signal(3000, [], under: Voice)));
        // Snaps said over the voice are not out of quiet: ignored too.
        Assert.Equal(0, Fires(Signal(3000, [1000, 1400], under: Voice)));
    }

    [Fact]
    public void TwoPairsFireTwice() => Assert.Equal(2, Fires(Signal(6000, [1000, 1400, 4000, 4400])));
}
