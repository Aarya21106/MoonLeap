using System.Diagnostics;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>Starts the separate settings window (MoonLeap.Settings.exe). It is its own process so the always-on host stays tiny.</summary>
public static class SettingsApp
{
    public const string ExeName = "MoonLeap.Settings.exe";

    /// <summary>Next to the host when installed; when running from source, the newest build under src/MoonLeap.Settings.</summary>
    public static string? FindExe()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, ExeName);
        if (File.Exists(beside)) return beside;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "src", "MoonLeap.Settings", "bin");
            if (!Directory.Exists(project)) continue;
            return Directory.EnumerateFiles(project, ExeName, SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        return null;
    }

    /// <summary>Opens the settings window, or brings it forward if it is already open. Returns an error message, or null.</summary>
    public static string? Open(string? page = null)
    {
        var exe = FindExe();
        if (exe is null) return $"{ExeName} was not found next to MoonLeap. Build src/MoonLeap.Settings first.";
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            if (Environment.ProcessPath is { } host) { info.ArgumentList.Add("--host"); info.ArgumentList.Add(host); }
            if (page is not null) { info.ArgumentList.Add("--page"); info.ArgumentList.Add(page); }
            Process.Start(info)?.Dispose();
            return null;
        }
        catch (Exception ex) { return $"Could not open settings: {ex.Message}"; }
    }
}
