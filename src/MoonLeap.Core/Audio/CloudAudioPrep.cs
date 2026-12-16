namespace MoonLeap.Core.Audio;

/// <summary>How audio is treated before it is uploaded to the cloud recogniser.</summary>
public enum CloudPrepMode
{
    /// <summary>As recorded.</summary>
    Raw,
    /// <summary>The local model's treatment: 250 ms of silence before and 400 ms after.</summary>
    Padded,
    /// <summary>A little silence (150 ms) on each side.</summary>
    Light,
    /// <summary>Rumble filtered out, long silences trimmed, speech level evened out, a little silence on each side.</summary>
    Standard,
}

/// <summary>Finds where the speech is in a recording (sample positions, end exclusive), or null when it cannot tell.</summary>
public interface ISpeechSpanDetector
{
    (int Start, int End)? Find(float[] samples);
}

/// <summary>
/// What a hosted Whisper hears best. It works at 16 kHz mono and is trained on clean-ish speech, so the treatment is deliberately light:
/// no noise suppression (it removes speech detail the model uses), but low-frequency rumble out, the speech brought to a steady level, and
/// the silence around a short command kept short, because on long silence it tends to invent words ("Thank you.") or lose the first one.
/// </summary>
public static class CloudAudioPrep
{
    private const int Rate = AudioFraming.SampleRate;
    private const int Frame = 320; // 20 ms
    public const float HighPassHz = 80f;
    public const int TrimMarginMs = 200;
    public const int EdgePadMs = 150;

    public static CloudPrepMode Default { get; } = Enum.TryParse<CloudPrepMode>(Environment.GetEnvironmentVariable("MOONLEAP_CLOUD_PREP"), true, out var m) ? m : CloudPrepMode.Standard;

    /// <summary>Returns a treated copy; the input is left alone.</summary>
    public static float[] Prepare(float[] samples, CloudPrepMode mode, ISpeechSpanDetector? detector = null)
    {
        switch (mode)
        {
            case CloudPrepMode.Raw: return (float[])samples.Clone();
            case CloudPrepMode.Padded: return AudioFraming.Pad(samples);
            case CloudPrepMode.Light: return AudioFraming.Pad(samples, EdgePadMs, EdgePadMs);
            default:
                var x = HighPass((float[])samples.Clone(), HighPassHz);
                x = TrimSilence(x, TrimMarginMs, detector);
                AudioGain.Normalize(x); // already at level (a no-op) when "Boost quiet audio" ran first
                return AudioFraming.Pad(x, EdgePadMs, EdgePadMs);
        }
    }

    /// <summary>Second-order Butterworth high-pass, in place: removes desk thumps, fan and mains rumble below the voice.</summary>
    public static float[] HighPass(float[] x, float cutoffHz)
    {
        double w0 = 2 * Math.PI * cutoffHz / Rate, cos = Math.Cos(w0), alpha = Math.Sin(w0) / Math.Sqrt(2);
        double b0 = (1 + cos) / 2, b1 = -(1 + cos), b2 = (1 + cos) / 2, a0 = 1 + alpha, a1 = -2 * cos, a2 = 1 - alpha;
        b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double v = x[i], y = b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = v; y2 = y1; y1 = y;
            x[i] = (float)y;
        }
        return x;
    }

    /// <summary>
    /// Keeps the speech and <paramref name="marginMs"/> around it, cutting longer silence off both ends. Two opinions on where the speech is
    /// are combined and the wider one wins, so a soft first or last word that either one hears is never cut: a trained voice detector
    /// (<paramref name="detector"/>, when given) and a plain loudness threshold ("speech" is anything clearly above the room's own noise).
    /// Audio with nothing above either is returned whole.
    /// </summary>
    public static float[] TrimSilence(float[] x, int marginMs, ISpeechSpanDetector? detector = null)
    {
        var energy = EnergySpan(x);
        (int Start, int End)? voice = null;
        try { voice = detector?.Find(x); } catch (Exception) { /* a detector that fails is just not consulted */ }
        if (energy is null && voice is null) return x;
        int first = Math.Min(energy?.Start ?? int.MaxValue, voice?.Start ?? int.MaxValue);
        int last = Math.Max(energy?.End ?? 0, voice?.End ?? 0);
        int margin = marginMs * Rate / 1000;
        int start = Math.Max(0, first - margin), end = Math.Min(x.Length, last + margin);
        return end - start >= x.Length || end <= start ? x : x[start..end];
    }

    /// <summary>Where the audio is clearly above the room's noise (20 ms frames), or null if nowhere.</summary>
    public static (int Start, int End)? EnergySpan(float[] x)
    {
        int frames = x.Length / Frame;
        if (frames < 4) return null;
        var rms = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int i = f * Frame; i < (f + 1) * Frame; i++) sum += x[i] * x[i];
            rms[f] = (float)Math.Sqrt(sum / Frame);
        }
        var sorted = (float[])rms.Clone();
        Array.Sort(sorted);
        float floor = sorted[frames / 10];                     // the quietest tenth is the room
        float threshold = Math.Max(floor * 3f, 0.004f);
        int first = Array.FindIndex(rms, v => v > threshold), last = Array.FindLastIndex(rms, v => v > threshold);
        return first < 0 ? null : (first * Frame, (last + 1) * Frame);
    }
}
