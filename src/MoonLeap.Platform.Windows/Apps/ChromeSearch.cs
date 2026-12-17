using System.Diagnostics;
using Microsoft.Win32;

namespace MoonLeap.Platform.Windows.Apps;

public static class ChromeSearch
{
    private const string AppPathKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";

    /// <summary>Opens the query in Chrome specifically (a new tab in the running window, or a new window).</summary>
    public static void Search(string query)
    {
        var chrome = FindChrome() ?? throw new FileNotFoundException("Google Chrome was not found.");
        var url = "https://www.google.com/search?q=" + Uri.EscapeDataString(query);
        var psi = new ProcessStartInfo(chrome) { UseShellExecute = false };
        psi.ArgumentList.Add(url);
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Opens an https address in Chrome, or in the default browser when Chrome is not installed.</summary>
    public static void OpenUrl(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Only https addresses are opened.", nameof(url));
        if (FindChrome() is { } chrome)
        {
            var psi = new ProcessStartInfo(chrome) { UseShellExecute = false };
            psi.ArgumentList.Add(url);
            Process.Start(psi)?.Dispose();
        }
        else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    public static string? FindChrome()
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(AppPathKey);
            if (key?.GetValue(null) is string path && File.Exists(path)) return path;
        }
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
        {
            var candidate = Path.Combine(Environment.GetFolderPath(root), "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
