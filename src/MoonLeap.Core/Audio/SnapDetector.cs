namespace MoonLeap.Core.Audio;

/// <summary>
/// Spots exactly two finger snaps, 250-700 ms apart, in 16 kHz mono audio. A snap is a short, loud, bright click out of quiet: it rises
/// within a few milliseconds, its energy is mostly high frequencies, and it is gone (20 dB down) within about 60 ms. Speech, music and
/// a run of typing clicks fail one of those tests or come as more than two. Thresholds are deliberately strict: a missed snap is better
/// than a rule that fires on its own.
/// </summary>
public sealed class SnapDetector
{
    public const int SampleRate = 16000;
    private const int Block = 32;                 // 2 ms
    private const int PreQuietBlocks = 75;        // 150 ms of quiet before a snap
    private const int DecayBlocks = 30;           // 60 ms to fall 20 dB
    private const int MinGapBlocks = 125;         // 250 ms
    private const int MaxGapBlocks = 350;         // 700 ms
    private const float MinRms = 0.03f;           // about -30 dBFS in 2 ms
    private const float MinPeak = 0.12f;
    private const float OverFloor = 18f;          // 25 dB over the room
    private const float MinBrightness = 0.25f;    // energy of the sample differences over the energy: high for clicks, near 0 for voice

    private readonly float[] _block = new float[Block];
    private int _fill;
    private float _last;
    private long _blockIndex;
    private float _floor = 0.002f;
    private readonly Queue<float> _recent = new();

    // the transient being followed
    private long _onset = -1;
    private float _transientPeak;
    private float _brightAtPeak;
    private bool _bad;

    private readonly List<long> _snaps = [];
    private long _holdUntil;

    /// <summary>Raised (on the caller's thread) once two snaps, and only two, have been heard.</summary>
    public event Action? DoubleSnap;

    /// <summary>How many single snaps have been accepted so far (for tests and logging).</summary>
    public int SnapsHeard { get; private set; }

    public void Reset()
    {
        _fill = 0; _onset = -1; _snaps.Clear(); _recent.Clear();
    }

    public void Process(ReadOnlySpan<float> samples)
    {
        foreach (var x in samples)
        {
            _block[_fill++] = x;
            if (_fill == Block) { OnBlock(); _fill = 0; }
        }
    }

    private void OnBlock()
    {
        double energy = 0, diff = 0; float peak = 0;
        for (int i = 0; i < Block; i++)
        {
            var x = _block[i];
            energy += x * x;
            var d = x - (i == 0 ? _last : _block[i - 1]);
            diff += d * d;
            peak = Math.Max(peak, Math.Abs(x));
        }
        _last = _block[Block - 1];
        float rms = (float)Math.Sqrt(energy / Block);
        float bright = energy > 1e-12 ? (float)(diff / energy) : 0;
        long now = _blockIndex++;

        if (_onset >= 0) Follow(now, rms, bright, peak);
        else if (now >= _holdUntil && IsOnset(rms, peak))
        {
            _onset = now; _transientPeak = rms; _brightAtPeak = bright; _bad = false;
        }
        else if (rms > Math.Max(_floor * 8, 0.01f) && _snaps.Count > 0 && now - _snaps[^1] > DecayBlocks)
        {
            // Something loud that is not a snap (a word, a bang) in the middle of a pair: start over.
            _snaps.Clear();
        }

        if (_onset < 0)
        {
            // The room level follows quiet quickly and loud slowly.
            _floor = rms < _floor ? _floor * 0.9f + rms * 0.1f : _floor + (rms - _floor) * 0.002f;
            _floor = Math.Max(_floor, 0.0003f);
        }
        _recent.Enqueue(rms);
        while (_recent.Count > PreQuietBlocks + 4) _recent.Dequeue();

        // The pair is decided once no third snap can come.
        if (_snaps.Count == 2 && now - _snaps[1] > MaxGapBlocks && _onset < 0)
        {
            _snaps.Clear();
            DoubleSnap?.Invoke();
            _holdUntil = now + MinGapBlocks;
        }
        else if (_snaps.Count == 1 && now - _snaps[0] > MaxGapBlocks && _onset < 0) _snaps.Clear();
    }

    private bool IsOnset(float rms, float peak)
    {
        if (rms < MinRms || peak < MinPeak || rms < _floor * OverFloor) return false;
        // Fast attack and quiet before: every block in the last 150 ms (bar the two just before, the attack itself) was 20 dB lower.
        int k = 0, count = _recent.Count;
        if (count < PreQuietBlocks) return false;
        foreach (var r in _recent)
        {
            bool attack = k >= count - 2;
            if (!attack && r > rms * 0.1f) return false;
            if (attack && r > rms * 0.5f) return false;
            k++;
        }
        return true;
    }

    private void Follow(long now, float rms, float bright, float peak)
    {
        long age = now - _onset;
        if (age <= 3 && rms > _transientPeak) { _transientPeak = rms; _brightAtPeak = Math.Max(_brightAtPeak, bright); }
        else if (age > 3 && rms > _transientPeak) _bad = true; // still growing: not a click
        if (age <= 2) _brightAtPeak = Math.Max(_brightAtPeak, bright);
        if (age < DecayBlocks) return;

        bool decayed = rms < _transientPeak * 0.1f;
        bool ok = !_bad && decayed && _brightAtPeak >= MinBrightness;
        long onset = _onset;
        _onset = -1;
        if (!ok)
        {
            _snaps.Clear();
            _holdUntil = now + 250; // half a second of calm before listening again
            return;
        }
        SnapsHeard++;
        if (_snaps.Count == 0) { _snaps.Add(onset); return; }
        long gap = onset - _snaps[^1];
        if (_snaps.Count == 1 && gap >= MinGapBlocks && gap <= MaxGapBlocks) { _snaps.Add(onset); return; }
        if (_snaps.Count == 1 && gap > MaxGapBlocks) { _snaps[0] = onset; return; }
        // Too quick, or a third one: not a double snap. Wait for calm.
        _snaps.Clear();
        _holdUntil = now + 500;
    }
}
