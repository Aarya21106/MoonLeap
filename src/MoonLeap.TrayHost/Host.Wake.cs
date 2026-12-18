using System.Diagnostics;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Models;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Speech;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

// "Hey Moon": an on-device keyword spotter listens for the wake phrase; then MoonLeap listens like Ctrl+Win until the user stops talking,
// and the command takes the same path as a push-to-talk recording. No audio leaves the PC and none is kept before the phrase.
internal sealed partial class MoonLeapHost
{
    WakeWordListener? wake;
    WaveInCapture? wakeMic;        // its own microphone handle: the push-to-talk recorder closes the shared one after each recording
    int wakeRecording = 0;         // 1 from "Hey Moon" until its command is handed on
    string? wakeProblem = null;    // last reason it could not start, so the same warning is not repeated on every settings change
    Timer? wakeModelCheck;         // while Hey Moon is on but its model is missing (being installed from Settings): look again every few seconds

    readonly object wakeGate = new();

    /// <summary>Starts or stops the listener to match the settings; called at start, whenever settings.json changes, and by the model check.</summary>
    void ApplyWakeWord(MoonLeapSettings cfg)
    {
        lock (wakeGate) ApplyWakeWordLocked(cfg);
    }

    void ApplyWakeWordLocked(MoonLeapSettings cfg)
    {
        var w = cfg.WakeWord;
        var modelDir = WakeWordModel.Find(AppContext.BaseDirectory);
        bool want = w.Enabled && cfg.General.Enabled && modelDir is not null;
        if (!want)
        {
            if (wake?.IsListening == true) Console.WriteLine("Hey Moon: off");
            wake?.Stop(); // a command being recorded comes back as cancelled, and is closed in WakeCommandsAsync
            if (w.Enabled && cfg.General.Enabled && modelDir is null)
            {
                WakeProblem("the Hey Moon model is not installed (Settings > Speech)");
                (wakeModelCheck ??= new Timer(_ => { if (WakeWordModel.Find(AppContext.BaseDirectory) is not null) ApplyWakeWord(Cfg()); }))
                    .Change(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
            }
            return;
        }
        wakeModelCheck?.Change(Timeout.Infinite, Timeout.Infinite);
        if (wake is null)
        {
            wakeMic = new WaveInCapture();
            wake = new WakeWordListener(wakeMic, WakeBusy);
            wake.Woke += OnWoke;
            wake.Level += level => { if (Volatile.Read(ref wakeRecording) == 1) notch.SetLevel(level); };
            wake.Failed += message =>
            {
                Console.WriteLine($"  Hey Moon stopped: {message}");
                notch.Show(NotchKind.Error, "Hey Moon stopped", NotchPolicy.TailForDisplay(message, 44));
            };
            _ = WakeCommandsAsync(cts.Token);
        }
        bool wasListening = wake.IsListening;
        try { wake.Start(modelDir!, w.Phrase, w.Sensitivity, w.EndSilenceSeconds); }
        catch (Exception ex) { WakeProblem("the microphone could not be opened: " + ex.Message); return; }
        wakeProblem = null;
        if (!wasListening) Console.WriteLine($"Hey Moon: listening for \"{w.Phrase}\" on this PC (sensitivity {w.Sensitivity:0.##})");
    }

    void WakeProblem(string reason)
    {
        if (wakeProblem == reason) return;
        wakeProblem = reason;
        Console.WriteLine($"Hey Moon is on, but {reason}.");
    }

    // The phrase is ignored while MoonLeap is already hearing something: a Ctrl+Win or dictation recording, or one being turned into text.
    // The same makes the listener cancel its own recording when Ctrl+Win or dictation starts during it (its own recording is not counted).
    bool WakeBusy() => paused || capturing || dictating || Volatile.Read(ref voiceInFlight) > Volatile.Read(ref wakeRecording);

    /// <summary>On the listener's thread: show Listening at once, like a Ctrl+Win press.</summary>
    void OnWoke(WakeDetection detection)
    {
        if (WakeBusy()) { wake?.CancelCommand(); return; } // a press beat it by a hair; the cancelled recording is skipped below
        Interlocked.Increment(ref voiceInFlight);
        Interlocked.Exchange(ref wakeRecording, 1);
        HoldTrim();
        _ = recognizer.Prepare().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // loads while the command is spoken
        EndPreviewLine();
        Console.WriteLine($"HEY MOON (\"{detection.Keyword}\") LISTENING");
        notch.StartListening();
        notch.Show(NotchKind.Listening, "Listening…");
    }

    /// <summary>Each command after "Hey Moon": turn it into text and send it down the push-to-talk path.</summary>
    async Task WakeCommandsAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var command in wake!.Commands.ReadAllAsync(ct))
            {
                if (Interlocked.Exchange(ref wakeRecording, 0) == 0) continue; // cancelled meanwhile (paused, switched off)
                try
                {
                    if (command.End is WakeRecordEnd.Cancelled) { notch.CancelListening(); continue; }
                    if (!command.HeardSpeech)
                    {
                        Console.WriteLine("  (Hey Moon: nothing said after it)");
                        notch.CancelListening();
                        notch.Show(NotchKind.Idle);
                        continue;
                    }
                    notch.StopListening("Understanding");
                    var heard = new Utterance(command.Samples, 0, command.Peak, Stopwatch.GetTimestamp()) { Tag = WakeTag.Instance };
                    await HearAsync(heard);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  error: {ex.Message}");
                    notch.Show(NotchKind.Error, "Couldn't hear that", NotchPolicy.TailForDisplay(ex.Message, 44));
                }
                finally
                {
                    if (Interlocked.Decrement(ref voiceInFlight) == 0) TrimSoon();
                    SettleIfIdle();
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Marks a recording that began with "Hey Moon", so its transcript is cleaned of the phrase before it is routed.</summary>
    sealed class WakeTag
    {
        public static readonly WakeTag Instance = new();
    }

    /// <summary>The command audio starts a moment before the detection, so the transcript may still begin with "moon" or "hey moon".</summary>
    string CleanWakeTranscript(Utterance heard, string text) =>
        heard.Tag is WakeTag ? WakeKeywords.StripWakePhrase(text, Cfg().WakeWord.Phrase) : text;

    void StartWakeWord()
    {
        ApplyWakeWord(Cfg());
        settingsStore.Changed += ApplyWakeWord;
    }

    void DisposeWakeWord()
    {
        settingsStore.Changed -= ApplyWakeWord;
        wakeModelCheck?.Dispose();
        wake?.Dispose();
        wakeMic?.Dispose();
    }
}
