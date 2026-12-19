using MoonLeap.Core.Models;
using MoonLeap.Settings.Models;

namespace MoonLeap.Settings.ViewModels;

// "Hey Moon" on the Speech page: the switch, the small listener model (installed like a speech model, or by turning the switch on),
// how strict it is, and how long a pause ends the command.
public sealed partial class SettingsViewModel
{
    private CancellationTokenSource? _wakeInstallCts;

    /// <summary>The wake word model's card: installed or not, and the progress of an install.</summary>
    public ModelItem WakeModel { get; } = CreateWakeModelItem();

    private static ModelItem CreateWakeModelItem()
    {
        var item = new ModelItem(WakeWordModel.Info);
        var dir = WakeWordModel.Find(AppContext.BaseDirectory);
        item.SetInstalled(dir is not null, dir);
        return item;
    }

    /// <summary>Turning it on installs the listener model first if it is missing (about 17 MB).</summary>
    public bool WakeWordEnabled
    {
        get => _s.WakeWord.Enabled;
        set
        {
            if (!Set(_s.WakeWord.Enabled, value, v => _s.WakeWord.Enabled = v)) return;
            Raise(nameof(WakeStatus));
            if (value && !WakeModel.Installed && !WakeModel.Busy) _ = InstallWakeModelAsync();
        }
    }

    /// <summary>0.1 wakes easily (and sometimes by mistake) to 0.9 strict (you may need to repeat it).</summary>
    public double WakeSensitivity
    {
        get => _s.WakeWord.Sensitivity;
        set => Set(_s.WakeWord.Sensitivity, Math.Round(Math.Clamp(value, 0.1, 0.9), 2), v => _s.WakeWord.Sensitivity = v);
    }

    public double WakeEndSilenceSeconds
    {
        get => _s.WakeWord.EndSilenceSeconds;
        set => Set(_s.WakeWord.EndSilenceSeconds, Math.Round(Math.Clamp(value, 0.5, 3.0), 1), v => _s.WakeWord.EndSilenceSeconds = v);
    }

    /// <summary>Conversation: seconds of quiet before Moon goes back to sleep (0 = one command per "Hey Moon").</summary>
    public double WakeStayAwakeSeconds
    {
        get => _s.WakeWord.StayAwakeSeconds;
        set
        {
            var v = (int)Math.Round(value);
            v = v <= 0 ? 0 : Math.Clamp(v, 5, 120);
            Set(_s.WakeWord.StayAwakeSeconds, v, x => _s.WakeWord.StayAwakeSeconds = x);
        }
    }

    /// <summary>Conversation: read replies aloud with the Windows voice.</summary>
    public bool WakeSpokenReplies
    {
        get => _s.WakeWord.SpokenReplies;
        set => Set(_s.WakeWord.SpokenReplies, value, v => _s.WakeWord.SpokenReplies = v);
    }

    public string WakeStatus => WakeModel.Busy ? WakeModel.Status
        : !WakeModel.Installed ? (WakeModel.HasMessage ? WakeModel.Status : "Needs a 17 MB download")
        : _s.WakeWord.Enabled ? (_s.General.Enabled ? "Listening for “Hey Moon”" : "Off while MoonLeap is paused") : "Installed";

    public bool WakeStatusOk => WakeModel.Installed && _s.WakeWord.Enabled && _s.General.Enabled;

    /// <summary>Downloads and installs the listener model; errors and progress show on the card.</summary>
    public async Task InstallWakeModelAsync()
    {
        if (_wakeInstallCts is not null) return;
        var item = WakeModel;
        _wakeInstallCts = new CancellationTokenSource();
        item.ShowProgress("Starting…", 0, indeterminate: true);
        RaiseWake();
        var progress = new Progress<InstallProgress>(p =>
        {
            if (p.Phase == InstallPhase.Downloading)
            {
                var percent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
                item.ShowProgress($"Downloading… {p.BytesDone >> 20} of {Math.Max(p.BytesTotal, 1) >> 20} MB", percent, indeterminate: p.BytesTotal <= 0);
            }
            else item.ShowProgress("Unpacking…", 100, indeterminate: true);
            RaiseWake();
        });
        try
        {
            await ModelInstaller.InstallAsync(item.Info, progress, _wakeInstallCts.Token, WakeWordModel.FindModelRoot);
            item.ShowIdle(); // a running MoonLeap with Hey Moon on looks for the model every few seconds and starts by itself
            var dir = WakeWordModel.Find(AppContext.BaseDirectory);
            item.SetInstalled(dir is not null, dir);
        }
        catch (OperationCanceledException) { item.ShowIdle("Cancelled."); }
        catch (ModelInstallException ex) { item.ShowIdle(ex.Message, isError: true); }
        catch (Exception ex) { item.ShowIdle("Could not install: " + ex.Message, isError: true); }
        finally
        {
            _wakeInstallCts.Dispose();
            _wakeInstallCts = null;
            RaiseWake();
        }
    }

    public void CancelWakeInstall() => _wakeInstallCts?.Cancel();

    /// <summary>Removes the listener model and turns Hey Moon off. Returns an error for the user, or null.</summary>
    public string? UninstallWakeModel()
    {
        try
        {
            ModelInstaller.Uninstall(WakeWordModel.Id);
            WakeWordEnabled = false;
            WakeModel.ShowIdle();
            WakeModel.SetInstalled(false, null);
            RaiseWake();
            return null;
        }
        catch (ModelInstallException ex)
        {
            WakeModel.ShowIdle(ex.Message, isError: true);
            RaiseWake();
            return ex.Message;
        }
    }

    private void RaiseWake()
    {
        Raise(nameof(WakeStatus));
        Raise(nameof(WakeStatusOk));
    }
}
