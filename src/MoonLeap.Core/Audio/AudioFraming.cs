namespace MoonLeap.Core.Audio;

/// <summary>Shapes an utterance the way the speech model needs it: silence around short clips, long clips cut at pauses.</summary>
public static class AudioFraming
{
    public const int SampleRate = 16000;
    private const int FrameSize = 320; // 20 ms

    /// <summary>
    /// Adds silence before and after. Without it the model drops or garbles the last word of a short command
    /// ("Open" for "Open Chrome"), because push-to-talk audio starts and ends right on the speech.
    /// </summary>
    public static float[] Pad(float[] samples, int leadMs = 250, int tailMs = 400)
    {
        int lead = SampleRate * leadMs / 1000, tail = SampleRate * tailMs / 1000;
        var padded = new float[lead + samples.Length + tail];
        samples.CopyTo(padded, lead);
        return padded;
    }

    /// <summary>
    /// Cuts long audio into pieces of at most <paramref name="maxSeconds"/>, each cut placed on the quietest moment in the
    /// second half of the piece. Decoding a long recording in one go loses words and makes memory grow with its length.
    /// </summary>
    public static IReadOnlyList<float[]> SplitAtPauses(float[] samples, double maxSeconds = 10)
    {
        int max = Math.Max(FrameSize * 2, (int)(maxSeconds * SampleRate));
        if (samples.Length <= max) return [samples];

        var pieces = new List<float[]>();
        int start = 0;
        while (samples.Length - start > max)
        {
            int cut = QuietestFrame(samples, start + max / 2, start + max);
            pieces.Add(samples[start..cut]);
            start = cut;
        }
        pieces.Add(samples[start..]);
        return pieces;
    }

    /// <summary>Middle of the lowest-energy 20 ms frame in [from, to).</summary>
    private static int QuietestFrame(float[] samples, int from, int to)
    {
        int best = to;
        double bestEnergy = double.MaxValue;
        for (int f = from; f + FrameSize <= to; f += FrameSize)
        {
            double energy = 0;
            for (int i = f; i < f + FrameSize; i++) energy += samples[i] * samples[i];
            if (energy < bestEnergy) { bestEnergy = energy; best = f + FrameSize / 2; }
        }
        return best;
    }
}
