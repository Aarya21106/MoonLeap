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
