using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Speech;

namespace MoonLeap.Speech;

/// <summary>
/// "Hey Moon": keeps a microphone open, feeds it to the on-device <see cref="WakeWordSpotter"/>, and after the phrase records the command
/// with a <see cref="WakeCommandRecorder"/> until the user stops talking. Nothing is kept or sent anywhere: audio from before the phrase only
/// lives in a short look-back buffer, and a finished command is handed to the caller through <see cref="Commands"/>.
/// <para>The microphone callback only queues buffers; a background thread does the decoding, so a slow moment never stalls the device.
/// While <c>busy</c> says so (push-to-talk or dictation is recording, a command is being transcribed) the spotter is not fed, and a
/// command being recorded is cancelled: the other recording has the same speech.</para>
/// </summary>
public sealed class WakeWordListener : IDisposable
{
    private readonly IAudioCapture _mic;
    private readonly Func<bool> _busy;
    private readonly Channel<float[]> _audio = Channel.CreateBounded<float[]>(new BoundedChannelOptions(200)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true,
    });
    private readonly Channel<WakeCommand> _commands = Channel.CreateUnbounded<WakeCommand>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _gate = new();
    private readonly Thread _worker;
    private readonly Timer _watchdog;
    private (string Dir, string Phrase, double Sensitivity)? _wanted; // what Start asked for; the worker builds the spotter from it
    private (string Dir, string Phrase, double Sensitivity)? _built;
    private WakeWordSpotter? _spotter;
    private WakeCommandRecorder _recorder = new();
    private readonly WakeGate _quiet = new(); // the spotter only decodes while there is sound
    private double _endSilence = 1.0;
    private volatile bool _listening, _cancelRequested, _disposed, _muted, _warmRequested;
    private double _followUpWait = -1; // > 0: open a follow-up recording that waits this long for speech (set by FollowUp, taken by the worker)
    private long _lastAudio = Stopwatch.GetTimestamp();
    private long _busyTicks, _heardSamples, _decodedSamples;

    /// <param name="mic">A microphone used by this listener alone (another user could close it under us).</param>
    /// <param name="busy">True while the wake phrase must be ignored.</param>
    public WakeWordListener(IAudioCapture mic, Func<bool> busy)
    {
        _mic = mic;
        _busy = busy;
        _mic.SamplesAvailable += OnSamples;
        _worker = new Thread(Work) { IsBackground = true, Name = "MoonLeap wake word", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
        _watchdog = new Timer(_ => Watchdog(), null, 5000, 5000);
    }

    /// <summary>The wake phrase was heard; recording of the command has begun. Raised on the listener's thread.</summary>
    public event Action<WakeDetection>? Woke;

    /// <summary>Microphone level 0..1 while a command is being recorded. Raised on the listener's thread.</summary>
    public event Action<float>? Level;

    /// <summary>Something went wrong (the model would not load). The listener stops; the message is for the user.</summary>
    public event Action<string>? Failed;

    /// <summary>
    /// Every recording started by the wake phrase ends up here exactly once, oldest first: also the ones where nothing was said and the
    /// cancelled ones (see <see cref="WakeCommand.End"/>), so the caller can always close what <see cref="Woke"/> opened.
    /// </summary>
    public ChannelReader<WakeCommand> Commands => _commands.Reader;

    public bool IsListening => _listening;

    /// <summary>The room's noise level as the command recorder measures it (RMS).</summary>
    public float NoiseFloor => _recorder.NoiseFloor;

    /// <summary>Share of the audio heard while idle that was loud enough to be decoded (the rest was skipped as quiet).</summary>
    public double DecodedShare => Interlocked.Read(ref _heardSamples) == 0 ? 0 : (double)Interlocked.Read(ref _decodedSamples) / Interlocked.Read(ref _heardSamples);

    /// <summary>Time spent decoding since the start, for measuring the cost of listening.</summary>
    public TimeSpan ProcessingTime => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _busyTicks));

    /// <summary>Opens the microphone and listens for <paramref name="phrase"/>; called again with other values, it switches to them.</summary>
    /// <exception cref="Exception">The microphone could not be opened.</exception>
    public void Start(string modelDir, string phrase, double sensitivity, double endSilenceSeconds)
    {
        lock (_gate)
        {
            _wanted = (modelDir, phrase, Math.Round(sensitivity, 2));
            _endSilence = endSilenceSeconds;
        }
        if (_listening) return;
        _listening = true;
        _lastAudio = Stopwatch.GetTimestamp();
        try { _mic.Start(); }
        catch { _listening = false; throw; }
        _warmRequested = true; // load the spotter now, not on the first sound: the first "Hey Moon" must not wait seconds for it
        _audio.Writer.TryWrite([]);
    }

    /// <summary>
    /// While true the microphone's audio is dropped (MoonLeap is speaking and must not hear itself): no wake phrase, no recording.
    /// Unmuting starts the spotter afresh.
    /// </summary>
    public bool Muted { get => _muted; set => _muted = value; }

    /// <summary>See <see cref="WakeCommandRecorder.TrustLookback"/>: on in conversation mode, so "hey moon pause" said fast is not lost.</summary>
    public bool TrustLookback { get; set; }

    /// <summary>A conversation follow-up: open a recording now, without the wake phrase, that waits up to <paramref name="waitSeconds"/> for speech.</summary>
    public void FollowUp(double waitSeconds)
    {
        Interlocked.Exchange(ref _followUpWait, Math.Max(1, waitSeconds));
        _audio.Writer.TryWrite([]);
    }

    /// <summary>Closes the microphone. A command being recorded is delivered as cancelled.</summary>
    public void Stop()
    {
        if (!_listening) return;
        _listening = false;
        CancelCommand();
        try { _mic.Stop(); } catch { /* already gone */ }
    }

    /// <summary>Ends a command recording in progress; it is delivered as <see cref="WakeRecordEnd.Cancelled"/>.</summary>
    public void CancelCommand()
    {
        _cancelRequested = true;
        _audio.Writer.TryWrite([]); // wakes the worker even when the microphone is closed
    }

    private void OnSamples(float[] samples)
    {
        if (!_listening) return;
        _lastAudio = Stopwatch.GetTimestamp();
        _audio.Writer.TryWrite(samples);
    }

    private void Work()
    {
        var reader = _audio.Reader;
        bool stale = true; // the spotter has seen audio that did not follow on from what comes next
        while (!_disposed)
        {
            float[] samples;
            try
            {
                if (!reader.TryRead(out samples!))
                {
                    if (!reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult()) return;
                    continue;
                }
            }
            catch (ObjectDisposedException) { return; }

            long started = Stopwatch.GetTimestamp();
            try { stale = Process(samples, stale); }
            catch (Exception ex)
            {
                _listening = false;
                try { _mic.Stop(); } catch { /* already gone */ }
                DropSpotter();
                Failed?.Invoke(ex.Message);
            }
            Interlocked.Add(ref _busyTicks, Stopwatch.GetTimestamp() - started);
        }
    }

    private bool Process(float[] samples, bool stale)
    {
        if (_cancelRequested)
        {
            _cancelRequested = false;
            if (_recorder.Cancel() is { } cancelled) _commands.Writer.TryWrite(cancelled);
            stale = true;
        }
        if (!_listening) return stale;
        if (samples.Length == 0 && !_warmRequested && Volatile.Read(ref _followUpWait) <= 0) return stale;
        _warmRequested = false;

        (string Dir, string Phrase, double Sensitivity)? wanted;
        lock (_gate) { wanted = _wanted; _recorder.EndSilenceSeconds = _endSilence; }
        if (wanted is null) return true;
        if (_spotter is null || _built != wanted)
        {
            DropSpotter();
            _spotter = new WakeWordSpotter(wanted.Value.Dir, wanted.Value.Phrase, wanted.Value.Sensitivity);
            _built = wanted;
            stale = false;
        }

        var followUp = Interlocked.Exchange(ref _followUpWait, -1);
        if (followUp > 0 && !_recorder.Recording)
        {
            _recorder.WaitForSpeechSeconds = followUp;
            _recorder.Listen();
        }
        if (samples.Length == 0) return stale;
        if (_muted) return true;

        if (_recorder.Push(samples) is { } finished)
        {
            _commands.Writer.TryWrite(finished);
            return true;
        }
        if (_recorder.Recording)
        {
            if (_busy() && _recorder.Cancel() is { } cancelled) _commands.Writer.TryWrite(cancelled); // Ctrl+Win or dictation took over
            else Level?.Invoke(_recorder.Level);
            return true; // the spotter rests while the command is recorded
        }
        if (_busy()) return true;

        if (stale) { _spotter.Reset(); _quiet.Reset(); }
        Interlocked.Add(ref _heardSamples, samples.Length);
        foreach (var chunk in _quiet.Admit(samples, _recorder.NoiseFloor))
        {
            Interlocked.Add(ref _decodedSamples, chunk.Length);
            if (_spotter.Feed(chunk) is not { Count: > 0 } found) continue;
            if (found.All(d => WakeKeywords.IsDecoy(d.Keyword))) continue; // "hey Mona": not the wake phrase
            found.RemoveAll(d => WakeKeywords.IsDecoy(d.Keyword));
            _recorder.WaitForSpeechSeconds = 5;
            _recorder.TrustLookback = TrustLookback;
            _recorder.Wake();
            _quiet.Reset();
            Woke?.Invoke(found[0]);
            break;
        }
        return false;
    }

    // A microphone that stops delivering (unplugged, taken by another app in exclusive mode) is reopened.
    private void Watchdog()
    {
        if (!_listening || _disposed || Stopwatch.GetElapsedTime(_lastAudio) < TimeSpan.FromSeconds(5)) return;
        try { _mic.Stop(); _mic.Start(); } catch { /* tried again on the next tick */ }
        _lastAudio = Stopwatch.GetTimestamp();
    }

    private void DropSpotter()
    {
        _spotter?.Dispose();
        _spotter = null;
        _built = null;
        _recorder = new WakeCommandRecorder(endSilenceSeconds: _endSilence);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _listening = false;
        _mic.SamplesAvailable -= OnSamples;
        _watchdog.Dispose();
        try { _mic.Stop(); } catch { /* shutting down */ }
        _audio.Writer.TryComplete();
        _worker.Join(TimeSpan.FromSeconds(2));
        _spotter?.Dispose();
        _commands.Writer.TryComplete();
    }
}
