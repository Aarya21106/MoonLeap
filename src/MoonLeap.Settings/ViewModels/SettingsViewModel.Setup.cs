using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using MoonLeap.Brain;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Models;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Setup;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.Settings.ViewModels;

public enum SetupStepState { Waiting, Running, Done, Skipped, Failed, Cancelled }

/// <summary>One line of the Get started progress list: what it installs, how big it is, and how it is going.</summary>
public sealed class SetupStep(string title, string glyph) : INotifyPropertyChanged
{
    private SetupStepState _state = SetupStepState.Waiting;
    private string _detail = "", _size = "", _status = "";
    private double _percent;
    private bool _indeterminate;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; } = title;
    public string Glyph { get; } = glyph;
    /// <summary>What will be installed or used ("Parakeet Unified, the most accurate"), or why it is skipped.</summary>
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    /// <summary>The download size, shown before starting ("478 MB"); empty when nothing is downloaded.</summary>
    public string Size { get => _size; set => Set(ref _size, value); }
    public string Status { get => _status; set { if (Set(ref _status, value)) Raise(nameof(HasStatus)); } }
    public bool HasStatus => _status.Length > 0;
    public double Percent { get => _percent; set => Set(ref _percent, value); }
    public bool Indeterminate { get => _indeterminate; set => Set(ref _indeterminate, value); }
    /// <summary>Bytes downloaded, and bytes needed on disk while it installs (download and unpacked files side by side).</summary>
    public long DownloadBytes { get; set; }
    public long DiskBytes { get; set; }
    public string DiskRoot { get; set; } = "";

    public SetupStepState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            foreach (var n in new[] { nameof(IsRunning), nameof(StateGlyph), nameof(IsDone), nameof(IsProblem), nameof(IsPending) }) Raise(n);
        }
    }

    public bool IsRunning => _state == SetupStepState.Running;
    public bool IsDone => _state is SetupStepState.Done or SetupStepState.Skipped;
    public bool IsProblem => _state is SetupStepState.Failed or SetupStepState.Cancelled;
    public bool IsPending => _state == SetupStepState.Waiting;
    /// <summary>Check mark when done or already there, a cross when it failed or was cancelled, a dot while waiting.</summary>
    public string StateGlyph => _state switch
    {
        SetupStepState.Done or SetupStepState.Skipped => "\uE73E",
        SetupStepState.Failed => "\uE783",
        SetupStepState.Cancelled => "\uE711",
        SetupStepState.Running => "\uE896",
        _ => "\uE91F",
    };

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One line of the "Your setup" checklist. <see cref="Keys"/> is shown as key caps ("Ctrl + Win").</summary>
public sealed record SetupCheck(string Title, string Detail, bool Ok, string Keys = "")
{
    public string Glyph => Ok ? "\uE73E" : "\uE7BA";
    public bool HasKeys => Keys.Length > 0;
}

// Settings > Get started: one button that installs what MoonLeap needs (speech model, Hey Moon listener, a brain), a checklist of
// what is set up, and a quick self-test. It only drives the installers the Speech and Brains pages already use, so their cards show
// the same progress. Nothing here writes settings until the button is pressed.
public sealed partial class SettingsViewModel
{
    /// <summary>The speech model Get started installs: the first in the catalog, the most accurate.</summary>
    public static ModelInfo RecommendedSpeechModel => ModelCatalog.Find("parakeet-unified") ?? ModelCatalog.All[0];
    public static LocalBrainModel RecommendedBrainModel => LocalBrainCatalog.Find("gemma-4-e2b") ?? LocalBrainCatalog.All[0];
    private const long DiskHeadroomBytes = 300_000_000;

    private SetupStep? _speechStep, _wakeStep, _brainStep;
    private bool _setupRunning, _setupCancelled, _setupProbing, _setupAlsoHeyMoon, _setupWatching;
    private string? _ollamaPick;
    private string _setupMessage = "";
    private bool _setupMessageIsError;
    private string _setupSizeText = "", _setupDiskText = "";
    private bool _setupDiskOk = true;

    public IReadOnlyList<SetupStep> SetupSteps
    {
        get
        {
            if (_speechStep is null)
            {
                _speechStep = new SetupStep("Speech recognition", "\uE720");
                _wakeStep = new SetupStep("“Hey Moon” listener", "\uE7F5");
                _brainStep = new SetupStep("Brain", "\uEA80");
                _setupAlsoHeyMoon = _s.WakeWord.Enabled;
                WatchSetupState();
                _ = RefreshSetupPlanAsync();
            }
            return [_speechStep, _wakeStep!, _brainStep!];
        }
    }

    public bool SetupRunning => _setupRunning;
    public bool SetupIdle => !_setupRunning;
    /// <summary>Something is left to install or switch on, and nothing is running.</summary>
    public bool SetupCanStart => !_setupRunning && !_setupProbing && SetupSteps.Any(s => s.State is SetupStepState.Waiting or SetupStepState.Failed or SetupStepState.Cancelled);
    public string SetupButtonText => _setupProbing ? "Checking this PC…" : SetupSteps.All(s => s.IsDone) ? "Everything is installed" : "Set up MoonLeap";
    public string SetupSizeText { get => _setupSizeText; private set => SetField(ref _setupSizeText, value); }
    public string SetupDiskText { get => _setupDiskText; private set => SetField(ref _setupDiskText, value); }
    public bool SetupDiskOk { get => _setupDiskOk; private set => SetField(ref _setupDiskOk, value); }
    public string SetupMessage { get => _setupMessage; private set { if (SetField(ref _setupMessage, value)) Raise(nameof(HasSetupMessage)); } }
    public bool HasSetupMessage => _setupMessage.Length > 0;
    public bool SetupMessageIsError { get => _setupMessageIsError; private set => SetField(ref _setupMessageIsError, value); }

    /// <summary>Ticked: Hey Moon is turned on once its listener is installed. Unticked leaves it as it is.</summary>
    public bool SetupAlsoHeyMoon { get => _setupAlsoHeyMoon; set => SetField(ref _setupAlsoHeyMoon, value); }

    public bool IsSetupComplete => SetupState.IsComplete(_s, AppContext.BaseDirectory, CloudKeyStore.Exists);

    // ---- the plan ----

    /// <summary>Works out what each step will do, and the sizes, without changing anything. Looks for Ollama's Gemma off the UI thread.</summary>
    public async Task RefreshSetupPlanAsync()
    {
        _ = SetupSteps;
        if (_setupRunning) return;
        PlanSpeech();
        PlanWake();
        _setupProbing = true;
        RaiseSetupButtons();
        _brainStep!.State = SetupStepState.Waiting;
        _brainStep.Detail = "Looking for a brain on this PC…";
        _brainStep.Size = "";
        _brainStep.Status = "";
        UpdateSetupTotals();
        try
        {
            var ready = ConfiguredBrainText();
            _ollamaPick = ready is null ? await FindOllamaGemmaAsync() : null;
            PlanBrain(ready);
        }
        finally
        {
            _setupProbing = false;
            UpdateSetupTotals();
            RaiseSetupButtons();
            RaiseSetupChecklist();
        }
    }

    private void PlanSpeech()
    {
        var step = _speechStep!;
        step.Status = "";
        step.DownloadBytes = step.DiskBytes = 0;
        step.Size = "";
        var installed = Models.FirstOrDefault(m => m.Installed);
        if (_s.Speech.Engine == SpeechEngine.Cloud && CloudKeyStore.Exists) Skip(step, "Uses Groq cloud speech, with your key.");
        else if (installed is not null) {
            if (_s.Speech.Engine == SpeechEngine.Cloud) { step.State = SetupStepState.Waiting; step.Detail = $"Cloud speech is chosen but has no Groq key. Switches to {installed.Name}, already on this PC."; }
            else Skip(step, $"{installed.Name} is installed.");
        }
        else
        {
            var m = RecommendedSpeechModel;
            step.State = SetupStepState.Waiting;
            step.Detail = $"{m.Title.Split(" (")[0]}: the most accurate model. Runs on this PC.";
            step.DownloadBytes = m.DownloadBytes;
            step.DiskBytes = m.DownloadBytes + m.DiskMb * 1_000_000L;
            step.DiskRoot = ModelLocations.UserRoot;
            step.Size = SizeText(m.DownloadBytes);
        }
    }

    private void PlanWake()
    {
        var step = _wakeStep!;
        step.Status = "";
        step.DownloadBytes = step.DiskBytes = 0;
        step.Size = "";
        if (WakeModel.Installed) { Skip(step, "Installed."); return; }
        var m = WakeWordModel.Info;
        step.State = SetupStepState.Waiting;
        step.Detail = "A tiny model that only listens for “Hey Moon”. On this PC, nothing is recorded.";
        step.DownloadBytes = m.DownloadBytes;
        step.DiskBytes = m.DownloadBytes + m.DiskMb * 1_000_000L;
        step.DiskRoot = ModelLocations.UserRoot;
        step.Size = SizeText(m.DownloadBytes);
    }

    private void PlanBrain(string? ready)
    {
        var step = _brainStep!;
        step.DownloadBytes = step.DiskBytes = 0;
        step.Size = "";
        if (ready is not null) { Skip(step, ready); return; }
        step.State = SetupStepState.Waiting;
        if (_ollamaPick is not null)
        {
            step.Detail = $"Uses {_ollamaPick} from your Ollama. Nothing to download.";
            return;
        }
        var m = RecommendedBrainModel;
        var runtime = LocalBrainLocations.IsRuntimeInstalled() ? 0 : LocalBrainCatalog.Runtime.Bytes;
        step.Detail = $"Built-in {m.Title.Split(" (")[0]}: about a second per command, free and private."
            + (runtime > 0 ? $" Includes the {SizeText(runtime)} brain engine." : "");
        step.DownloadBytes = m.Bytes + runtime;
        step.DiskBytes = m.Bytes + (runtime > 0 ? runtime + LocalBrainCatalog.Runtime.UnpackedBytes : 0);
        step.DiskRoot = LocalBrainLocations.DefaultRoot;
        step.Size = SizeText(step.DownloadBytes);
    }

    /// <summary>The brain that is already set up, in words, or null when Get started should set one up.</summary>
    private string? ConfiguredBrainText()
    {
        var b = _s.Brains;
        if (!b.Enabled) return "Brains are switched off on the Brains page.";
        if (b.Mode == BrainMode.CloudOnly) return $"Cloud only: {BrainCatalog.DisplayName(b.CloudProvider)} (Brains page).";
        switch (b.LocalProvider)
        {
            case BrainProvider.BuiltIn:
                return LocalBrainCatalog.Find(b.BuiltInModel) is { } m && LocalBrainLocations.IsInstalled(m) ? $"Built-in {m.Title.Split(" (")[0]} is installed." : null;
            case BrainProvider.Ollama:
                var model = b.Providers.FirstOrDefault(p => p.Provider == BrainProvider.Ollama)?.Model;
                return OllamaLocator.IsInstalled() && model is { Length: > 0 } ? $"Uses {model} from your Ollama." : null;
            default:
                return $"Uses {BrainCatalog.DisplayName(b.LocalProvider)} (Brains page).";
        }
    }

    /// <summary>A Gemma model Ollama already has: asks a running Ollama first (2 s), else reads its model folder.</summary>
    private static async Task<string?> FindOllamaGemmaAsync()
    {
        if (!OllamaLocator.IsInstalled()) return null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var listed = await Task.Run(() => BrainFactory.ListModelsAsync(BrainProvider.Ollama, BrainCatalog.DefaultBaseUrl(BrainProvider.Ollama), null, BrainHttp, cts.Token), cts.Token);
            if (OllamaLocator.PickGemma(listed) is { } running) return running;
        }
        catch (Exception ex) when (ex is BrainException or OperationCanceledException or HttpRequestException or IOException) { } // not running: look on disk
        return await Task.Run(() => OllamaLocator.PickGemma(OllamaLocator.ModelsOnDisk()));
    }

    private void UpdateSetupTotals()
    {
        var steps = SetupSteps.Where(s => s.State is SetupStepState.Waiting or SetupStepState.Failed or SetupStepState.Cancelled).ToList();
        var download = steps.Sum(s => s.DownloadBytes);
        SetupSizeText = _setupProbing ? "Checking what is already on this PC…"
            : steps.Count == 0 ? "Everything MoonLeap needs is on this PC."
            : download == 0 ? "Nothing to download."
            : $"Downloads about {SizeText(download)} in total. You can keep using your PC meanwhile.";

        // Each drive needs room for what goes on it, plus some headroom.
        var problems = new List<string>();
        var free = new List<string>();
        foreach (var drive in steps.Where(s => s.DiskBytes > 0).GroupBy(s => SafeRoot(s.DiskRoot)))
        {
            var need = drive.Sum(s => s.DiskBytes) + DiskHeadroomBytes;
            try
            {
                var info = new DriveInfo(drive.Key);
                free.Add($"{SizeText(info.AvailableFreeSpace)} free on {drive.Key.TrimEnd('\\')}");
                if (info.AvailableFreeSpace < need) problems.Add($"Needs {SizeText(need)} free on {drive.Key.TrimEnd('\\')}, but only {SizeText(info.AvailableFreeSpace)} is free. Free some space first.");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
        }
        SetupDiskOk = problems.Count == 0;
        SetupDiskText = problems.Count > 0 ? string.Join(" ", problems) : free.Count > 0 ? $"Needs about {SizeText(steps.Sum(s => s.DiskBytes))} of space · {string.Join(", ", free)}." : "";
    }

    private static string SafeRoot(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root ? root : "C:\\"; }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return "C:\\"; }
    }

    private static void Skip(SetupStep step, string why)
    {
        step.State = SetupStepState.Skipped;
        step.Detail = why;
        step.Size = "";
    }

    public static string SizeText(long bytes) =>
        bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : $"{Math.Max(1, Math.Round(bytes / 1e6)):0} MB";

    // ---- running it ----

    /// <summary>
    /// Installs every step that is not there yet, one after the other: the speech model, the Hey Moon listener, then the brain
    /// (Ollama's Gemma when there is one, else the built-in Gemma). Stops at the first failure or on Cancel.
    /// </summary>
    public async Task RunSetupAsync()
    {
        if (_setupRunning) return;
        if (IsInstalling || IsInstallingBrain || WakeModel.Busy)
        {
            ShowSetupMessage("Another download is running on the Speech or Brains page. Wait for it to finish or cancel it first.", error: true);
            return;
        }
        ShowSetupMessage("", error: false);
        await RefreshSetupPlanAsync(); // what is installed may have changed since the page opened
        if (!SetupDiskOk) { ShowSetupMessage(SetupDiskText, error: true); return; }

        _setupRunning = true;
        _setupCancelled = false;
        RaiseSetupButtons();
        var failed = false;
        try
        {
            foreach (var step in SetupSteps)
            {
                if (step.State is SetupStepState.Skipped or SetupStepState.Done) continue;
                if (_setupCancelled || failed) { step.State = SetupStepState.Cancelled; step.Status = "Not started."; continue; }
                step.State = SetupStepState.Running;
                step.Status = "Starting…";
                step.Indeterminate = true;
                var ok = step == _speechStep ? await RunSpeechStepAsync(step)
                    : step == _wakeStep ? await RunWakeStepAsync(step)
                    : await RunBrainStepAsync(step);
                step.Indeterminate = false;
                if (ok) { step.State = SetupStepState.Done; continue; }
                if (_setupCancelled) { step.State = SetupStepState.Cancelled; step.Status = "Cancelled. Nothing was kept."; }
                else { step.State = SetupStepState.Failed; failed = true; }
            }
            if (_setupAlsoHeyMoon && WakeModel.Installed && !_s.WakeWord.Enabled) WakeWordEnabled = true;

            if (_setupCancelled) ShowSetupMessage("Cancelled. Press Set up MoonLeap to carry on later; finished parts are kept.", error: false);
            else if (failed) ShowSetupMessage("Something did not install. The line above says why; press Set up MoonLeap to try again.", error: true);
            else ShowSetupMessage("All set. Hold Ctrl+Win and say “open Notepad”, or press Test it below.", error: false);
        }
        finally
        {
            _setupRunning = false;
            UpdateSetupTotals();
            RaiseSetupButtons();
            RaiseSetupChecklist();
        }
    }

    public void CancelSetup()
    {
        if (!_setupRunning) return;
        _setupCancelled = true;
        CancelInstall();
        CancelWakeInstall();
        CancelBuiltInBrainInstall();
    }

    private async Task<bool> RunSpeechStepAsync(SetupStep step)
    {
        if (Models.FirstOrDefault(m => m.Installed) is { } local)
        {
            Engine = SpeechEngine.Local; // a model is already here; only cloud speech without a key was in the way
            step.Status = $"Using {local.Name} on this PC.";
            return true;
        }
        var item = Models.FirstOrDefault(m => m.Info.Id == RecommendedSpeechModel.Id);
        if (item is null) { step.Status = "The speech model is missing from the list."; return false; }
        using (Mirror(item, step, () => (item.Message, item.Percent, item.Indeterminate)))
            await InstallModelAsync(item);
        if (item.Installed) { step.Status = "Installed."; return true; }
        step.Status = item.Message ?? "Could not install.";
        return false;
    }

    private async Task<bool> RunWakeStepAsync(SetupStep step)
    {
        var item = WakeModel;
        using (Mirror(item, step, () => (item.Message, item.Percent, item.Indeterminate)))
            await InstallWakeModelAsync();
        if (item.Installed) { step.Status = "Installed."; return true; }
        step.Status = item.Message ?? "Could not install.";
        return false;
    }

    private async Task<bool> RunBrainStepAsync(SetupStep step)
    {
        if (_ollamaPick is { } gemma)
        {
            LocalBrain.Provider = BrainProvider.Ollama; // saves; MoonLeap starts Ollama by itself when it needs it
            LocalBrain.Model = gemma;
            step.Status = $"Using {gemma} from Ollama.";
            return true;
        }
        var item = BuiltInBrainModels.FirstOrDefault(m => m.Info.Id == RecommendedBrainModel.Id);
        if (item is null) { step.Status = "The brain model is missing from the list."; return false; }
        using (Mirror(item, step, () => (item.Message, item.Percent, item.Indeterminate)))
            await InstallBuiltInBrainAsync(item);
        if (!LocalBrainLocations.IsInstalled(item.Info)) { step.Status = item.Message ?? "Could not install."; return false; }
        if (_s.Brains.LocalProvider != BrainProvider.BuiltIn || !item.Active) UseBuiltInBrain(item);
        step.Status = "Installed and in use.";
        return true;
    }

    /// <summary>Copies an installer card's progress onto the step while it runs.</summary>
    private static IDisposable Mirror(INotifyPropertyChanged item, SetupStep step, Func<(string? Message, double Percent, bool Indeterminate)> read)
    {
        void Copy(object? sender, PropertyChangedEventArgs e)
        {
            var (message, percent, indeterminate) = read();
            if (message is not null) step.Status = message;
            step.Percent = percent;
            step.Indeterminate = indeterminate;
        }
        item.PropertyChanged += Copy;
        return new Unsubscribe(() => item.PropertyChanged -= Copy);
    }

    private sealed class Unsubscribe(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    private void ShowSetupMessage(string text, bool error)
    {
        SetupMessageIsError = error;
        SetupMessage = text;
    }

    private void RaiseSetupButtons()
    {
        foreach (var n in new[] { nameof(SetupRunning), nameof(SetupIdle), nameof(SetupCanStart), nameof(SetupButtonText) }) Raise(n);
    }

    // ---- the checklist ----

    public IReadOnlyList<SetupCheck> SetupChecklist
    {
        get
        {
            var speech = Models.FirstOrDefault(m => m.Installed);
            var cloud = _s.Speech.Engine == SpeechEngine.Cloud;
            var speechCheck = cloud
                ? new SetupCheck("Speech", CloudKeyStore.Exists ? "Groq cloud speech, with your key" : "Cloud speech needs your Groq key (Speech page)", CloudKeyStore.Exists)
                : new SetupCheck("Speech", speech is not null ? $"{speech.Name}, on this PC" : "Not installed yet", speech is not null);

            var brainText = ConfiguredBrainText();
            var brainCheck = new SetupCheck("Brain", brainText ?? "Not set up yet", brainText is not null && _s.Brains.Enabled);

            var wake = WakeModel.Installed && _s.WakeWord.Enabled;
            var wakeCheck = new SetupCheck("Hey Moon", wake ? "On: say “Hey Moon”, then your command" : WakeModel.Installed ? "Off. Turn it on on the Speech page" : "Off", wake);

            return
            [
                speechCheck, brainCheck, wakeCheck,
                new("Talk", _s.General.Enabled ? "Hold, speak, let go" : "MoonLeap is paused (General page)", _s.General.Enabled, "Ctrl + Win"),
                new("Dictate", _s.Dictation.Enabled && _s.Dictation.HoldKey == DictationHoldKey.RightAlt ? "Hold, speak, and it types" : "Off (Dictation page)",
                    _s.Dictation.Enabled && _s.Dictation.HoldKey == DictationHoldKey.RightAlt, "Right Alt"),
                new("Stop a task", _s.Agent.Enabled ? "Press twice to stop an agent task" : "Agent tasks are off", _s.Agent.Enabled, "Esc  Esc"),
            ];
        }
    }

    private static readonly HashSet<string> SetupWatchedProperties =
    [
        "", nameof(NoModelInstalled), nameof(Engine), nameof(HasApiKey), nameof(WakeStatus), nameof(WakeWordEnabled), nameof(BuiltInBrainStatus),
        nameof(BrainsEnabled), nameof(BrainMode), nameof(Enabled), nameof(DictationEnabled), nameof(DictationHoldKey), nameof(IsInstallingBrain),
    ];

    /// <summary>Keeps the checklist and the plan in step with the Speech and Brains pages.</summary>
    private void WatchSetupState()
    {
        if (_setupWatching) return;
        _setupWatching = true;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null || !SetupWatchedProperties.Contains(e.PropertyName)) return;
            RaiseSetupChecklist();
            if (!_setupRunning && !_setupProbing && e.PropertyName is nameof(NoModelInstalled) or nameof(WakeStatus) or nameof(BuiltInBrainStatus) or nameof(Engine) or nameof(BrainsEnabled) or nameof(BrainMode))
            {
                PlanSpeech();
                PlanWake();
                if (ConfiguredBrainText() is { } ready) PlanBrain(ready);
                UpdateSetupTotals();
                RaiseSetupButtons();
            }
        };
        LocalBrain.PropertyChanged += (_, _) => RaiseSetupChecklist();
    }

    private void RaiseSetupChecklist()
    {
        Raise(nameof(SetupChecklist));
        Raise(nameof(IsSetupComplete));
    }

    // ---- self-test ----

    private bool _selfTesting;
    private string _micTestText = "", _brainTestText = "";
    private bool _micTestOk, _brainTestOk;

    public bool SelfTesting { get => _selfTesting; private set { if (SetField(ref _selfTesting, value)) Raise(nameof(CanSelfTest)); } }
    public bool CanSelfTest => !_selfTesting;
    public string MicTestText { get => _micTestText; private set { if (SetField(ref _micTestText, value)) Raise(nameof(HasSelfTestResult)); } }
    public bool MicTestOk { get => _micTestOk; private set => SetField(ref _micTestOk, value); }
    public string BrainTestText { get => _brainTestText; private set => SetField(ref _brainTestText, value); }
    public bool BrainTestOk { get => _brainTestOk; private set => SetField(ref _brainTestOk, value); }
    public bool HasSelfTestResult => _micTestText.Length > 0;

    /// <summary>Listens to the microphone for a few seconds and asks the brain for one word, side by side.</summary>
    public async Task RunSelfTestAsync()
    {
        if (_selfTesting) return;
        SelfTesting = true;
        try
        {
            MicTestOk = false; BrainTestOk = false;
            MicTestText = "Microphone: say something now…";
            BrainTestText = "Brain: asking for a one-word reply…";
            await Task.WhenAll(TestMicAsync(), TestBrainAsync());
        }
        finally { SelfTesting = false; }
    }

    private async Task TestMicAsync()
    {
        try
        {
            var (peak, rms) = await Task.Run(() => MeasureMicrophone(TimeSpan.FromSeconds(3)));
            var percent = (int)Math.Round(Math.Min(1, peak) * 100);
            MicTestOk = peak >= 0.05;
            MicTestText = peak < 0.01 ? "Microphone: silence. Check that the right microphone is the Windows default and not muted."
                : peak < 0.05 ? $"Microphone: very quiet (loudest {percent}%). Move closer, or turn on “Boost quiet audio” on the Speech page."
                : $"Microphone works: it heard you (loudest {percent}%, average {rms * 100:0}%).";
        }
        catch (Exception ex)
        {
            MicTestOk = false;
            MicTestText = "Microphone: could not open it (" + ex.Message.TrimEnd('.') + "). Check that one is connected and allowed in Windows privacy settings.";
        }
    }

    /// <summary>Records from the default microphone and returns the loudest sample and the average level (0..1). Nothing is kept.</summary>
    private static (double Peak, double Rms) MeasureMicrophone(TimeSpan length)
    {
        double peak = 0, sum = 0;
        long count = 0;
        var gate = new object();
        using var capture = new WaveInCapture();
        capture.SamplesAvailable += samples =>
        {
            lock (gate)
                foreach (var s in samples)
                {
                    var a = Math.Abs(s);
                    if (a > peak) peak = a;
                    sum += s * s;
                    count++;
                }
        };
        capture.Start();
        Thread.Sleep(length);
        capture.Stop();
        lock (gate) return (peak, count == 0 ? 0 : Math.Sqrt(sum / count));
    }

    private async Task TestBrainAsync()
    {
        if (!_s.Brains.Enabled) { BrainTestText = "Brain: switched off on the Brains page."; return; }
        var section = _s.Brains.Mode == BrainMode.CloudOnly ? CloudBrain : LocalBrain;
        await section.TestAsync();
        BrainTestOk = section.TestOk;
        BrainTestText = "Brain: " + (section.TestStatus ?? (section.TestOk ? "it answered." : "no answer."));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}
