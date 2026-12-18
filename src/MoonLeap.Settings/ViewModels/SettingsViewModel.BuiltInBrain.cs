using System.Collections.ObjectModel;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;
using MoonLeap.Settings.Models;

namespace MoonLeap.Settings.ViewModels;

// The built-in brain on the Brains page: model cards with Install, Use and Remove, like the speech models on the Speech page.
public sealed partial class SettingsViewModel
{
    private CancellationTokenSource? _brainInstallCts;
    private BrainModelItem? _brainInstalling;

    public ObservableCollection<BrainModelItem> BuiltInBrainModels { get; } = [];
    public bool IsInstallingBrain => _brainInstalling is not null;

    /// <summary>The card subtitle: which model the built-in brain runs, or what to do first.</summary>
    public string BuiltInBrainStatus =>
        LocalBrainCatalog.Find(_s.Brains.BuiltInModel) is { } m && BuiltInBrainModels.FirstOrDefault(x => x.Info.Id == m.Id) is { Installed: true }
            ? $"Runs {m.Title.Split(" (")[0]} on this PC. It starts when needed and stops after {_s.Brains.BuiltInIdleMinutes} idle minutes."
            : "Install a model below. MoonLeap downloads everything it needs; nothing else to set up.";

    private void FillBuiltInBrains()
    {
        if (BuiltInBrainModels.Count == 0)
        {
            foreach (var m in LocalBrainCatalog.All) BuiltInBrainModels.Add(new BrainModelItem(m));
            _ = Task.Run(BrainInstaller.CleanLeftovers);
        }
        RefreshBuiltInBrains();
    }

    /// <summary>Re-reads which models are installed and which one is in use.</summary>
    private void RefreshBuiltInBrains()
    {
        var runtime = LocalBrainLocations.IsRuntimeInstalled();
        foreach (var item in BuiltInBrainModels)
            item.SetState(runtime && LocalBrainLocations.IsModelInstalled(item.Info), string.Equals(item.Info.Id, _s.Brains.BuiltInModel, StringComparison.OrdinalIgnoreCase));
        Raise(nameof(BuiltInBrainStatus));
    }

    /// <summary>Downloads the engine (first time) and the model. Errors show on the card; Cancel leaves nothing behind.</summary>
    public async Task InstallBuiltInBrainAsync(BrainModelItem item)
    {
        if (_brainInstalling is not null) return;
        _brainInstalling = item;
        Raise(nameof(IsInstallingBrain));
        var cts = _brainInstallCts = new CancellationTokenSource();
        item.ShowProgress("Starting…", 0, indeterminate: true);
        var runtimeMb = Math.Round(LocalBrainCatalog.Runtime.Bytes / 1e6); // 31 MB, as browsers count
        var progress = new Progress<InstallProgress>(p =>
        {
            var percent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
            switch (p.Phase)
            {
                case InstallPhase.RuntimeDownloading:
                    item.ShowProgress($"Setting up the brain engine ({runtimeMb} MB)… {p.BytesDone / 1e6:0} of {runtimeMb} MB", percent, indeterminate: false);
                    break;
                case InstallPhase.RuntimeExtracting:
                    item.ShowProgress($"Setting up the brain engine ({runtimeMb} MB)…", 100, indeterminate: true);
                    break;
                case InstallPhase.Verifying:
                    item.ShowProgress($"Checking the part downloaded before… {percent:0}%", percent, indeterminate: false);
                    break;
                default:
                    item.ShowProgress($"Downloading {item.Name}… {p.BytesDone / 1e9:0.00} of {p.BytesTotal / 1e9:0.00} GB", percent, indeterminate: false);
                    break;
            }
        });
        try
        {
            await BrainInstaller.InstallAsync(item.Info, progress, cts.Token);
            // The first model installed becomes the one in use, so the built-in brain works without another click.
            var current = LocalBrainCatalog.Find(_s.Brains.BuiltInModel);
            if (current is null || !LocalBrainLocations.IsInstalled(current)) UseBuiltInBrain(item);
            item.ShowIdle(item.Active ? "Installed and in use." : "Installed. Press Use to switch to it.");
        }
        catch (OperationCanceledException) { item.ShowIdle("Cancelled. Nothing was kept."); }
        catch (ModelInstallException ex) { item.ShowIdle(ex.Message, isError: true); }
        catch (Exception ex) { item.ShowIdle("Could not install: " + ex.Message, isError: true); }
        finally
        {
            cts.Dispose();
            _brainInstallCts = null;
            _brainInstalling = null;
            Raise(nameof(IsInstallingBrain));
            RefreshBuiltInBrains();
        }
    }

    public void CancelBuiltInBrainInstall() => _brainInstallCts?.Cancel();

    /// <summary>Makes this model the built-in brain's and the built-in brain the local one.</summary>
    public void UseBuiltInBrain(BrainModelItem item)
    {
        _s.Brains.BuiltInModel = item.Info.Id;
        if (_s.Brains.LocalProvider != BrainProvider.BuiltIn) LocalBrain.Provider = BrainProvider.BuiltIn; // saves and resets the section
        else LocalBrain.Reset(); // the last test result was for the other model
        QueueSave();
        RefreshBuiltInBrains();
    }

    /// <summary>Removes a model from disk. Returns an error for the user, or null when it worked.</summary>
    public string? RemoveBuiltInBrain(BrainModelItem item)
    {
        try
        {
            BrainInstaller.UninstallModel(item.Info.Id);
            item.ShowIdle();
            // Do not leave the built-in brain on a model that is gone: switch to another installed one if there is one.
            if (item.Active && BuiltInBrainModels.FirstOrDefault(x => x != item && LocalBrainLocations.IsInstalled(x.Info)) is { } other)
            {
                _s.Brains.BuiltInModel = other.Info.Id;
                QueueSave();
            }
            LocalBrain.Reset();
            RefreshBuiltInBrains();
            return null;
        }
        catch (ModelInstallException ex)
        {
            item.ShowIdle(ex.Message, isError: true);
            return ex.Message;
        }
    }
}
