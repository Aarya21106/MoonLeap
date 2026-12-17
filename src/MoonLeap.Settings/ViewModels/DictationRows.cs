using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Settings;

namespace MoonLeap.Settings.ViewModels;

/// <summary>
/// One editable line in a Dictation list. It edits the settings object in place and calls <c>changed</c>
/// so the window saves settings.json after a short pause, like every other setting.
/// </summary>
public abstract class DictationRow(Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Update<T>(T current, T value, Action<T> apply, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        apply(value);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        changed();
    }
}

public sealed class DictationAppStyleRow(DictationAppStyle model, Action changed) : DictationRow(changed)
{
    public DictationAppStyle Model { get; } = model;
    public string App { get => Model.App; set => Update(Model.App, value ?? "", v => Model.App = v); }
    public DictationStyle Style { get => Model.Style; set => Update(Model.Style, value, v => Model.Style = v); }
}

public sealed class DictationSnippetRow(DictationSnippet model, Action changed) : DictationRow(changed)
{
    public DictationSnippet Model { get; } = model;
    public string Trigger { get => Model.Trigger; set => Update(Model.Trigger, value ?? "", v => Model.Trigger = v); }
    public string Text { get => Model.Text; set => Update(Model.Text, value ?? "", v => Model.Text = v); }
}

public sealed class DictationWordRow(DictationWord model, Action changed) : DictationRow(changed)
{
    public DictationWord Model { get; } = model;
    public string Heard { get => Model.Heard; set => Update(Model.Heard, value ?? "", v => Model.Heard = v); }
    public string Write { get => Model.Write; set => Update(Model.Write, value ?? "", v => Model.Write = v); }
}
