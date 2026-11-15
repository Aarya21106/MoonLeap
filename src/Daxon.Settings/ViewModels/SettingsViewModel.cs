using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Daxon.Core.Nlu;
using Daxon.Core.Settings;
using Daxon.Platform.Windows.Settings;

namespace Daxon.Settings.ViewModels;

public sealed record Choice(string Label, object Value);

public sealed record NavPage(string Glyph, string Title);

/// <summary>
/// Everything the settings window binds to. Each property reads and writes the shared <see cref="DaxonSettings"/>;
/// a change is saved to settings.json after a short pause, and the running Daxon picks it up from the file.
/// </summary>
public sealed class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    public static readonly IReadOnlyList<NavPage> Pages =
    [
        new("", "General"),
        new("", "Notch"),
        new("", "Speech"),
        new("", "Commands"),
        new("\uE8F1", "Command guide"),
        new("", "Privacy & data"),
        new("", "About"),
    ];

    public static readonly IReadOnlyList<Choice> ThemeChoices = [new("Match Windows", ThemeChoice.System), new("Light", ThemeChoice.Light), new("Dark", ThemeChoice.Dark)];
    public static readonly IReadOnlyList<Choice> IdleChoices = [new("Small pill", IdleStyle.Pill), new("Hidden", IdleStyle.Hidden)];
    public static readonly IReadOnlyList<Choice> SizeChoices = [new("Compact", NotchSize.Compact), new("Comfortable", NotchSize.Comfortable)];
    public static readonly IReadOnlyList<Choice> DisplayChoices = [new("Primary display", NotchDisplay.Primary), new("Display with the mouse", NotchDisplay.CursorDisplay)];
    public static readonly IReadOnlyList<Choice> DebugAudioChoices = [new("Off", DebugAudioMode.Off), new("Keep the last recording", DebugAudioMode.Last), new("Keep every recording", DebugAudioMode.All)];

    private readonly SettingsStore _store;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private DaxonSettings _s;
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private int _pageIndex;
    private string _saveStatus = "All changes are saved automatically.";

    public SettingsViewModel()
    {
        _store = SettingsStore.OpenAndWatch();
        _s = SettingsStore.LoadFromDisk();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) => SaveNow();
        _store.Changed += loaded => _dispatcher.BeginInvoke(() => ReloadFrom(loaded));
        SpeechModels = DiscoverModels();
        Guide = new GuideViewModel(IsEnabled);
        PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(OpenApps) or nameof(CloseApps) or nameof(ForceClose) or nameof(ChromeSearch) or nameof(WhatsApp) or nameof(SystemSettings))
                Guide.Refresh(); // the "Off" tags follow the switches
        };
    }

    public GuideViewModel Guide { get; }

    private bool IsEnabled(CommandFeature feature) => feature switch
    {
        CommandFeature.OpenApps => _s.Commands.OpenApps,
        CommandFeature.CloseApps => _s.Commands.CloseApps,
        CommandFeature.ForceClose => _s.Commands.ForceClose,
        CommandFeature.ChromeSearch => _s.Commands.ChromeSearch,
        CommandFeature.WhatsApp => _s.Commands.WhatsApp,
        CommandFeature.SystemSettings => _s.Commands.SystemSettings,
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

    // ---- Speech ----

    public IReadOnlyList<Choice> SpeechModels { get; }
    public string SpeechModel { get => _s.Speech.Model; set => Set(_s.Speech.Model, value, v => _s.Speech.Model = v); }
    public bool LivePreview { get => _s.Speech.LivePreview; set => Set(_s.Speech.LivePreview, value, v => _s.Speech.LivePreview = v); }
    public bool NameHotwords { get => _s.Speech.NameHotwords; set => Set(_s.Speech.NameHotwords, value, v => _s.Speech.NameHotwords = v); }
    public bool BoostQuietAudio { get => _s.Speech.BoostQuietAudio; set => Set(_s.Speech.BoostQuietAudio, value, v => _s.Speech.BoostQuietAudio = v); }
    public int UnloadAfterMinutes { get => _s.Speech.UnloadAfterMinutes; set => Set(_s.Speech.UnloadAfterMinutes, value, v => _s.Speech.UnloadAfterMinutes = v); }

    // ---- Commands ----

    public bool OpenApps { get => _s.Commands.OpenApps; set => Set(_s.Commands.OpenApps, value, v => _s.Commands.OpenApps = v); }
    public bool CloseApps { get => _s.Commands.CloseApps; set => Set(_s.Commands.CloseApps, value, v => _s.Commands.CloseApps = v); }
    public bool ForceClose { get => _s.Commands.ForceClose; set => Set(_s.Commands.ForceClose, value, v => _s.Commands.ForceClose = v); }
    public bool ChromeSearch { get => _s.Commands.ChromeSearch; set => Set(_s.Commands.ChromeSearch, value, v => _s.Commands.ChromeSearch = v); }
    public bool WhatsApp { get => _s.Commands.WhatsApp; set => Set(_s.Commands.WhatsApp, value, v => _s.Commands.WhatsApp = v); }
    public bool SystemSettings { get => _s.Commands.SystemSettings; set => Set(_s.Commands.SystemSettings, value, v => _s.Commands.SystemSettings = v); }
    public bool VoiceAnswers { get => _s.Commands.VoiceAnswers; set => Set(_s.Commands.VoiceAnswers, value, v => _s.Commands.VoiceAnswers = v); }
    public int AnswerTimeoutSeconds { get => _s.Commands.AnswerTimeoutSeconds; set => Set(_s.Commands.AnswerTimeoutSeconds, value, v => _s.Commands.AnswerTimeoutSeconds = v); }
    public bool LearnNicknames { get => _s.Commands.LearnNicknames; set => Set(_s.Commands.LearnNicknames, value, v => _s.Commands.LearnNicknames = v); }
    public bool PreferFrequentApps { get => _s.Commands.PreferFrequentApps; set => Set(_s.Commands.PreferFrequentApps, value, v => _s.Commands.PreferFrequentApps = v); }

    // ---- Privacy & data ----

    public DebugAudioMode DebugAudio { get => _s.Privacy.DebugAudio; set => Set(_s.Privacy.DebugAudio, value, v => _s.Privacy.DebugAudio = v); }
    public bool RememberUsage { get => _s.Privacy.RememberUsage; set => Set(_s.Privacy.RememberUsage, value, v => _s.Privacy.RememberUsage = v); }

    public static string SettingsFile => SettingsStore.FilePath;
    public static string RoamingFolder { get; } = Path.GetDirectoryName(SettingsStore.FilePath)!;
    public static string LocalFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daxon");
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
        var (added, skipped) = Daxon.Platform.Windows.Apps.ContactStore.ImportVcf(vcfPath);
        return $"Imported {added} contacts ({skipped} skipped: already saved or no usable number).";
    }

    public void ResetToDefaults()
    {
        _s = new DaxonSettings();
        Raise(string.Empty); // every property changed
        ThemeChanged?.Invoke(_s.General.Theme);
        QueueSave();
    }

    // ---- plumbing ----

    private static IReadOnlyList<Choice> DiscoverModels()
    {
        var list = new List<Choice> { new("Automatic (best installed)", "auto") };
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var models = Path.Combine(dir.FullName, "models");
            if (!Directory.Exists(models)) continue;
            foreach (var model in Directory.EnumerateDirectories(models).Where(d => File.Exists(Path.Combine(d, "encoder.int8.onnx"))).Select(Path.GetFileName).Where(n => n is not null).Order())
                list.Add(new Choice(model!, model!));
            break;
        }
        return list;
    }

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

    // The running Daxon (tray: Pause) or a text editor changed the file. Ignore the echo of our own save.
    private void ReloadFrom(DaxonSettings loaded)
    {
        if (_saveTimer.IsEnabled || (DateTime.UtcNow - _lastSaveUtc).TotalMilliseconds < 1000) return;
        if (loaded.ToJson() == _s.ToJson()) return;
        var themeChanged = loaded.General.Theme != _s.General.Theme;
        _s = loaded;
        Raise(string.Empty);
        if (themeChanged) ThemeChanged?.Invoke(_s.General.Theme);
    }

    public void Dispose()
    {
        if (_saveTimer.IsEnabled) SaveNow(); // do not lose the last change when the window closes
        _store.Dispose();
    }
}
