namespace MoonLeap.Settings.ViewModels;

/// <summary>
/// One program in the Brains privacy list. The settings keep a plain list of names, so every edit asks the window
/// to write the whole list again (see <see cref="SettingsViewModel"/>), then save after a short pause.
/// </summary>
public sealed class BrainPrivacyAppRow(string app, Action changed) : DictationRow(changed)
{
    private string _app = app;
    public string App { get => _app; set => Update(_app, value ?? "", v => _app = v); }
}
