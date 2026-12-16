using System.ComponentModel;
using System.Diagnostics;

namespace MoonLeap.Platform.Windows.Apps;

public enum ElevatedOutcome { Closed, StillOpen, NotFound, Declined, Failed }

/// <summary>
/// MoonLeap normally runs without admin rights. When one request needs them (closing an elevated app), the user is asked first;
/// on yes MoonLeap starts a copy of itself through UAC that does only that one close and exits.
/// </summary>
public static class ElevatedHelper
{
    public const string CloseWindowFlag = "--elevated-close-window";
    public const string CloseAppFlag = "--elevated-close-app";
    public const string ForceKillFlag = "--elevated-force-kill";
    private const int ErrorCancelled = 1223; // the user declined the UAC prompt

    /// <summary>Runs the elevated copy's work if the command line asks for it. Returns the exit code, or null when this is a normal start.</summary>
    public static async Task<int?> RunIfHelperAsync(string[] args)
    {
        int i = Array.IndexOf(args, CloseWindowFlag);
        if (i >= 0 && i + 1 < args.Length)
        {
            var r = await SettingsLauncher.CloseWindowsTitledAsync(args[i + 1]);
            return r.Found == 0 ? 2 : r.Denied ? 3 : r.Remaining > 0 ? 1 : 0;
        }
        i = Array.IndexOf(args, CloseAppFlag);
        if (i >= 0 && i + 2 < args.Length)
        {
            var r = await WindowCloser.CloseAsync(args[i + 1], TimeSpan.FromSeconds(2.5), args[i + 2]);
            return r.NotFound ? 2 : r.AccessDenied ? 3 : r.WindowsLeft > 0 ? 1 : 0;
        }
        i = Array.IndexOf(args, ForceKillFlag);
        if (i >= 0 && i + 1 < args.Length)
        {
            var k = WindowCloser.ForceKill(args[i + 1]);
            return !k.Supported || k.Ended + k.Survivors == 0 ? 2 : k.Survivors > 0 ? 1 : 0;
        }
        return null;
    }

    /// <summary>Starts the elevated copy (the user sees the Windows prompt) and waits for it. Call from a background thread.</summary>
    public static ElevatedOutcome Run(params string[] helperArgs)
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var args = helperArgs.Select(Quote);
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) // started as "dotnet MoonLeap.TrayHost.dll"
                args = args.Prepend(Quote(Environment.GetCommandLineArgs()[0]));
            var psi = new ProcessStartInfo(exe, string.Join(' ', args))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            if (p is null) return ElevatedOutcome.Failed;
            p.WaitForExit(30_000);
            if (!p.HasExited) return ElevatedOutcome.Failed;
            return p.ExitCode switch { 0 => ElevatedOutcome.Closed, 1 => ElevatedOutcome.StillOpen, 2 => ElevatedOutcome.NotFound, _ => ElevatedOutcome.Failed };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled) { return ElevatedOutcome.Declined; }
        catch (Exception) { return ElevatedOutcome.Failed; }
    }

    private static string Quote(string a) => "\"" + a.Replace("\"", "\\\"") + "\"";
}
