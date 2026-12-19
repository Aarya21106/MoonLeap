using System.IO;
using MoonLeap.Core.Brain;
using MoonLeap.Settings.Models;

namespace MoonLeap.Settings.ViewModels;

// "Speak answers out loud" on the General page, and the built-in brain's vision add-on on the Brains page (downloaded only on Install).
public sealed partial class SettingsViewModel
{
    public bool SpeakAnswers { get => _s.General.SpeakAnswers; set => Set(_s.General.SpeakAnswers, value, v => _s.General.SpeakAnswers = v); }

    private CancellationTokenSource? _visionCts;
    public bool IsInstallingVision => _visionCts is not null;

    /// <summary>Downloads the add-on into the installed model's folder. Progress and errors show on the row; Cancel keeps nothing.</summary>
    public async Task InstallVisionAsync(BrainVisionItem item)
    {
        if (_visionCts is not null || !LocalBrainLocations.IsInstalled(item.Model)) return;
        var cts = _visionCts = new CancellationTokenSource();
        item.ShowProgress("Starting…", 0, indeterminate: true);
        var progress = new Progress<InstallProgress>(p =>
        {
            var percent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
            item.ShowProgress(p.Phase == InstallPhase.Verifying ? $"Checking the part downloaded before… {percent:0}%"
                : $"Downloading the vision add-on… {p.BytesDone / 1e6:0} of {Math.Max(p.BytesTotal, 1) / 1e6:0} MB", percent, indeterminate: p.BytesTotal <= 0);
        });
        try
        {
            await BrainInstaller.InstallVisionAsync(item.Model, progress, cts.Token);
            item.ShowIdle("Installed. The built-in brain can now look at screenshots.");
        }
        catch (OperationCanceledException) { item.ShowIdle("Cancelled."); }
        catch (ModelInstallException ex) { item.ShowIdle(ex.Message, isError: true); }
        catch (Exception ex) { item.ShowIdle("Could not install: " + ex.Message, isError: true); }
        finally
        {
            cts.Dispose();
            _visionCts = null;
            item.Refresh(LocalBrainLocations.IsInstalled(item.Model));
        }
    }

    public void CancelVisionInstall() => _visionCts?.Cancel();

    /// <summary>Deletes the add-on file; the model stays. Returns an error for the user, or null.</summary>
    public string? RemoveVision(BrainVisionItem item)
    {
        try
        {
            if (LocalBrainLocations.VisionFile(item.Model) is { } path && File.Exists(path)) File.Delete(path);
            item.ShowIdle();
            item.Refresh(LocalBrainLocations.IsInstalled(item.Model));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var message = "Could not remove it while the brain is running. Quit MoonLeap and try again.";
            item.ShowIdle(message, isError: true);
            return message;
        }
    }
}
