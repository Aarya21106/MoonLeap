using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace MoonLeap.Core.Audio;

/// <summary>One finished push-to-talk recording.</summary>
/// <param name="Samples">16 kHz mono audio: the pre-roll (if the microphone was already open), the held part, and the release tail.</param>
/// <param name="PreRoll">How many leading samples were recorded before the hotkey went down.</param>
/// <param name="Peak">Largest absolute sample, 0..1.</param>
/// <param name="ReleasedAt">Stopwatch timestamp of the hotkey release.</param>
public sealed record Utterance(float[] Samples, int PreRoll, float Peak, long ReleasedAt)
{
    /// <summary>Samples recorded from the key press onwards.</summary>
    public int Spoken => Samples.Length - PreRoll;

    /// <summary>What the caller passed to <see cref="PushToTalkRecorder.Begin"/> (for example, that this one is dictation).</summary>
    public object? Tag { get; init; }
}

/// <summary>
/// Turns hotkey presses into recordings without losing the edges of quick speech, and without ever making the caller wait:
/// <list type="bullet">
/// <item>After the release it keeps recording until the word being said has ended (at least the configured tail, at most
/// <see cref="ExtraTailMs"/> more), so "yes" said while the keys are already coming up is not cut in half.</item>
/// <item>The microphone stays open for a few seconds after each recording, and for as long as <see cref="HoldWarm"/> is on
/// (a question is waiting). A press during that time starts instantly and includes the last <see cref="PreRollMs"/> of sound,
/// so a word that begins with the key press, or a hair before it, is whole.</item>
/// <item>A new press while the previous recording is still in its tail ends that one on the spot and starts the next; both are
/// delivered, in order, through <see cref="Utterances"/>.</item>
/// </list>
/// Thread-safe. <see cref="Begin"/>, <see cref="End"/> and <see cref="Abort"/> return at once (Begin may open the device).
/// </summary>
public sealed class PushToTalkRecorder : IDisposable
{
    public const int PreRollMs = 300;
    public const int ExtraTailMs = 450;
    private const int QuietMs = 150;
    private const int SampleRate = IAudioCapture.SampleRate;

    private readonly IAudioCapture _mic;
    private readonly Func<int> _minTailMs;
    private readonly TimeSpan _warmFor;
    private readonly object _micGate = new(); // opening and closing the device; always taken before _gate, never after
    private readonly object _gate = new();    // everything below
    private readonly Channel<Utterance> _finished = Channel.CreateUnbounded<Utterance>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Timer _tailWatchdog, _coolDown;
    private readonly float[] _ring = new float[SampleRate * PreRollMs / 1000];
    private int _ringStart, _ringCount;
    private long _ringWritten;                // when the ring last received sound; old sound is never used as pre-roll
    private List<float>? _session;            // the recording in progress (held, or in its release tail)
    private int _preRoll, _releasedAt = -1;   // _releasedAt: session length when the keys came up; -1 while they are held
    private long _releasedTicks;
    private float _peak;
    private bool _holdWarm, _disposed;
    private object? _tag;

    /// <param name="minTailMs">Shortest time to keep recording after the release (the user's "release tail" setting).</param>
    /// <param name="warmFor">How long the microphone stays open after a recording, ready for a quick follow-up.</param>
    public PushToTalkRecorder(IAudioCapture mic, Func<int> minTailMs, TimeSpan? warmFor = null)
    {
        _mic = mic;
        _minTailMs = minTailMs;
        _warmFor = warmFor ?? TimeSpan.FromSeconds(3);
        _tailWatchdog = new Timer(_ => OnTailWatchdog(), null, Timeout.Infinite, Timeout.Infinite);
        _coolDown = new Timer(_ => OnCoolDown(), null, Timeout.Infinite, Timeout.Infinite);
        _mic.SamplesAvailable += OnSamples;
    }

    /// <summary>Finished recordings, oldest first. One arrives for every <see cref="Begin"/> that was not aborted.</summary>
    public ChannelReader<Utterance> Utterances => _finished.Reader;

    /// <summary>Microphone level 0..1 while the hotkey is held, raised on the capture thread.</summary>
    public event Action<float>? Level;

    /// <summary>Hotkey down. Throws if the microphone cannot be opened; nothing is being recorded then.</summary>
    /// <param name="tag">Handed back on the finished <see cref="Utterance"/>, so the caller knows what the recording was for.</param>
    public void Begin(object? tag = null)
    {
        Utterance? cutShort;
        lock (_micGate)
        {
            _coolDown.Change(Timeout.Infinite, Timeout.Infinite);
            lock (_gate)
            {
                cutShort = _session is null ? null : TakeLocked(); // the previous one was still in its tail: it ends here
                _session = new List<float>(SampleRate * 4);
                bool fresh = Stopwatch.GetElapsedTime(_ringWritten) < TimeSpan.FromMilliseconds(200);
                if (fresh) for (int i = 0; i < _ringCount; i++) _session.Add(_ring[(_ringStart + i) % _ring.Length]);
                _preRoll = _session.Count;
                _ringCount = 0;
                _releasedAt = -1;
                _peak = 0;
                _tag = tag;
            }
            if (cutShort is not null) _finished.Writer.TryWrite(cutShort);
            try { _mic.Start(); }
            catch
            {
                lock (_gate) _session = null;
                throw;
            }
        }
    }

    /// <summary>Hotkey up. The recording is delivered once the speaker has stopped, or when the tail runs out.</summary>
    public void End()
    {
        int longest;
        lock (_gate)
        {
            if (_session is null || _releasedAt >= 0) return;
            _releasedAt = _session.Count;
            _releasedTicks = Stopwatch.GetTimestamp();
            longest = MaxTailMs();
        }
        // The tail is measured in recorded audio. If the microphone stops delivering any, this ends the recording anyway.
        _tailWatchdog.Change(longest + 300, Timeout.Infinite);
    }

    /// <summary>Throws away the recording in progress (another key was pressed). False if the keys were not held.</summary>
    public bool Abort()
    {
        lock (_gate)
        {
            if (_session is null || _releasedAt >= 0) return false;
            _session = null;
        }
        _coolDown.Change(_warmFor, Timeout.InfiniteTimeSpan);
        return true;
    }

    /// <summary>The newest audio of the recording being held, for a live preview; null when the keys are not held.</summary>
    public float[]? Snapshot(int maxSamples)
    {
        lock (_gate)
        {
            if (_session is null || _releasedAt >= 0) return null;
            int take = Math.Min(_session.Count, maxSamples);
            return CollectionsMarshal.AsSpan(_session).Slice(_session.Count - take, take).ToArray();
        }
    }

    /// <summary>
    /// While on, the microphone stays open between presses so the next one is caught from its first sound. Turn it on while a
    /// spoken reply is expected and off again afterwards. A microphone that cannot be opened is reported by <see cref="Begin"/>.
    /// </summary>
    public void HoldWarm(bool on)
    {
        lock (_micGate)
        {
            lock (_gate) _holdWarm = on;
            if (on)
            {
                _coolDown.Change(Timeout.Infinite, Timeout.Infinite);
                try { _mic.Start(); } catch { /* the next Begin reports it */ }
            }
            else _coolDown.Change(_warmFor, Timeout.InfiniteTimeSpan);
        }
    }

    private int MaxTailMs() => Math.Max(0, _minTailMs()) + ExtraTailMs;

    private void OnSamples(float[] samples)
    {
        Utterance? done = null;
        bool held;
        lock (_gate)
        {
            if (_disposed) return;
            if (_session is null)
            {
                foreach (var v in samples) PushRing(v);
                _ringWritten = Stopwatch.GetTimestamp();
                return;
            }
            _session.AddRange(samples);
            foreach (var v in samples) _peak = Math.Max(_peak, Math.Abs(v));
            held = _releasedAt < 0;
            if (!held && TailEndedLocked()) done = TakeLocked();
        }
        if (held && Level is { } level)
        {
            double sum = 0;
            foreach (var v in samples) sum += v * v;
            level(MathF.Min(1f, MathF.Sqrt((float)Math.Sqrt(sum / Math.Max(1, samples.Length))) * 2.4f)); // speech RMS is small; sqrt spreads it over 0..1
        }
        if (done is not null) Deliver(done);
    }

    private bool TailEndedLocked()
    {
        int since = _session!.Count - _releasedAt;
        int shortest = Math.Max(0, _minTailMs()) * SampleRate / 1000;
        if (since < shortest) return false;
        if (since >= shortest + ExtraTailMs * SampleRate / 1000) return true;
        return SpeechEndpoint.EndsInSilence(CollectionsMarshal.AsSpan(_session), QuietMs);
    }

    private Utterance TakeLocked()
    {
        var taken = new Utterance(_session!.ToArray(), _preRoll, _peak, _releasedAt >= 0 ? _releasedTicks : Stopwatch.GetTimestamp()) { Tag = _tag };
        _session = null;
        _releasedAt = -1;
        _ringCount = 0;
        return taken;
    }

    private void PushRing(float v)
    {
        if (_ringCount < _ring.Length) { _ring[(_ringStart + _ringCount) % _ring.Length] = v; _ringCount++; }
        else { _ring[_ringStart] = v; _ringStart = (_ringStart + 1) % _ring.Length; }
    }

    private void Deliver(Utterance utterance)
    {
        _tailWatchdog.Change(Timeout.Infinite, Timeout.Infinite);
        _finished.Writer.TryWrite(utterance);
        _coolDown.Change(_warmFor, Timeout.InfiniteTimeSpan);
    }

    private void OnTailWatchdog()
    {
        Utterance taken;
        lock (_gate)
        {
            if (_session is null || _releasedAt < 0) return;
            // A callback left over from the recording before this one: this one has its own on the way.
            if (Stopwatch.GetElapsedTime(_releasedTicks) < TimeSpan.FromMilliseconds(MaxTailMs())) return;
            taken = TakeLocked();
        }
        if (taken.Spoken == 0) Reopen(); // not one buffer since the press: the device is gone or stuck
        _finished.Writer.TryWrite(taken);
        _coolDown.Change(_warmFor, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Closes a microphone that stopped delivering, so the next press opens it afresh (or reports that it is gone).</summary>
    private void Reopen()
    {
        lock (_micGate)
        {
            lock (_gate) if (_session is not null) return;
            try { _mic.Stop(); } catch { /* already gone */ }
        }
    }

    private void OnCoolDown()
    {
        lock (_micGate)
        {
            lock (_gate)
            {
                if (_disposed || _session is not null || _holdWarm) return;
                _ringCount = 0;
            }
            try { _mic.Stop(); } catch { /* unplugged meanwhile */ }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _session = null;
        }
        _mic.SamplesAvailable -= OnSamples;
        _tailWatchdog.Dispose();
        _coolDown.Dispose();
        lock (_micGate) { try { _mic.Stop(); } catch { /* shutting down */ } }
        _finished.Writer.TryComplete();
    }
}
