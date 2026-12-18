namespace MoonLeap.Core.Speech;

/// <summary>Why a command recording after the wake phrase ended.</summary>
public enum WakeRecordEnd
{
    /// <summary>The user spoke and then stayed quiet for the end-silence time.</summary>
    Silence,
    /// <summary>The longest allowed command was reached.</summary>
    MaxLength,
    /// <summary>Nothing was said after the wake phrase.</summary>
    NothingSaid,
    /// <summary>Stopped from outside (push-to-talk took over, MoonLeap was paused).</summary>
    Cancelled,
}

/// <summary>One command heard after the wake phrase.</summary>
/// <param name="Samples">16 kHz mono audio: a little of what came before the detection (so a command said in the same breath is whole), then the command.</param>
/// <param name="Peak">Largest absolute sample, 0..1.</param>
/// <param name="End">Why recording stopped.</param>
/// <param name="HeardSpeech">True when speech was heard after the wake phrase.</param>
public sealed record WakeCommand(float[] Samples, float Peak, WakeRecordEnd End, bool HeardSpeech);

/// <summary>
/// After "Hey Moon": records the command until the user stops talking. Fed with every buffer of the microphone, before and after the wake
/// phrase, so it knows the room's noise level and keeps the last moments of sound:
/// <list type="bullet">
/// <item>Recording starts <see cref="LookbackMs"/> before the detection, because the spotter reports the phrase a little after it ends and a
/// command said in the same breath ("hey moon open notepad") has already begun.</item>
/// <item>If the user pauses after the phrase instead, that look-back (the end of "moon") is dropped once the command starts, keeping a short
/// lead-in before the first word.</item>
/// <item>It ends after <see cref="EndSilenceSeconds"/> of quiet following speech, at <see cref="MaxSeconds"/>, or after
/// <see cref="WaitForSpeechSeconds"/> without a word.</item>
/// </list>
/// Speech is told from noise by loudness against the room's noise floor: the quietest 20 ms of the last 2 s. Speech always has quiet gaps
/// between syllables, so it does not lift the floor, while a fan that starts up does within 2 s. Not thread-safe: one caller feeds it.
/// </summary>
public sealed class WakeCommandRecorder
{
    public const int SampleRate = 16000;
    private const int FrameSize = 320;            // 20 ms
    private const float SpeechRatio = 3f;         // a frame this many times the noise floor is speech
    private const float MinSpeechRms = 0.004f;    // about -48 dBFS: quieter than this is never speech
    private const int SpeechFramesToStart = 3;    // 60 ms of speech in a row counts as the command having started
    private const int PauseKeepMs = 300;          // speech starting later than this after the detection: the user paused after "Hey Moon"
    private const int LeadInMs = 250;             // kept before the first word when the look-back is dropped
    private const int FloorFrames = 100;          // the noise floor is the quietest frame of the last 2 s
    private const int GapFrames = 5;              // 100 ms of quiet in the look-back is the pause between the phrase and the command
    private const int LeadFrames = 3;             // 60 ms of that pause is kept before the command

    private readonly float[] _ring;
    private int _ringStart, _ringCount;
    private readonly float[] _frame = new float[FrameSize];
    private readonly float[] _levels = new float[FloorFrames];
    private int _levelAt, _levelCount;
    private int _frameFill;
    private List<float>? _recording;
    private int _wakeAt;            // index in _recording where the detection happened
    private int _framesSinceWake, _speechRun, _silentFrames;
    private bool _heard;
    private float _peak;

    /// <param name="lookbackMs">Audio kept from before the detection.</param>
    public WakeCommandRecorder(int lookbackMs = 700, double endSilenceSeconds = 1.0, double maxSeconds = 10, double waitForSpeechSeconds = 5)
    {
        LookbackMs = Math.Max(0, lookbackMs);
        _ring = new float[Math.Max(1, SampleRate * LookbackMs / 1000)];
        EndSilenceSeconds = endSilenceSeconds;
        MaxSeconds = maxSeconds;
        WaitForSpeechSeconds = waitForSpeechSeconds;
    }

    public int LookbackMs { get; }
    public double EndSilenceSeconds { get; set; }
    public double MaxSeconds { get; set; }
    public double WaitForSpeechSeconds { get; set; }

    /// <summary>The room's current noise level (RMS of a 20 ms frame).</summary>
    public float NoiseFloor { get; private set; } = 0.003f;

    /// <summary>True between <see cref="Wake"/> and the end of the command.</summary>
    public bool Recording => _recording is not null;

    /// <summary>True once the command has started (speech after the wake phrase).</summary>
    public bool HeardSpeech => _heard;

    /// <summary>Loudness of the latest frame, 0..1, for the microphone level display.</summary>
    public float Level { get; private set; }

    /// <summary>The wake phrase was just detected: start recording, beginning with the look-back. Ignored while already recording.</summary>
    public void Wake()
    {
        if (_recording is not null) return;
        _recording = new List<float>(SampleRate * 4);
        for (int i = LookBackStart(); i < _ringCount; i++) _recording.Add(_ring[(_ringStart + i) % _ring.Length]);
        _wakeAt = _recording.Count;
        _ringCount = 0;
        _framesSinceWake = _speechRun = _silentFrames = 0;
        _heard = false;
        _peak = 0;
    }

    /// <summary>
    /// Where the look-back should start: just before the latest pause in it (100 ms or more of quiet), which normally separates "moon" from
    /// a command already begun; the whole look-back when there is no such pause.
    /// </summary>
    private int LookBackStart()
    {
        int frames = _ringCount / FrameSize;
        int offset = _ringCount - frames * FrameSize; // whole frames aligned to the newest sample
        int i = frames - 1;
        while (i >= 0 && IsSpeechFrame(offset + i * FrameSize)) i--;         // the command already being said
        int quietEnd = i;
        while (i >= 0 && !IsSpeechFrame(offset + i * FrameSize)) i--;        // the pause before it
        if (quietEnd - i < GapFrames) return 0;
        return offset + Math.Max(0, quietEnd + 1 - LeadFrames) * FrameSize;   // keep a little of the pause as lead-in
    }

    private bool IsSpeechFrame(int start)
    {
        double energy = 0;
        for (int k = 0; k < FrameSize; k++) { var v = _ring[(_ringStart + start + k) % _ring.Length]; energy += v * v; }
        float rms = (float)Math.Sqrt(energy / FrameSize);
        return rms >= MinSpeechRms && rms >= NoiseFloor * SpeechRatio;
    }

    /// <summary>Feeds microphone audio. Returns the finished command when it ended within these samples, otherwise null.</summary>
    public WakeCommand? Push(ReadOnlySpan<float> samples)
    {
        WakeCommand? done = null;
        foreach (var v in samples)
        {
            if (_recording is not null) { _recording.Add(v); _peak = Math.Max(_peak, Math.Abs(v)); }
            else PushRing(v);
            _frame[_frameFill++] = v;
            if (_frameFill < FrameSize) continue;
            _frameFill = 0;
            var end = OnFrame();
            if (end is { } why) done ??= Take(why);
        }
        return done;
    }

    /// <summary>Stops a recording in progress. Returns what was recorded, or null when nothing was being recorded.</summary>
    public WakeCommand? Cancel() => _recording is null ? null : Take(WakeRecordEnd.Cancelled);

    private WakeRecordEnd? OnFrame()
    {
        double energy = 0;
        foreach (var v in _frame) energy += v * v;
        float rms = (float)Math.Sqrt(energy / FrameSize);
        Level = MathF.Min(1f, MathF.Sqrt(rms) * 2.4f);
        _levels[_levelAt] = rms;
        _levelAt = (_levelAt + 1) % FloorFrames;
        _levelCount = Math.Min(_levelCount + 1, FloorFrames);
        float floor = float.MaxValue;
        for (int i = 0; i < _levelCount; i++) floor = Math.Min(floor, _levels[i]);
        NoiseFloor = Math.Max(floor, 0.00005f);
        bool speech = rms >= MinSpeechRms && rms >= NoiseFloor * SpeechRatio;

        if (_recording is null) return null;
        _framesSinceWake++;
        if (speech) { _speechRun++; _silentFrames = 0; }
        else { _speechRun = 0; _silentFrames++; }

        if (!_heard && _speechRun >= SpeechFramesToStart)
        {
            _heard = true;
            int startedAt = _recording.Count - SpeechFramesToStart * FrameSize;
            if (startedAt - _wakeAt > PauseKeepMs * SampleRate / 1000)
            {
                int cut = Math.Max(0, startedAt - LeadInMs * SampleRate / 1000);
                _recording.RemoveRange(0, cut);
                _wakeAt = Math.Max(0, _wakeAt - cut);
            }
        }

        double since = _framesSinceWake * FrameSize / (double)SampleRate;
        if (since >= MaxSeconds) return WakeRecordEnd.MaxLength;
        if (_heard && _silentFrames * FrameSize >= EndSilenceSeconds * SampleRate) return WakeRecordEnd.Silence;
        if (!_heard && since >= WaitForSpeechSeconds) return WakeRecordEnd.NothingSaid;
        return null;
    }

    private WakeCommand Take(WakeRecordEnd why)
    {
        var samples = _recording!.ToArray();
        var command = new WakeCommand(samples, _peak, why, _heard);
        _recording = null;
        _ringCount = 0;
        return command;
    }

    private void PushRing(float v)
    {
        if (_ringCount < _ring.Length) { _ring[(_ringStart + _ringCount) % _ring.Length] = v; _ringCount++; }
        else { _ring[_ringStart] = v; _ringStart = (_ringStart + 1) % _ring.Length; }
    }
}
