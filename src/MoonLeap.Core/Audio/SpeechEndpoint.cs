namespace MoonLeap.Core.Audio;

/// <summary>
/// Tells speech from room noise by loudness alone: 20 ms frames, compared with the loudest and the quietest frame of the same
/// clip. Good enough to decide "is the user still talking?" and "was anything said at all?"; it never judges what was said.
/// </summary>
public static class SpeechEndpoint
{
    private const int FrameSize = 320;        // 20 ms at 16 kHz
    private const int MaxFrames = 1500;       // look at the newest 30 s only, so a long dictation stays cheap
    private const float SpeechRatio = 2.5f;   // recorded commands were never below 3.4x their quietest frame; noise alone stayed under 2.7x
    private const float SilentFloor = 0.0005f;

    /// <summary>False when the clip is steady noise or silence: no frame stands out, so there is nothing to transcribe.</summary>
    public static bool HasSpeech(ReadOnlySpan<float> samples)
    {
        Span<float> rms = stackalloc float[MaxFrames];
        int frames = FrameLevels(samples, rms);
        return frames > 0 && StandsOut(rms[..frames], out _, out _);
    }

    /// <summary>
    /// True when the last <paramref name="quietMs"/> hold no speech, measured against the rest of the clip, or when the clip
    /// has no speech at all. Used after the hotkey is released to keep recording until the word being said is finished.
    /// </summary>
    public static bool EndsInSilence(ReadOnlySpan<float> samples, int quietMs = 150)
    {
        Span<float> rms = stackalloc float[MaxFrames];
        int frames = FrameLevels(samples, rms);
        if (frames == 0 || !StandsOut(rms[..frames], out var loud, out var quiet)) return true;

        int window = Math.Max(1, quietMs * AudioFraming.SampleRate / 1000 / FrameSize);
        if (frames < window) return false; // speech, and not enough audio after it yet
        float limit = quiet + 0.1f * (loud - quiet);
        for (int i = frames - window; i < frames; i++)
            if (rms[i] > limit) return false;
        return true;
    }

    /// <summary>RMS of each whole 20 ms frame, aligned to the end of the clip. Returns the number of frames written.</summary>
    private static int FrameLevels(ReadOnlySpan<float> samples, Span<float> rms)
    {
        int frames = Math.Min(samples.Length / FrameSize, rms.Length);
        var tail = samples[(samples.Length - frames * FrameSize)..];
        for (int f = 0; f < frames; f++)
        {
            double energy = 0;
            foreach (var v in tail.Slice(f * FrameSize, FrameSize)) energy += v * v;
            rms[f] = (float)Math.Sqrt(energy / FrameSize);
        }
        return frames;
    }

    private static bool StandsOut(ReadOnlySpan<float> rms, out float loud, out float quiet)
    {
        loud = 0;
        quiet = float.MaxValue;
        foreach (var v in rms) { loud = Math.Max(loud, v); quiet = Math.Min(quiet, v); }
        return loud >= SilentFloor && loud >= quiet * SpeechRatio;
    }
}
