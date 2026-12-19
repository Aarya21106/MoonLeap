using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Brain;

namespace MoonLeap.Settings.ViewModels;

/// <summary>
/// One card in Settings → Brains when the local program is Built-in: a model from <see cref="LocalBrainCatalog"/>, whether it is
/// installed and the one in use, and the state of a running install. Buttons: Install (or Cancel while busy), then Use and Remove.
/// </summary>
public sealed class BrainModelItem(LocalBrainModel info) : INotifyPropertyChanged
{
    private bool _installed, _active, _busy, _indeterminate, _isError;
    private double _percent;
    private string? _message;

    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalBrainModel Info { get; } = info;
    public string Title => Info.Title;
    /// <summary>The title without its bracketed note: "Gemma 4 E2B".</summary>
    public string Name => Info.Title.Split(" (")[0];
    /// <summary>The bracketed note, "Recommended" or "Smartest"; empty when there is none.</summary>
    public string Tag => Info.Title.Contains(" (") && Info.Title.Split(" (")[1].TrimEnd(')') is { Length: > 0 } t ? char.ToUpperInvariant(t[0]) + t[1..] : "";
    public string Summary => Info.Summary;
    public string Benefits => Info.Benefits;
    public string DownloadText => $"{Info.Bytes / 1e9:0.0} GB";
    public string RamText => $"{Info.RamMb / 1024.0:0} GB";
    /// <summary>The optional image reader row under the card; null for a model without one.</summary>
    public BrainVisionItem? Vision { get; } = info.Vision is { } v ? new BrainVisionItem(info, v) : null;
    public bool HasVision => Vision is not null;

    public bool Installed { get => _installed; private set { if (Set(ref _installed, value)) RaiseState(); } }
    /// <summary>The model the built-in brain runs (Brains.BuiltInModel), whether or not it is installed yet.</summary>
    public bool Active { get => _active; private set { if (Set(ref _active, value)) RaiseState(); } }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RaiseState(); } }
    public bool Indeterminate { get => _indeterminate; private set => Set(ref _indeterminate, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }

    public string StateLabel => Installed && Active ? "In use" : Installed ? "Installed" : "Not installed";
    public bool InUse => Installed && Active;
    public string? Message => _message;
    public bool HasMessage => _message is not null;

    public bool ShowInstall => !Installed && !Busy;
    public bool ShowCancel => Busy;
    public bool ShowUse => Installed && !Active && !Busy;
    public bool ShowRemove => Installed && !Busy;

    public void SetState(bool installed, bool active)
    {
        Installed = installed;
        Active = active;
        Vision?.Refresh(installed);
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
        foreach (var name in (string[])[nameof(StateLabel), nameof(InUse), nameof(Message), nameof(HasMessage), nameof(ShowInstall), nameof(ShowCancel), nameof(ShowUse), nameof(ShowRemove)])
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
