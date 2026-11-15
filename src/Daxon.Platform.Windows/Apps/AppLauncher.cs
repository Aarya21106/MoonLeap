using System.Diagnostics;
using Daxon.Core.Apps;

namespace Daxon.Platform.Windows.Apps;

public static class AppLauncher
{
    public static void Launch(AppEntry app)
    {
        // Classic apps may report a plain executable path; everything else opens through the Apps folder.
        if (Path.IsPathRooted(app.Id) && File.Exists(app.Id))
            Process.Start(new ProcessStartInfo(app.Id) { UseShellExecute = true });
        else
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.Id}") { UseShellExecute = true });
    }
}
