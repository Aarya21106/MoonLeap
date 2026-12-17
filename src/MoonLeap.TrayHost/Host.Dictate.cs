using MoonLeap.Core.Dictation;
using MoonLeap.Core.Input;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.TrayHost;

// Dictation: hold Right Alt (or say "type …" with Ctrl+Win) and the words are typed where the cursor is.
internal sealed partial class MoonLeapHost
{
    /// <summary>Where a dictation recording will be typed: the window in front, and its program, when the key went down.</summary>
    sealed record DictationTarget(nint Window, string? App);

    bool dictating; // a Right Alt recording is being held (only touched by the hotkey loop)
    readonly object typedLock = new();
    nint lastTypedWindow;
    int lastTypedChars;
    DateTime lastTypedAt = DateTime.MinValue;

    static readonly TimeSpan ContinueWithin = TimeSpan.FromSeconds(30), ScratchWithin = TimeSpan.FromMinutes(2);

    void OnHotkey(HotkeySignal signal)
    {
        if (signal.Source == HotkeySource.Talk)
        {
            if (signal.Signal == ChordSignal.Started && dictating) return; // one recording at a time
            OnChordSignal(signal.Signal);
        }
        else OnDictationSignal(signal.Signal);
    }

    void OnDictationSignal(ChordSignal signal)
    {
        try
        {
            switch (signal)
            {
                case ChordSignal.Started:
                    var cfg = Cfg();
                    if (capturing || paused || !cfg.General.Enabled || !cfg.Dictation.Enabled || cfg.Dictation.HoldKey != DictationHoldKey.RightAlt) break;
                    if (UsingCloud() ? !CloudKeyStore.Exists && ResolveModelName() is null : ResolveModelName() is null)
                    {
                        notch.Show(NotchKind.Error, "No speech model", "Install one in Settings > Speech");
                        break;
                    }
                    // Checked before listening, so the user learns at once that nothing would be typed here.
                    var window = DictationTyper.Foreground();
                    var check = DictationTyper.Check(window);
                    if (check != TypeOutcome.Typed) { ShowNotTyped(check); break; }

                    HoldTrim();
                    _ = recognizer.Prepare().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    try { talk.Begin(new DictationTarget(window, KeyboardInjector.ForegroundProcessName())); }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"  microphone unavailable: {ex.Message}");
                        notch.Show(NotchKind.Error, "Microphone unavailable", "Check that one is connected and allowed");
                        if (Volatile.Read(ref voiceInFlight) == 0) TrimSoon();
                        break;
                    }
                    dictating = true;
                    Interlocked.Increment(ref voiceInFlight);
                    EndPreviewLine();
                    Console.WriteLine("DICTATING");
                    notch.StartListening();
                    notch.Show(NotchKind.Listening, "Dictating");
                    break;

                case ChordSignal.Released:
                    if (!dictating) break;
                    dictating = false;
                    notch.StopListening("Writing");
                    talk.End();
                    break;

                case ChordSignal.Aborted:
                    if (!dictating) break;
                    dictating = false;
                    talk.Abort();
                    if (Interlocked.Decrement(ref voiceInFlight) == 0) TrimSoon();
                    Console.WriteLine("DICTATION CANCELLED (another key pressed)");
                    notch.CancelListening();
                    break;
            }
        }
        catch (Exception ex)
        {
            if (dictating && talk.Abort()) Interlocked.Decrement(ref voiceInFlight);
            dictating = false;
            Console.WriteLine($"  error: {ex.Message}");
            notch.CancelListening();
        }
    }

    /// <summary>A finished dictation recording, or "type …" said with Ctrl+Win: format the words and type them.</summary>
    async Task DictateAsync(string transcript, nint window, string? app)
    {
        var cfg = Cfg().Dictation;
        bool continues;
        lock (typedLock) continues = lastTypedWindow == window && DateTime.UtcNow - lastTypedAt < ContinueWithin;
        var result = DictationFormatter.Format(transcript, DictationFormatter.OptionsFor(cfg, app, continues));
        if (result.IsEmpty) { notch.Show(NotchKind.Warning, "Didn't catch that", "Hold Right Alt and speak"); return; }

        switch (result.Action)
        {
            case DictationAction.PressEnter:
                Console.WriteLine("  -> press Enter");
                if (dry) return;
                var sent = await Task.Run(() => DictationTyper.PressEnter(window));
                if (sent == TypeOutcome.Typed) { lock (typedLock) lastTypedAt = DateTime.MinValue; notch.Show(NotchKind.Success, "Pressed Enter"); }
                else ShowNotTyped(sent);
                return;

            case DictationAction.ScratchThat:
                int count;
                lock (typedLock) count = lastTypedWindow == window && DateTime.UtcNow - lastTypedAt < ScratchWithin ? lastTypedChars : 0;
                Console.WriteLine($"  -> remove the last dictation ({count} characters)");
                if (count == 0) { notch.Show(NotchKind.Warning, "Nothing to remove", "Only the last dictation, in the same window"); return; }
                if (dry) return;
                var erased = await Task.Run(() => DictationTyper.Erase(count, window));
                if (erased == TypeOutcome.Typed) { lock (typedLock) { lastTypedChars = 0; lastTypedAt = DateTime.MinValue; } notch.Show(NotchKind.Success, "Removed"); }
                else ShowNotTyped(erased);
                return;
        }

        Console.WriteLine($"  -> type: \"{result.PlainText.Replace("\n", " / ")}\"");
        if (dry) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var (outcome, typed) = await Task.Run(() => DictationTyper.Type(result.Pieces, window));
        Console.WriteLine($"  {typed} characters in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms");
        lock (typedLock)
        {
            if (typed > 0) { lastTypedWindow = window; lastTypedChars = typed; lastTypedAt = DateTime.UtcNow; }
        }
        if (outcome == TypeOutcome.Typed) notch.Show(NotchKind.Success, "Typed", NotchPolicy.TailForDisplay(result.PlainText.Replace('\n', ' '), 30));
        else
        {
            Console.WriteLine($"  stopped after {typed} characters: {outcome}");
            ShowNotTyped(outcome, typed > 0);
        }
    }

    void ShowNotTyped(TypeOutcome why, bool partly = false)
    {
        var (title, detail) = why switch
        {
            TypeOutcome.PasswordField => ("Not typed", "MoonLeap never types into password boxes"),
            TypeOutcome.WindowChanged => (partly ? "Stopped typing" : "Not typed", "The window in front changed"),
            TypeOutcome.ReadOnlyField => ("Not typed", "This field can't be written in"),
            _ => (partly ? "Stopped typing" : "Not typed", "Click into a text box first"),
        };
        Console.WriteLine($"  {title}: {detail}");
        notch.Show(why == TypeOutcome.PasswordField ? NotchKind.Error : NotchKind.Warning, title, detail);
    }
}
