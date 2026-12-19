using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

/// <summary>
/// The always-on host. Program.cs handles the command-line modes and the single-instance check, then runs one of these, either for
/// one typed command (<see cref="RunTypedAsync"/>) or as the push-to-talk assistant (<see cref="RunPushToTalkAsync"/>).
/// The work is split by stage across partial files: Hear (speech to text), Route (which handler), Apps / Desktops / Files /
/// WhatsApp (doing it), Ask (questions and dictation). This file holds the state they share.
/// </summary>
internal sealed partial class MoonLeapHost : IDisposable
{
    readonly bool dry;       // --dry: only show what would happen
    readonly string? typed;  // the --say command; null in push-to-talk mode

    // Settings live in %APPDATA%\MoonLeap\settings.json (edited by MoonLeap.Settings.exe) and are re-read whenever the file changes.
    readonly SettingsStore settingsStore;
    MoonLeapSettings Cfg() => settingsStore.Current;
    readonly NotchDirector notch = new(); // the real notch is attached in push-to-talk mode
    bool paused = false;

    // Voice confirmation: a command that needs a yes/no registers a pending answer; the next utterance (or a Y/N key) resolves it.
    readonly object pendingLock = new();
    TaskCompletionSource<bool>? pendingAnswer = null;
    bool pendingSticky = false;           // a question that survives noise: empty or unrelated speech is ignored, not treated as "no"
    bool pendingCorrectable = false;      // "no, Julian Glass" names the right contact instead of just declining
    string? pendingCorrection = null;
    bool questionSuperseded = false;      // the last question ended because the user said a new command, which is not the same as "no"
    TaskCompletionSource<string>? pendingDictation = null; // the next utterance is message text, not a command
    LowLevelHotkeyHook? answerHook = null; // set once the keyboard hook exists; lets Y / N answer from any app
    PushToTalkRecorder? recorder = null;   // set once the microphone exists
    // Commands run one at a time, in the order they were spoken, so a question and the next utterance cannot collide.
    readonly Channel<string> commands = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    int commandsInFlight = 0;              // running plus waiting
    int voiceInFlight = 0;                 // presses being recorded, plus recordings not yet turned into text and routed
    bool OthersWaiting() => Volatile.Read(ref commandsInFlight) > 1;
    // Nothing being recorded, read or run: whatever the notch shows now is final, so it must not be a spinner.
    void SettleIfIdle() { if (Volatile.Read(ref commandsInFlight) == 0 && Volatile.Read(ref voiceInFlight) == 0) notch.Settle(); }

    readonly UsageStore usage;
    // Contacts get the same two kinds of memory as apps: who is messaged most (a hint when two names sound alike) and how the user's own pronunciation of a
    // name has been heard before ("3N Class" meant Priyan Class), so a phone book full of "... Class" stops being asked about every time.
    readonly UsageStore contactUsage;
    readonly LearnedAliases contactAliases;
    IReadOnlyList<AppEntry> LoadContacts() => contactAliases.Apply(ContactStore.Load());

    readonly AppCatalog catalog;
    readonly ProcessMap processMap;
    IReadOnlyList<AppEntry> Running() => RunningApps.Snapshot(processMap, catalog.Apps);
    IReadOnlyList<AppEntry> RunningAll() => RunningApps.Snapshot(processMap, catalog.Apps, includeBackground: true);

    // Words typed into the open WhatsApp chat (not sent). Saying "send" within two minutes, with WhatsApp still in front, presses Enter.
    DateTime chatDraftAt = DateTime.MinValue;
    bool ChatDraftPending() => DateTime.UtcNow - chatDraftAt < TimeSpan.FromMinutes(2) && WhatsAppInFront();

    // After a bare "search WhatsApp" the next short utterance is a name for the search box. The recogniser has never heard these names
    // (they are not boosted, on purpose), so the words are matched against the saved contacts by sound and the contact's own spelling is typed.
    DateTime nameSearchAt = DateTime.MinValue;
    bool NameSearchPending() => DateTime.UtcNow - nameSearchAt < TimeSpan.FromSeconds(30) && WhatsAppInFront();

    // Push-to-talk only: created by RunPushToTalkAsync, never used by a typed command.
    bool settingsOpenedForModel = false;
    LocalModelRecognizer? localRecognizer;
    ISpeechRecognizer recognizer = null!;
    Timer? trimTimer;
    WaveInCapture? mic;
    PushToTalkRecorder talk = null!;
    LowLevelHotkeyHook? hook;
    NotchWindow? window;
    CompanionWindow? companion;
    readonly CancellationTokenSource cts = new();
    bool capturing = false;
    // Live preview: while the keys are held, re-read the latest speech every ~0.7 s and show it on one line.
    CancellationTokenSource? previewCts = null;
    int previewLineOpen = 0; // 1 while the console line holds an unfinished preview

    // The cloud engine (Settings > Speech > Cloud): Groq's hosted Whisper with the user's own key.
    bool UsingCloud() => Cfg().Speech.Engine == SpeechEngine.Cloud;

    // Between commands the loaded model is handed back to Windows (see WorkingSet), a few seconds after the last transcription.
    // The next command pays about 35 ms to touch it again.
    void TrimSoon() => trimTimer?.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
    void HoldTrim() => trimTimer?.Change(Timeout.Infinite, Timeout.Infinite);

    MoonLeapHost(bool dry, string? typed)
    {
        this.dry = dry;
        this.typed = typed;
        settingsStore = SettingsStore.OpenAndWatch();
        usage = UsageStore.Load();
        var roamingDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap");
        contactUsage = UsageStore.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "contact-usage.json"));
        contactAliases = LearnedAliases.Load(Path.Combine(roamingDir, "learned-contact-aliases.json"), Path.Combine(roamingDir, "learned-contact-pending.json"));
        catalog = AppCatalog.LoadCached();
        processMap = ProcessMap.Load();
    }

    /// <summary>Opens settings and the learning stores, and loads the app catalog (from its cache when there is one).</summary>
    public static async Task<MoonLeapHost> CreateAsync(bool dry, string? typed)
    {
        var loadTimer = Stopwatch.StartNew();
        var host = new MoonLeapHost(dry, typed);
        var catalog = host.catalog;
        if (catalog.HasCache)
        {
            Console.WriteLine($"Loaded {catalog.Apps.Count} apps from cache in {loadTimer.ElapsedMilliseconds} ms (refreshing in background).");
            _ = catalog.RefreshAsync();
        }
        else
        {
            await catalog.RefreshAsync();
            Console.WriteLine($"Indexed {catalog.Apps.Count} apps in {loadTimer.ElapsedMilliseconds} ms (cached for next time).");
        }
        // Older versions attributed processes to apps by timing alone, so a window the user opened during a launch could end up
        // recorded against the wrong app. Drop what other apps own once; the right processes are learned again on the next launch.
        if (host.processMap.IsLegacy)
        {
            var wrong = host.processMap.Migrate((app, process) => AppTracker.OwnedByOthers(new AppEntry(app, app), catalog.Apps).Contains(process));
            foreach (var (app, process) in wrong) Console.WriteLine($"  (process map: {process} is not part of {app}; removed)");
        }
        return host;
    }

    /// <summary>--say: run one typed command and return.</summary>
    public async Task RunTypedAsync()
    {
        Console.WriteLine($"> \"{typed}\"");
        await HandleAsync(typed!);
    }

    /// <summary>The assistant: hold Ctrl+Win, speak, release. Returns when the user quits (tray menu or Ctrl+C).</summary>
    public async Task RunPushToTalkAsync()
    {
        bool useHotwords = Environment.GetEnvironmentVariable("MOONLEAP_HOTWORDS") == "1" || Cfg().Speech.NameHotwords;
        var idleUnload = TimeSpan.FromMinutes(Cfg().Speech.UnloadAfterMinutes);
        Func<string> modelDir = () => FindModelDir(ResolveModelName() ?? "none");
        // The chosen model may be a Parakeet transducer or Whisper; each press goes to the recognizer for the kind installed.
        localRecognizer = new LocalModelRecognizer(modelDir,
            new ParakeetRecognizer(modelDir, idleUnload, hotwordPhrases: useHotwords ? HotwordPhrases : null),
            new WhisperRecognizer(modelDir, () => Cfg().Speech.WhisperLanguage, idleUnload));
        // Names are sent to the cloud engine as a soft hint only when "Favour names I use" is on.
        var cloudRecognizer = new GroqRecognizer(CloudKeyStore.Load, () => Cfg().Speech.CloudModel,
            names: () => Cfg().Speech.NameHotwords ? HotwordPhrases() : []);
        recognizer = new EngineRecognizer(localRecognizer, cloudRecognizer, UsingCloud, () => ResolveModelName() is not null,
            onFallback: reason =>
            {
                Console.WriteLine($"  cloud speech unavailable ({reason}); using the local model");
                notch.Show(NotchKind.Warning, "Cloud speech unavailable", reason);
            });
        Console.WriteLine(UsingCloud()
            ? $"Speech: cloud ({Cfg().Speech.CloudModel}), {(CloudKeyStore.Exists ? "key saved" : "no key yet (Settings > Speech)")}"
            : $"Speech model: {ResolveModelName() ?? "none installed (Settings > Speech)"}{(useHotwords ? " with name hotwords" : "")}");

        trimTimer = new Timer(_ => WorkingSet.Trim(), null, Timeout.Infinite, Timeout.Infinite);

        mic = new WaveInCapture();
        talk = new PushToTalkRecorder(mic, () => Cfg().General.ReleaseTailMs);
        recorder = talk;
        hook = new LowLevelHotkeyHook();
        hook.DictationKeyEnabled = DictationKeyOn(Cfg());
        hook.Start();
        answerHook = hook;
        // No warm start: the model loads when the hotkey first goes down (about a second, overlapping with speech), so MoonLeap
        // costs no speech memory until it is used.
        Console.WriteLine("MoonLeap: hold Ctrl+Win and speak; release to finish. Ctrl+C to quit.");

        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        StartNotch();
        talk.Level += notch.SetLevel;
        StartWakeWord(); // "Hey Moon", when it is on in Settings (Host.Wake.cs)
        StartSnap();     // two snaps start the snap rule, when it is on in Settings > Rules (Host.Rules.cs)

        // Three independent stages, so none of them can make another miss something:
        //   this loop     only starts and stops recordings, and never waits;
        //   HearAllAsync  turns each recording into text, in order, and routes it;
        //   RunCommands   runs the commands, in order (and may wait a long time on a question).
        _ = HearAllAsync(cts.Token);
        _ = RunCommandsAsync(cts.Token);

        try
        {
            await foreach (var signal in hook.Signals.ReadAllAsync(cts.Token)) OnHotkey(signal);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>The notch (top-centre status pill) and the tray icon. If they cannot start, MoonLeap still works from the console.</summary>
    void StartNotch()
    {
        NotchWindow? created = null;
        try
        {
            var w = created = new NotchWindow(Cfg);
            // "Get started…" stays in the tray menu until there is a way to hear and a brain; on the very first run the page opens by itself, once.
            w.ShowGetStarted = () => !MoonLeap.Core.Setup.SetupState.IsComplete(Cfg(), AppContext.BaseDirectory, CloudKeyStore.Exists);
            w.GetStartedRequested += () =>
            {
                if (SettingsApp.Open("Get started") is { } error) { Console.WriteLine("  " + error); notch.Show(NotchKind.Error, "Settings unavailable", "Build MoonLeap.Settings first"); }
            };
            w.SettingsRequested += () =>
            {
                if (SettingsApp.Open() is { } error) { Console.WriteLine("  " + error); notch.Show(NotchKind.Error, "Settings unavailable", "Build MoonLeap.Settings first"); }
            };
            w.PauseToggled += isPaused =>
            {
                // Pause is the "Enabled" setting, so the tray and the settings page always agree.
                var updated = MoonLeapSettings.Parse(Cfg().ToJson());
                updated.General.Enabled = !isPaused;
                SettingsStore.Save(updated);
            };
            w.QuitRequested += () => cts.Cancel();
            settingsStore.Changed += cfg =>
            {
                paused = !cfg.General.Enabled;
                w.SetPaused(paused);
                w.Reconfigure();
                companion?.SetPaused(paused);
                companion?.Reconfigure();
                if (hook is not null) hook.DictationKeyEnabled = DictationKeyOn(cfg);
            };
            paused = !Cfg().General.Enabled;
            w.SetPaused(paused);
            w.Start();
            if (MoonLeap.Core.Setup.SetupState.ShouldOpenOnFirstRun(Cfg(), AppContext.BaseDirectory, CloudKeyStore.Exists) && SettingsApp.Open("Get started") is null)
                MoonLeap.Core.Setup.SetupState.MarkFirstRunShown();
            notch.Inner = StartCompanion() is { } moon ? new CompanionTee(w, moon) : w;
            notch.Show(NotchKind.Success, "MoonLeap is ready", "Hold Ctrl+Win to talk");
            window = w; // disposed with the host
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Notch unavailable ({ex.Message}); continuing without it.");
            created?.Dispose();
        }
    }

    static bool DictationKeyOn(MoonLeapSettings cfg) => cfg.Dictation.Enabled && cfg.Dictation.HoldKey == DictationHoldKey.RightAlt;

    /// <summary>The Moon companion. Optional: if it cannot start, the notch alone shows what MoonLeap is doing.</summary>
    CompanionWindow? StartCompanion()
    {
        try
        {
            var moon = new CompanionWindow(Cfg);
            moon.Start();
            moon.SetPaused(paused);
            companion = moon; // disposed with the host
            return moon;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Companion unavailable ({ex.Message}); continuing without it.");
            return null;
        }
    }

    /// <summary>One hotkey event: start, finish or abandon a recording. Never waits, so no key press is missed.</summary>
    void OnChordSignal(ChordSignal signal)
    {
        try
        {
            switch (signal)
            {
                case ChordSignal.Started:
                    if (paused || !Cfg().General.Enabled) break; // paused from the tray or switched off in Settings
                    if (UsingCloud() ? !CloudKeyStore.Exists && ResolveModelName() is null : ResolveModelName() is null)
                    {
                        // First run: there is nothing to listen with yet. Say so and open the page that sets one up.
                        if (UsingCloud()) notch.Show(NotchKind.Error, "No Groq key", "Add one in Settings > Speech");
                        else notch.Show(NotchKind.Error, "No speech model", "Install one in Settings > Speech");
                        if (!settingsOpenedForModel) { settingsOpenedForModel = true; SettingsApp.Open("Get started"); }
                        break;
                    }
                    NoteHeard();
                    HoldTrim();
                    _ = recognizer.Prepare().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // reported when transcribing
                    try { talk.Begin(); }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"  microphone unavailable: {ex.Message}");
                        notch.Show(NotchKind.Error, "Microphone unavailable", "Check that one is connected and allowed");
                        if (Volatile.Read(ref voiceInFlight) == 0) TrimSoon();
                        break;
                    }
                    capturing = true;
                    Interlocked.Increment(ref voiceInFlight);
                    EndPreviewLine();
                    Console.WriteLine("LISTENING");
                    notch.StartListening();
                    if (Cfg().Speech.LivePreview)
                    {
                        previewCts = new CancellationTokenSource();
                        _ = PreviewLoopAsync(previewCts.Token);
                    }
                    break;

                case ChordSignal.Released:
                    if (!capturing) break;
                    capturing = false;
                    StopPreview();
                    notch.StopListening("Understanding");
                    talk.End(); // keeps recording until the last word is out; HearAllAsync takes it from there
                    break;

                case ChordSignal.Aborted:
                    if (!capturing) break;
                    capturing = false;
                    StopPreview();
                    talk.Abort();
                    if (Interlocked.Decrement(ref voiceInFlight) == 0) TrimSoon();
                    Console.WriteLine("ABORTED (another key pressed)");
                    notch.CancelListening();
                    break;
            }
        }
        catch (Exception ex)
        {
            // One bad press must not end the loop: MoonLeap would look alive in the tray and never listen again.
            capturing = false;
            if (talk.Abort()) Interlocked.Decrement(ref voiceInFlight); // a recording left open would never be delivered
            Console.WriteLine($"  error: {ex.Message}");
            notch.CancelListening();
            notch.Show(NotchKind.Error, "Something went wrong", NotchPolicy.TailForDisplay(ex.Message, 44));
        }
    }

    /// <summary>Disposed in the reverse order of creation, as the top-level <c>using</c> declarations were before the split.</summary>
    public void Dispose()
    {
        BrainDesk.Shutdown();
        DisposeWakeWord();
        DisposeSnap();
        companion?.Dispose();
        window?.Dispose();
        hook?.Dispose();
        if (recorder is not null) talk.Dispose();
        mic?.Dispose();
        trimTimer?.Dispose();
        localRecognizer?.Dispose();
        settingsStore.Dispose();
    }
}
