using System.Diagnostics;
using Microsoft.Win32;
using MoonLeap.Core.Rules;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Opens a web address in a chosen browser (a new tab of its window), or in the default browser when that one is not installed.</summary>
public static class BrowserLauncher
{
    /// <summary>The browser's exe, from the App Paths registry key, then the usual install folders. Null when not installed.</summary>
    public static string? Find(RuleBrowser browser)
    {
        var (exe, folders) = browser switch
        {
            RuleBrowser.Chrome => ("chrome.exe", new[] { @"Google\Chrome\Application" }),
            RuleBrowser.Edge => ("msedge.exe", new[] { @"Microsoft\Edge\Application" }),
            RuleBrowser.Brave => ("brave.exe", new[] { @"BraveSoftware\Brave-Browser\Application" }),
            RuleBrowser.Firefox => ("firefox.exe", new[] { "Mozilla Firefox" }),
            _ => ("", Array.Empty<string>()),
        };
        if (exe.Length == 0) return null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (key?.GetValue(null) is string path && File.Exists(path.Trim('"'))) return path.Trim('"');
            }
            catch (System.Security.SecurityException) { }
        }
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
            foreach (var folder in folders)
            {
                var candidate = Path.Combine(Environment.GetFolderPath(root), folder, exe);
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }

    /// <summary>What <see cref="Open"/> would do, without doing it: "brave.exe (path)" or "the default browser".</summary>
    public static string Describe(RuleBrowser browser) => Find(browser) is { } exe ? exe : "the default browser";

    /// <summary>Opens the address. Only http and https are ever opened; the address is one argument, never a switch.</summary>
    public static void Open(string url, RuleBrowser browser)
    {
        var safe = RuleSafety.SafeUrl(url) ?? throw new ArgumentException("Only http and https addresses are opened.", nameof(url));
        if (Find(browser) is { } exe)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (browser == RuleBrowser.Firefox) psi.ArgumentList.Add("-new-tab");
            psi.ArgumentList.Add(safe);
            Process.Start(psi)?.Dispose();
            return;
        }
        Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true })?.Dispose();
    }
}
