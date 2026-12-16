namespace MoonLeap.Core.Audio;

/// <summary>Brings quiet speech up to a normal level before recognition. Never makes audio quieter.</summary>
public static class AudioGain
{
    private const int FrameSize = 320;          // 20 ms at 16 kHz
    public const float TargetRms = 0.1f;        // about -20 dBFS RMS for the loud (speech) part
    public const float MaxGain = 10f;           // 20 dB: more than that mostly amplifies noise
    private const float PeakCeiling = 0.95f;
    private const float NoiseFloorRms = 0.002f; // about -54 dBFS: below this there is no speech to lift

    /// <summary>Returns the gain applied to <paramref name="samples"/> in place (1 = untouched).</summary>
    public static float Normalize(float[] samples)
    {
        if (samples.Length < FrameSize) return 1f;

        var frames = new List<float>(samples.Length / FrameSize);
        float peak = 0;
        for (int start = 0; start + FrameSize <= samples.Length; start += FrameSize)
        {
            double sum = 0;
            for (int i = start; i < start + FrameSize; i++)
            {
                float v = samples[i];
                sum += v * v;
                peak = Math.Max(peak, Math.Abs(v));
            }
            frames.Add((float)Math.Sqrt(sum / FrameSize));
        }

        // Speech level = average of the loudest fifth of frames, so silence around the words does not skew it.
        frames.Sort();
        int top = Math.Max(1, frames.Count / 5);
        float speech = frames.TakeLast(top).Average();
        if (speech < NoiseFloorRms || peak <= 0) return 1f;

        float gain = Math.Min(Math.Min(TargetRms / speech, MaxGain), PeakCeiling / peak);
        if (gain <= 1.05f) return 1f;

        for (int i = 0; i < samples.Length; i++) samples[i] *= gain;
        return gain;
    }
}
