using System.Diagnostics;
using MoonLeap.Core.Apps;
using Windows.Win32.UI.Shell;

namespace MoonLeap.Platform.Windows.Apps;

public static class AppLauncher
{
    /// <summary>
    /// Starts the app. Returns the id of the process Windows started for it, or 0 when Windows does not say (the Apps folder route).
    /// <see cref="AppTracker"/> follows that process, which is what tells the app's own processes from anything else that opens at the same time.
    /// </summary>
    public static uint Launch(AppEntry app)
    {
        // Classic apps may report a plain executable path.
        if (Path.IsPathRooted(app.Id) && File.Exists(app.Id)) return Start(new ProcessStartInfo(app.Id) { UseShellExecute = true });
        // Store apps (ids like "Package_hash!App") start through the activation manager, the API Windows itself uses for them.
        if (app.Id.Contains('!') && TryActivate(app.Id, out var activated)) return activated;
        Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.Id}") { UseShellExecute = true });
        return 0; // the process that started is Explorer's helper, not the app
    }

    private static uint Start(ProcessStartInfo info)
    {
        using var process = Process.Start(info);
        try { return process is null ? 0u : (uint)process.Id; }
        catch (InvalidOperationException) { return 0; }
    }

    /// <summary>
    /// Starts the app with a path as its argument, in that folder. A classic app gets it on its command line; a Store app gets it as the activation arguments.
    /// False when the only way to start the app is the Apps folder, which cannot carry an argument.
    /// </summary>
    public static bool LaunchWith(AppEntry app, string path, string workingDirectory, out string? error)
    {
        error = null;
        var argument = Files.FileCommands.Quote(path);
        if (ExecutableOf(app) is { } exe)
        {
            Process.Start(new ProcessStartInfo(exe) { Arguments = argument, WorkingDirectory = workingDirectory, UseShellExecute = true })?.Dispose();
            return true;
        }
        if (!app.Id.Contains('!')) return false;
        try { return Activate(app.Id, argument, out _); }
        catch (Exception e) { error = e.Message; return false; }
    }

    /// <summary>The program file the app's id points at: a path, or "{known folder id}\sub\app.exe" expanded the way Get-StartApps writes classic apps. Null for Store apps and name-only ids.</summary>
    internal static unsafe string? DirectExecutable(AppEntry app)
    {
        if (Path.IsPathRooted(app.Id) && File.Exists(app.Id)) return app.Id;
        if (app.Id is ['{', ..] && app.Id.IndexOf("}\\", StringComparison.Ordinal) is var close and 37 && Guid.TryParse(app.Id.AsSpan(1, 36), out var folder))
        {
            nint root;
            if (Files.ShellInterop.SHGetKnownFolderPath(&folder, 0, 0, &root) < 0) return null;
            var full = Path.Combine(Files.ShellInterop.TakeString(root) ?? "", app.Id[(close + 2)..]);
            if (File.Exists(full) && full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return full;
        }
        return null;
    }

    /// <summary>The program file behind an app: its id when that points at one, else the program of a process MoonLeap has seen for it.</summary>
    private static string? ExecutableOf(AppEntry app)
    {
        if (DirectExecutable(app) is { } direct) return direct;
        // Registered by name only (VS Code's id is "Microsoft.VisualStudioCode"): the processes MoonLeap has seen for the app lead to its program file.
        foreach (var (name, processes) in ProcessMap.Load().Entries())
            if (name.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase))
                foreach (var process in processes)
                    if (ProgramFile(process) is { } found) return found;
        return null;
    }

    /// <summary>The program for a process name: the "App Paths" registration Windows keeps for "Run", else a running copy.</summary>
    private static string? ProgramFile(string processName)
    {
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{processName}.exe");
            if (key?.GetValue(null) as string is { } registered && registered.Trim('"') is var path && File.Exists(path)) return path;
        }
        foreach (var node in ProcessInspector.Snapshot())
            if (node.Name.Equals(processName, StringComparison.OrdinalIgnoreCase) && ProcessInspector.ImagePath(node.Pid) is { } running && File.Exists(running)) return running;
        return null;
    }

    /// <summary>
    /// IApplicationActivationManager.ActivateApplication, called by vtable slot: the generated COM wrappers are switched off in the Native AOT host
    /// ("Built-in COM has been disabled"). Slot 3 follows IUnknown.
    /// </summary>
    private static unsafe bool Activate(string appUserModelId, string? arguments, out uint launchedProcess)
    {
        uint launched = 0;
        var outcome = Files.ShellInterop.OnShellThread<string>(() =>
        {
            var clsid = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C");
            var iid = new Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D");
            nint manager;
            if (Files.ShellInterop.CoCreateInstance(&clsid, 0, Files.ShellInterop.ClsctxAll, &iid, &manager) < 0) return "Windows would not start the app launcher";
            try
            {
                uint processId;
                fixed (char* id = appUserModelId)
                fixed (char* args = arguments)
                {
                    int hr = ((delegate* unmanaged[Stdcall]<nint, char*, char*, int, uint*, int>)Files.ShellInterop.Slot(manager, 3))(manager, id, args, 0, &processId);
                    launched = processId;
                    return hr >= 0 ? "" : $"Windows refused to start it (0x{hr:X8})";
                }
            }
            finally { Files.ShellInterop.Release(manager); }
        });
        if (outcome is null) throw new TimeoutException("Windows did not answer");
        if (outcome.Length > 0) throw new InvalidOperationException(outcome);
        launchedProcess = launched;
        return true;
    }

    private static bool TryActivate(string appUserModelId, out uint process)
    {
        process = 0;
        try { return Activate(appUserModelId, null, out process); }
        catch (Exception) { return false; } // not activatable this way: the shell route below still works
    }
}
