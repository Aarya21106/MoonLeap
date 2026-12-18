namespace MoonLeap.Core.Speech;

/// <summary>
/// Saves the keyword spotter's work in a quiet room: audio is only passed on while there is sound above the room's noise floor, and for
/// <see cref="HoldMs"/> after it. When sound starts, the last <see cref="PreRollMs"/> are passed on first, so the soft start of "hey" is
/// not lost. Silence never contains the wake phrase, so nothing is missed by skipping it. Not thread-safe: one caller feeds it.
/// </summary>
public sealed class WakeGate(int preRollMs = 800, int holdMs = 1500)
{
    private const int SampleRate = 16000;
    private const float MinSoundRms = 0.003f;  // about -50 dBFS; speech at the microphone is -40 to -20
    private const float SoundRatio = 3f;       // a buffer this many times the noise floor (its quietest moments) is sound worth checking

    private readonly Queue<float[]> _preRoll = new();
    private int _preRollSamples;
    private long _openFor; // samples the gate stays open

    public int PreRollMs { get; } = preRollMs;
    public int HoldMs { get; } = holdMs;

    /// <summary>True while audio is being passed on.</summary>
    public bool IsOpen => _openFor > 0;

    /// <summary>The audio to give the spotter now, oldest first: nothing while it is quiet, the pre-roll and this buffer when sound starts.</summary>
    /// <param name="noiseFloor">The room's noise level as RMS (see <see cref="WakeCommandRecorder.NoiseFloor"/>).</param>
    public IReadOnlyList<float[]> Admit(float[] samples, float noiseFloor)
    {
        if (samples.Length == 0) return [];
        double energy = 0;
        foreach (var v in samples) energy += v * v;
        float rms = (float)Math.Sqrt(energy / samples.Length);
        bool sound = rms >= MinSoundRms && rms >= noiseFloor * SoundRatio;

        if (sound)
        {
            bool opening = _openFor <= 0;
            _openFor = (long)HoldMs * SampleRate / 1000;
            if (!opening) return [samples];
            var passed = new List<float[]>(_preRoll.Count + 1);
            passed.AddRange(_preRoll);
            passed.Add(samples);
            _preRoll.Clear();
            _preRollSamples = 0;
            return passed;
        }
        if (_openFor > 0)
        {
            _openFor -= samples.Length;
            return [samples];
        }
        _preRoll.Enqueue(samples);
        _preRollSamples += samples.Length;
        while (_preRollSamples - _preRoll.Peek().Length >= PreRollMs * SampleRate / 1000) _preRollSamples -= _preRoll.Dequeue().Length;
        return [];
    }

    /// <summary>Closes the gate and forgets the pre-roll (after a pause in listening).</summary>
    public void Reset()
    {
        _preRoll.Clear();
        _preRollSamples = 0;
        _openFor = 0;
    }
}
