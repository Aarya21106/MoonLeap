using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Brain;

namespace MoonLeap.Settings.ViewModels;

/// <summary>
/// The "Vision add-on" row under a built-in brain card: the model's image reader (mmproj, about 1 GB), installed only when the user
/// presses Install. Needs the model itself installed first.
/// </summary>
public sealed class BrainVisionItem(LocalBrainModel model, LocalBrainVision vision) : INotifyPropertyChanged
{
    private bool _installed, _modelInstalled, _busy, _indeterminate, _isError;
    private double _percent;
    private string? _message;

    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalBrainModel Model { get; } = model;
    public string SizeText => $"{Math.Round(vision.Bytes / 1e6):0} MB";
    public string Description => "Lets the built-in brain see screenshots for questions like “what are the blue ones”.";

    public bool Installed { get => _installed; private set { if (Set(ref _installed, value)) RaiseState(); } }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RaiseState(); } }
    public bool Indeterminate { get => _indeterminate; private set => Set(ref _indeterminate, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }
    public string? Message => _message;
    public bool HasMessage => _message is not null;

    public string StateLabel => Installed ? "Installed" : _modelInstalled ? "Not installed" : "Install the model first";
    public bool ShowInstall => !Installed && !Busy;
    public bool CanInstall => _modelInstalled;
    public bool ShowCancel => Busy;
    public bool ShowRemove => Installed && !Busy;

    /// <summary>Re-reads the disk after the model was installed or removed.</summary>
    public void Refresh(bool modelInstalled)
    {
        _modelInstalled = modelInstalled;
        Installed = modelInstalled && LocalBrainLocations.IsVisionInstalled(Model);
        RaiseState();
    }

    public void ShowProgress(string message, double percent, bool indeterminate)
    {
        _message = message;
        IsError = false;
        Percent = percent;
        Indeterminate = indeterminate;
        Busy = true;
        RaiseState();
    }

    public void ShowIdle(string? message = null, bool isError = false)
    {
        _message = message;
        IsError = isError;
        Busy = false;
        Indeterminate = false;
        Percent = 0;
        RaiseState();
    }

    private void RaiseState()
    {
        foreach (var name in (string[])[nameof(StateLabel), nameof(Message), nameof(HasMessage), nameof(ShowInstall), nameof(CanInstall), nameof(ShowCancel), nameof(ShowRemove)])
            Raise(name);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
