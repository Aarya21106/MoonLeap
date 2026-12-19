using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Core.Speech;
using MoonLeap.Settings.Models;

namespace MoonLeap.Settings.ViewModels;

public sealed record Choice(string Label, object Value);

public sealed record NavPage(string Glyph, string Title);

/// <summary>
/// Everything the settings window binds to. Each property reads and writes the shared <see cref="MoonLeapSettings"/>;
/// a change is saved to settings.json after a short pause, and the running MoonLeap picks it up from the file.
/// </summary>
public sealed partial class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    public static readonly IReadOnlyList<NavPage> Pages =
    [
        new("\uE7C1", "Get started"),
        new("", "General"),
        new("", "Notch"),
        new("\uE708", "Companion"),
        new("\uE765", "Dictation"),
        new("\uEA80", "Brains"),
        new("", "Speech"),
        new("", "Commands"),
        new("\uE8D0", "Rules"),
        new("\uE787", "Calendar & email"),
        new("\uE8F1", "Guide"),
        new("", "Privacy & data"),
        new("", "About"),
    ];

    public static readonly IReadOnlyList<Choice> ThemeChoices = [new("Match Windows", ThemeChoice.System), new("Light", ThemeChoice.Light), new("Dark", ThemeChoice.Dark)];
    public static readonly IReadOnlyList<Choice> IdleChoices = [new("Small pill", IdleStyle.Pill), new("Hidden", IdleStyle.Hidden)];
    public static readonly IReadOnlyList<Choice> SizeChoices = [new("Compact", NotchSize.Compact), new("Comfortable", NotchSize.Comfortable)];
    public static readonly IReadOnlyList<Choice> DisplayChoices = [new("Primary display", NotchDisplay.Primary), new("Display with the mouse", NotchDisplay.CursorDisplay)];
    public static readonly IReadOnlyList<Choice> CompanionSizeChoices = [new("Small", CompanionSize.Small), new("Medium", CompanionSize.Medium), new("Large", CompanionSize.Large)];
    public static readonly IReadOnlyList<Choice> CompanionPlacementChoices = [new("Beside the mouse pointer", CompanionPlacement.FollowCursor), new("Bottom-right corner", CompanionPlacement.Corner)];
    public static readonly IReadOnlyList<Choice> DictationHoldKeyChoices = [new("Right Alt", DictationHoldKey.RightAlt), new("Off (only “type …”)", DictationHoldKey.Off)];
    public static readonly IReadOnlyList<Choice> DictationStyleChoices = [new("Default — capitals and punctuation", DictationStyle.Default), new("Chill — lowercase, little punctuation", DictationStyle.Chill)];
    public static readonly IReadOnlyList<Choice> DictationAppStyleChoices = [new("Default", DictationStyle.Default), new("Chill", DictationStyle.Chill)];
    /// <summary>Quick-add buttons under "Style per app": common chat apps, added with the Chill style.</summary>
    public static readonly IReadOnlyList<string> DictationAppSuggestions = ["whatsapp", "slack", "discord", "telegram", "outlook"];
    public static readonly IReadOnlyList<Choice> EngineChoices = [new("Local", SpeechEngine.Local), new("Cloud", SpeechEngine.Cloud)];
    public static readonly IReadOnlyList<Choice> CloudModelChoices = [new("Whisper large v3 turbo (fast)", CloudModels.Turbo), new("Whisper large v3 (most accurate)", CloudModels.Large)];
    public static readonly IReadOnlyList<Choice> WhisperLanguageChoices = [new("English (Tamil words in English letters)", "en"), new("Detect (Tamil in Tamil script)", "auto")];
    /// <summary>Shown above the model list: which model to pick for Indian English and Tamil-English, from our measurements.</summary>
    public const string SpeechModelRecommendation =
        "For Indian English and Tamil-English: Parakeet Unified is still the best everyday choice (about 0.3 s per command, and fewer errors than Whisper in our tests). " +
        "Whisper turbo understands more accents and languages but takes about 3 s per command on a laptop CPU; try it if Parakeet mishears you, or use Cloud (Groq Whisper) for speed.";
    public static readonly IReadOnlyList<Choice> WhatsAppModeChoices = [new("Automatic", WhatsAppMode.Auto), new("Desktop app", WhatsAppMode.App), new("WhatsApp Web (Chrome)", WhatsAppMode.Web)];
    public static readonly IReadOnlyList<Choice> DebugAudioChoices = [new("Off", DebugAudioMode.Off), new("Keep the last recording", DebugAudioMode.Last), new("Keep every recording", DebugAudioMode.All)];

    private readonly SettingsStore _store;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private MoonLeapSettings _s;
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private int _pageIndex;
    private string _saveStatus = "All changes are saved automatically.";
    private CancellationTokenSource? _installCts;
    private ModelItem? _installing;

    public SettingsViewModel()
    {
        _store = SettingsStore.OpenAndWatch();
        _s = SettingsStore.LoadFromDisk();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) => SaveNow();
        _store.Changed += loaded => _dispatcher.BeginInvoke(() => ReloadFrom(loaded));
        foreach (var info in ModelCatalog.All) Models.Add(new ModelItem(info));
        RefreshModels();
        _ = Task.Run(() => ModelInstaller.CleanLeftovers(ModelLocations.UserRoot));
        RebuildDictationRows();
        RebuildBrainRows();
        Guide = new GuideViewModel(IsEnabled);
        PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(OpenApps) or nameof(CloseApps) or nameof(ForceClose) or nameof(WindowControl) or nameof(VirtualDesktops) or nameof(ChromeSearch) or nameof(WhatsApp) or nameof(SystemSettings) or nameof(Files))
                Guide.Refresh(); // the "Off" tags follow the switches
        };
    }

    public GuideViewModel Guide { get; }

    private bool IsEnabled(CommandFeature feature) => feature switch
    {
        CommandFeature.OpenApps => _s.Commands.OpenApps,
        CommandFeature.CloseApps => _s.Commands.CloseApps,
        CommandFeature.ForceClose => _s.Commands.ForceClose,
        CommandFeature.WindowControl => _s.Commands.WindowControl,
        CommandFeature.VirtualDesktops => _s.Commands.VirtualDesktops,
        CommandFeature.ChromeSearch => _s.Commands.ChromeSearch,
        CommandFeature.WhatsApp => _s.Commands.WhatsApp,
        CommandFeature.SystemSettings => _s.Commands.SystemSettings,
        CommandFeature.Files => _s.Commands.Files,
        _ => true,
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    // ---- navigation and status ----

    public int PageIndex { get => _pageIndex; set { if (_pageIndex != value) { _pageIndex = value; Raise(); } } }
    public string SaveStatus { get => _saveStatus; private set { _saveStatus = value; Raise(); } }

    // ---- General ----

    public bool Enabled { get => _s.General.Enabled; set => Set(_s.General.Enabled, value, v => _s.General.Enabled = v); }
    public int ReleaseTailMs { get => _s.General.ReleaseTailMs; set => Set(_s.General.ReleaseTailMs, value, v => _s.General.ReleaseTailMs = v); }
    public ThemeChoice Theme { get => _s.General.Theme; set { if (Set(_s.General.Theme, value, v => _s.General.Theme = v)) ThemeChanged?.Invoke(value); } }

    // ---- Notch ----

    public bool NotchEnabled { get => _s.Notch.Enabled; set => Set(_s.Notch.Enabled, value, v => _s.Notch.Enabled = v); }
    public IdleStyle NotchIdle { get => _s.Notch.Idle; set { if (Set(_s.Notch.Idle, value, v => _s.Notch.Idle = v)) Raise(nameof(IdlePillVisible)); } }
    public bool ShowTranscript { get => _s.Notch.ShowTranscript; set => Set(_s.Notch.ShowTranscript, value, v => _s.Notch.ShowTranscript = v); }
    public bool ShowActions { get => _s.Notch.ShowActions; set => Set(_s.Notch.ShowActions, value, v => _s.Notch.ShowActions = v); }
    public bool ShowMicLevel { get => _s.Notch.ShowMicLevel; set => Set(_s.Notch.ShowMicLevel, value, v => _s.Notch.ShowMicLevel = v); }
    public double ResultSeconds { get => _s.Notch.ResultSeconds; set => Set(_s.Notch.ResultSeconds, value, v => _s.Notch.ResultSeconds = v); }
    public bool Animations { get => _s.Notch.Animations; set => Set(_s.Notch.Animations, value, v => _s.Notch.Animations = v); }
    public NotchSize NotchSize { get => _s.Notch.Size; set { if (Set(_s.Notch.Size, value, v => _s.Notch.Size = v)) Raise(nameof(PreviewScale)); } }
    public NotchDisplay NotchDisplay { get => _s.Notch.Display; set => Set(_s.Notch.Display, value, v => _s.Notch.Display = v); }
    public bool IdlePillVisible => _s.Notch.Idle == IdleStyle.Pill;
    public double PreviewScale => _s.Notch.Size == NotchSize.Compact ? 0.85 : 1.0;

    // ---- Companion ----

    public bool CompanionEnabled { get => _s.Companion.Enabled; set => Set(_s.Companion.Enabled, value, v => _s.Companion.Enabled = v); }
    public CompanionSize CompanionSize { get => _s.Companion.Size; set => Set(_s.Companion.Size, value, v => _s.Companion.Size = v); }
    public CompanionPlacement CompanionPlacement { get => _s.Companion.Placement; set => Set(_s.Companion.Placement, value, v => _s.Companion.Placement = v); }
    public bool CompanionMotion { get => _s.Companion.Motion; set => Set(_s.Companion.Motion, value, v => _s.Companion.Motion = v); }

    // ---- Dictation ----

    public bool DictationEnabled { get => _s.Dictation.Enabled; set => Set(_s.Dictation.Enabled, value, v => _s.Dictation.Enabled = v); }
    public DictationHoldKey DictationHoldKey { get => _s.Dictation.HoldKey; set => Set(_s.Dictation.HoldKey, value, v => _s.Dictation.HoldKey = v); }
    public DictationStyle DictationStyle { get => _s.Dictation.Style; set => Set(_s.Dictation.Style, value, v => _s.Dictation.Style = v); }
    public bool DictationRemoveFillers { get => _s.Dictation.RemoveFillers; set => Set(_s.Dictation.RemoveFillers, value, v => _s.Dictation.RemoveFillers = v); }
    public bool DictationSpokenPunctuation { get => _s.Dictation.SpokenPunctuation; set => Set(_s.Dictation.SpokenPunctuation, value, v => _s.Dictation.SpokenPunctuation = v); }

    // The lists edit _s.Dictation in place; blank rows are kept while editing and dropped by MoonLeapSettings.Normalize on load.
    public ObservableCollection<DictationAppStyleRow> DictationAppStyles { get; } = [];
    public ObservableCollection<DictationSnippetRow> DictationSnippets { get; } = [];
    public ObservableCollection<DictationWordRow> DictationWords { get; } = [];

    public void AddDictationApp(string app = "", DictationStyle style = DictationStyle.Default)
    {
        var model = new DictationAppStyle { App = app, Style = style };
        _s.Dictation.AppStyles.Add(model);
        DictationAppStyles.Add(new DictationAppStyleRow(model, QueueSave));
        QueueSave();
    }

    /// <summary>Quick add from the suggestions: an app that is already listed is left as it is.</summary>
    public void SuggestDictationApp(string app)
    {
        if (_s.Dictation.AppStyles.Any(a => string.Equals(a.App.Trim(), app, StringComparison.OrdinalIgnoreCase))) return;
        AddDictationApp(app, DictationStyle.Chill);
    }

    public void AddDictationSnippet()
    {
        var model = new DictationSnippet();
        _s.Dictation.Snippets.Add(model);
        DictationSnippets.Add(new DictationSnippetRow(model, QueueSave));
        QueueSave();
    }

    public void AddDictationWord()
    {
        var model = new DictationWord();
        _s.Dictation.Words.Add(model);
        DictationWords.Add(new DictationWordRow(model, QueueSave));
        QueueSave();
    }

    public void RemoveDictationRow(DictationRow row)
    {
        var removed = row switch
        {
            DictationAppStyleRow a => DictationAppStyles.Remove(a) & _s.Dictation.AppStyles.Remove(a.Model),
            DictationSnippetRow x => DictationSnippets.Remove(x) & _s.Dictation.Snippets.Remove(x.Model),
            DictationWordRow w => DictationWords.Remove(w) & _s.Dictation.Words.Remove(w.Model),
            BrainPrivacyAppRow p => RemoveBrainPrivacyApp(p),
            _ => false,
        };
        if (removed) QueueSave();
    }

    /// <summary>Builds the list rows again after the whole settings object was replaced (load, reload, reset).</summary>
    private void RebuildDictationRows()
    {
        DictationAppStyles.Clear();
        foreach (var a in _s.Dictation.AppStyles) DictationAppStyles.Add(new DictationAppStyleRow(a, QueueSave));
        DictationSnippets.Clear();
        foreach (var x in _s.Dictation.Snippets) DictationSnippets.Add(new DictationSnippetRow(x, QueueSave));
        DictationWords.Clear();
        foreach (var w in _s.Dictation.Words) DictationWords.Add(new DictationWordRow(w, QueueSave));
    }

    // ---- Speech ----

    public ObservableCollection<Choice> SpeechModels { get; } = [];
    public ObservableCollection<ModelItem> Models { get; } = [];
    // The combo box briefly reports null while its list is rebuilt after an install or uninstall; that must not reach settings.json.
    public string? SpeechModel { get => _s.Speech.Model; set { if (value is not null) Set(_s.Speech.Model, value, v => _s.Speech.Model = v); } }
    public bool NoModelInstalled => IsLocalEngine && !Models.Any(m => m.Installed) && SpeechModels.Count <= 1;

    public SpeechEngine Engine
    {
        get => _s.Speech.Engine;
        set
        {
            if (!Set(_s.Speech.Engine, value, v => _s.Speech.Engine = v)) return;
            foreach (var n in new[] { nameof(IsLocalEngine), nameof(IsCloudEngine), nameof(NoModelInstalled), nameof(SpeechSubtitle), nameof(PrivacySubtitle),
                nameof(PrivacyTitle), nameof(PrivacyDescription), nameof(NoCloudTitle), nameof(NoCloudDescription) }) Raise(n);
        }
    }
    public bool IsLocalEngine => _s.Speech.Engine == SpeechEngine.Local;
    public bool IsCloudEngine => _s.Speech.Engine == SpeechEngine.Cloud;
    public string? CloudModel { get => _s.Speech.CloudModel; set { if (value is not null) Set(_s.Speech.CloudModel, value, v => _s.Speech.CloudModel = v); } }
    public string SpeechSubtitle => IsCloudEngine ? "Turns your voice into text with Groq's hosted Whisper, using your own free API key." : "Turns your voice into text, entirely on this PC.";

    // Cloud key. The key itself never enters settings.json; it is encrypted for this Windows account (see CloudKeyStore).
    private string? _keyMessage;
    private bool _keyOk;
    private bool _checkingKey;
    public bool HasApiKey => CloudKeyStore.Exists;
    public bool KeyOk => _keyOk || (HasApiKey && _keyMessage is null);
    public string KeyStatus => _checkingKey ? "Checking…" : _keyMessage ?? (HasApiKey ? "Key saved" : "No key yet");

    public async Task SaveApiKeyAsync(string key)
    {
        key = key.Trim();
        if (key.Length == 0) return;
        CloudKeyStore.Save(key);
        _keyOk = false; _keyMessage = null; _checkingKey = true; RaiseKeyState();
        var problem = await GroqApi.CheckKeyAsync(key);
        _checkingKey = false;
        _keyOk = problem is null;
        _keyMessage = problem is null ? "Key saved and working" : problem;
        RaiseKeyState();
    }

    public void RemoveApiKey()
    {
        CloudKeyStore.Delete();
        _keyOk = false; _keyMessage = null; _checkingKey = false;
        RaiseKeyState();
    }

    private void RaiseKeyState() { Raise(nameof(HasApiKey)); Raise(nameof(KeyOk)); Raise(nameof(KeyStatus)); }

    public string PrivacySubtitle => IsCloudEngine ? "Your voice goes to Groq only while Cloud speech is on." : "Your voice stays on this PC.";
    public string PrivacyTitle => IsCloudEngine ? "Recognised by Groq" : "Recognised on this PC";
    public string PrivacyDescription => IsCloudEngine ? "Each recording is sent to Groq to be turned into text." : "Speech never leaves your computer.";
    public string NoCloudTitle => IsCloudEngine ? "Your own key" : "No cloud calls";
    public string NoCloudDescription => IsCloudEngine ? "Encrypted for your Windows account. Switch to Local to keep audio on this PC." : "Audio is never uploaded.";
    public string ModelsFolder => ModelLocations.UserRoot;
    public bool IsInstalling => _installing is not null;
    public bool LivePreview { get => _s.Speech.LivePreview; set => Set(_s.Speech.LivePreview, value, v => _s.Speech.LivePreview = v); }
    public bool NameHotwords { get => _s.Speech.NameHotwords; set => Set(_s.Speech.NameHotwords, value, v => _s.Speech.NameHotwords = v); }
    public string WhisperLanguage { get => _s.Speech.WhisperLanguage; set { if (value is not null) Set(_s.Speech.WhisperLanguage, value, v => _s.Speech.WhisperLanguage = v); } }
    public bool RepairTranscripts { get => _s.Speech.RepairTranscripts; set => Set(_s.Speech.RepairTranscripts, value, v => _s.Speech.RepairTranscripts = v); }
    public bool BoostQuietAudio { get => _s.Speech.BoostQuietAudio; set => Set(_s.Speech.BoostQuietAudio, value, v => _s.Speech.BoostQuietAudio = v); }
    public int UnloadAfterMinutes { get => _s.Speech.UnloadAfterMinutes; set => Set(_s.Speech.UnloadAfterMinutes, value, v => _s.Speech.UnloadAfterMinutes = v); }

    // ---- Commands ----

    public bool OpenApps { get => _s.Commands.OpenApps; set => Set(_s.Commands.OpenApps, value, v => _s.Commands.OpenApps = v); }
    public bool CloseApps { get => _s.Commands.CloseApps; set => Set(_s.Commands.CloseApps, value, v => _s.Commands.CloseApps = v); }
    public bool ForceClose { get => _s.Commands.ForceClose; set => Set(_s.Commands.ForceClose, value, v => _s.Commands.ForceClose = v); }
    public bool WindowControl { get => _s.Commands.WindowControl; set => Set(_s.Commands.WindowControl, value, v => _s.Commands.WindowControl = v); }
    public bool VirtualDesktops { get => _s.Commands.VirtualDesktops; set => Set(_s.Commands.VirtualDesktops, value, v => _s.Commands.VirtualDesktops = v); }
    public bool ChromeSearch { get => _s.Commands.ChromeSearch; set => Set(_s.Commands.ChromeSearch, value, v => _s.Commands.ChromeSearch = v); }
    public bool WhatsApp { get => _s.Commands.WhatsApp; set => Set(_s.Commands.WhatsApp, value, v => _s.Commands.WhatsApp = v); }
    public WhatsAppMode WhatsAppMode { get => _s.Commands.WhatsAppMode; set => Set(_s.Commands.WhatsAppMode, value, v => _s.Commands.WhatsAppMode = v); }
    public bool TypeInWhatsAppChat { get => _s.Commands.TypeInWhatsAppChat; set => Set(_s.Commands.TypeInWhatsAppChat, value, v => _s.Commands.TypeInWhatsAppChat = v); }
    public bool SystemSettings { get => _s.Commands.SystemSettings; set => Set(_s.Commands.SystemSettings, value, v => _s.Commands.SystemSettings = v); }
    public bool Files { get => _s.Commands.Files; set => Set(_s.Commands.Files, value, v => _s.Commands.Files = v); }
    public bool VoiceAnswers { get => _s.Commands.VoiceAnswers; set => Set(_s.Commands.VoiceAnswers, value, v => _s.Commands.VoiceAnswers = v); }
    public int AnswerTimeoutSeconds { get => _s.Commands.AnswerTimeoutSeconds; set => Set(_s.Commands.AnswerTimeoutSeconds, value, v => _s.Commands.AnswerTimeoutSeconds = v); }
    public bool LearnNicknames { get => _s.Commands.LearnNicknames; set => Set(_s.Commands.LearnNicknames, value, v => _s.Commands.LearnNicknames = v); }
    public bool PreferFrequentApps { get => _s.Commands.PreferFrequentApps; set => Set(_s.Commands.PreferFrequentApps, value, v => _s.Commands.PreferFrequentApps = v); }

    // ---- Privacy & data ----

    public DebugAudioMode DebugAudio { get => _s.Privacy.DebugAudio; set => Set(_s.Privacy.DebugAudio, value, v => _s.Privacy.DebugAudio = v); }
    public bool RememberUsage { get => _s.Privacy.RememberUsage; set => Set(_s.Privacy.RememberUsage, value, v => _s.Privacy.RememberUsage = v); }

    public static string SettingsFile => SettingsStore.FilePath;
    public static string RoamingFolder { get; } = Path.GetDirectoryName(SettingsStore.FilePath)!;
    public static string LocalFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap");
    public static string ContactsFile { get; } = Path.Combine(RoamingFolder, "contacts.json");
    public static string Version { get; } = typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    /// <summary>Raised when the theme choice changes, so the window can restyle itself.</summary>
    public event Action<ThemeChoice>? ThemeChanged;

    public ThemeChoice CurrentTheme => _s.General.Theme;

    // ---- actions ----

    public void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
    }

    public void EditContacts()
    {
        Directory.CreateDirectory(RoamingFolder);
        if (!File.Exists(ContactsFile)) File.WriteAllText(ContactsFile, "{\n  \"Mom\": \"+919812345678\"\n}\n");
        Process.Start(new ProcessStartInfo(ContactsFile) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Imports a .vcf export into contacts.json and returns a one-line result for the UI.</summary>
    public string ImportContacts(string vcfPath)
    {
        var (added, skipped) = MoonLeap.Platform.Windows.Apps.ContactStore.ImportVcf(vcfPath);
        return $"Imported {added} contacts ({skipped} skipped: already saved or no usable number).";
    }

    public void ResetToDefaults()
    {
        _s = new MoonLeapSettings();
        RebuildDictationRows();
        RebuildBrainRows();
        Raise(string.Empty); // every property changed
        ThemeChanged?.Invoke(_s.General.Theme);
        QueueSave();
    }

    // ---- plumbing ----

    // ---- speech models ----

    /// <summary>Re-reads which models are on disk and rebuilds the list the "Speech model" box offers.</summary>
    private void RefreshModels()
    {
        var installed = ModelLocations.Installed(AppContext.BaseDirectory).ToDictionary(x => x.Id, x => x.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var item in Models) item.SetInstalled(installed.TryGetValue(item.Info.Id, out var path), path);

        SpeechModels.Clear();
        SpeechModels.Add(new Choice("Automatic (best installed)", "auto"));
        foreach (var id in installed.Keys) SpeechModels.Add(new Choice(id, id));
        Raise(nameof(SpeechModel)); // put the selection back after the list was rebuilt
        Raise(nameof(NoModelInstalled));
    }

    /// <summary>Downloads and installs a model. Errors are shown on the model's row; cancelling leaves nothing behind.</summary>
    public async Task InstallModelAsync(ModelItem item)
    {
        if (_installing is not null) return;
        _installing = item;
        Raise(nameof(IsInstalling));
        _installCts = new CancellationTokenSource();
        item.ShowProgress("Starting…", 0, indeterminate: true);
        var progress = new Progress<InstallProgress>(p =>
        {
            if (p.Phase == InstallPhase.Downloading)
            {
                var percent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
                item.ShowProgress($"Downloading… {p.BytesDone >> 20} of {Math.Max(p.BytesTotal, 1) >> 20} MB", percent, indeterminate: p.BytesTotal <= 0);
            }
            else item.ShowProgress("Unpacking…", 100, indeterminate: true);
        });
        try
        {
            await ModelInstaller.InstallAsync(item.Info, progress, _installCts.Token);
            item.ShowIdle("Installed. MoonLeap uses it from the next time it loads a model.");
        }
        catch (OperationCanceledException) { item.ShowIdle("Cancelled."); }
        catch (ModelInstallException ex) { item.ShowIdle(ex.Message, isError: true); }
        catch (Exception ex) { item.ShowIdle("Could not install: " + ex.Message, isError: true); }
        finally
        {
            _installCts.Dispose();
            _installCts = null;
            _installing = null;
            Raise(nameof(IsInstalling));
            RefreshModels();
        }
    }

    public void CancelInstall() => _installCts?.Cancel();

    /// <summary>Removes a model from disk. Returns an error message for the user, or null when it worked.</summary>
    public string? UninstallModel(ModelItem item)
    {
        try
        {
            ModelInstaller.Uninstall(item.Info.Id);
            // Do not leave settings pointing at a model that is gone; MoonLeap would fall back to Automatic anyway.
            if (string.Equals(_s.Speech.Model, item.Info.Id, StringComparison.OrdinalIgnoreCase)) SpeechModel = "auto";
            item.ShowIdle();
            RefreshModels();
            return null;
        }
        catch (ModelInstallException ex)
        {
            item.ShowIdle(ex.Message, isError: true);
            return ex.Message;
        }
    }

    public void OpenModelsFolder() => OpenFolder(ModelLocations.UserRoot);

    private bool Set<T>(T current, T value, Action<T> apply, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return false;
        apply(value);
        Raise(name);
        QueueSave();
        return true;
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void QueueSave()
    {
        SaveStatus = "Saving…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            SettingsStore.Save(_s);
            _lastSaveUtc = DateTime.UtcNow;
            SaveStatus = "All changes are saved automatically.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveStatus = $"Could not save: {ex.Message}";
        }
    }

    // The running MoonLeap (tray: Pause) or a text editor changed the file. Ignore the echo of our own save.
    private void ReloadFrom(MoonLeapSettings loaded)
    {
        if (_saveTimer.IsEnabled || (DateTime.UtcNow - _lastSaveUtc).TotalMilliseconds < 1000) return;
        if (loaded.ToJson() == _s.ToJson()) return;
        var themeChanged = loaded.General.Theme != _s.General.Theme;
        _s = loaded;
        RebuildDictationRows();
        RebuildBrainRows();
        Raise(string.Empty);
        if (themeChanged) ThemeChanged?.Invoke(_s.General.Theme);
    }

    public void Dispose()
    {
        _installCts?.Cancel();
        _brainInstallCts?.Cancel();
        CancelBrainTests();
        if (_saveTimer.IsEnabled) SaveNow(); // do not lose the last change when the window closes
        _store.Dispose();
    }
}
