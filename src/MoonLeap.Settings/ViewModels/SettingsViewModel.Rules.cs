namespace MoonLeap.Settings.ViewModels;

// Settings > Rules: the snap switch lives in settings.json; the rules themselves in rules.json (RulesViewModel).
public sealed partial class SettingsViewModel
{
    public RulesViewModel RulesPage { get; } = new();

    public bool SnapToTrigger { get => _s.Rules.SnapToTrigger; set => Set(_s.Rules.SnapToTrigger, value, v => _s.Rules.SnapToTrigger = v); }
}
