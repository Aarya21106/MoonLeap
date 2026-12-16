using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Models;

namespace MoonLeap.Settings.ViewModels;

/// <summary>One row of the model list in Settings → Speech: a catalog model, whether it is installed, and the state of a running install.</summary>
public sealed class ModelItem(ModelInfo info) : INotifyPropertyChanged
{
    private bool _installed;
    private bool _busy;
    private bool _indeterminate;
    private double _percent;
    private string? _message;
    private bool _isError;
    private string? _location;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ModelInfo Info { get; } = info;
    public string Title => Info.Title;
    /// <summary>The title without its bracketed note: "Parakeet Unified 0.6B".</summary>
    public string Name => Info.Title.Split(" (")[0];
    /// <summary>The bracketed note of the title: "English", "25 languages".</summary>
    public string Tag => Info.Title.Contains(" (") ? Info.Title.Split(" (")[1].TrimEnd(')') is { Length: > 0 } t ? char.ToUpperInvariant(t[0]) + t[1..] : "" : "";
    public string Summary => Info.Summary;
    public string DownloadText => $"{Info.DownloadBytes >> 20} MB";
    public string DiskText => $"{Info.DiskMb} MB";
    public string RamText => $"{Info.RamMb} MB";
    public string Facts => $"{Info.DownloadBytes >> 20} MB download · {Info.DiskMb} MB on disk · about {Info.RamMb} MB of memory while loaded";

    public bool Installed { get => _installed; private set { if (Set(ref _installed, value)) RaiseState(); } }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RaiseState(); } }
    public bool Indeterminate { get => _indeterminate; private set => Set(ref _indeterminate, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }

    public string ActionLabel => Busy ? "Cancel" : Installed ? "Uninstall" : "Install";

    /// <summary>Folder of an installed model, shown so it is clear where the files are.</summary>
    public string? Location { get => _location; private set => Set(ref _location, value); }

    public string Status => _message ?? (Installed ? "Installed" : "Not installed");

    /// <summary>"Installed" or "Not installed", for the pill on the model's card.</summary>
    public string StateLabel => Installed ? "Installed" : "Not installed";
    /// <summary>Progress, a result or an error from the last install; null when there is nothing to say.</summary>
    public string? Message => _message;
    public bool HasMessage => _message is not null;
    /// <summary>True when the card's button is the main thing to do (Install), false for Uninstall and Cancel.</summary>
    public bool IsPrimaryAction => !Installed && !Busy;
    public bool IsSecondaryAction => !IsPrimaryAction;

    public void SetInstalled(bool installed, string? location)
    {
        Installed = installed;
        Location = installed ? location : null;
    }

    public void ShowProgress(string message, double percent, bool indeterminate)
    {
        _isError = false; Raise(nameof(IsError));
        _message = message;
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
        foreach (var name in (string[])[nameof(Status), nameof(StateLabel), nameof(Message), nameof(HasMessage), nameof(ActionLabel), nameof(IsPrimaryAction), nameof(IsSecondaryAction)]) Raise(name);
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
