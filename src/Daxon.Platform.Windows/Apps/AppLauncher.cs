using System.Diagnostics;
using Daxon.Core.Apps;
using Windows.Win32.UI.Shell;

namespace Daxon.Platform.Windows.Apps;

public static class AppLauncher
{
    public static void Launch(AppEntry app)
    {
        // Classic apps may report a plain executable path.
        if (Path.IsPathRooted(app.Id) && File.Exists(app.Id))
        {
            Process.Start(new ProcessStartInfo(app.Id) { UseShellExecute = true })?.Dispose();
            return;
        }
        // Store apps (ids like "Package_hash!App") start through the activation manager, the API Windows itself uses for them.
        if (app.Id.Contains('!') && TryActivate(app.Id)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.Id}") { UseShellExecute = true })?.Dispose();
    }

    private static unsafe bool TryActivate(string appUserModelId)
    {
        try
        {
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            fixed (char* id = appUserModelId)
                manager.ActivateApplication(id, default, ACTIVATEOPTIONS.AO_NONE, out _);
            return true;
        }
        catch (Exception) { return false; } // not activatable this way: the shell route below still works
    }
}
