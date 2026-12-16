using System.Diagnostics;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using Windows.Win32.Foundation;
using static MoonLeap.Platform.Windows.Files.ShellInterop;

namespace MoonLeap.Platform.Windows.Files;

/// <summary>What happened, in the words the notch shows.</summary>
public sealed record FileResult(NotchKind Kind, string Title, string Detail = "", string? Path = null)
{
    public bool Ok => Kind == NotchKind.Success;
    internal static FileResult Done(string title, string detail, string? path = null) => new(NotchKind.Success, title, detail, path);
    internal static FileResult Warn(string title, string detail) => new(NotchKind.Warning, title, detail);
    internal static FileResult Fail(string title, string detail) => new(NotchKind.Error, title, detail);
}

/// <summary>
/// File Explorer by voice. It reuses what Windows already runs for the context menu (explorer.exe, wt -d, the shell's own "select this item"), pointed at the
/// folder Explorer is showing. It never clicks around a window, and it never deletes, renames or moves anything.
/// </summary>
public static class FileCommands
{
    /// <summary>A file with one of these ends is shown, not run: a misheard "open the selected file" must not start a program.</summary>
    private static readonly HashSet<string> RunnableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".msix", ".appx",
        ".lnk", ".url", ".reg", ".hta", ".cpl", ".jar", ".py", ".sh", ".dll", ".sys", ".inf", ".application", ".gadget", ".msc",
    };

    // ---- opening ----

    public static FileResult Open(FilePlace place)
    {
        var where = Resolve(place);
        if (where.Failure is { } failure) return failure;

        if (where.Path is { } path && File.Exists(path))
        {
            if (RunnableExtensions.Contains(Path.GetExtension(path)))
            {
                Show(path);
                return FileResult.Done("Shown in Explorer", $"{Path.GetFileName(path)} is a program, so MoonLeap did not run it", path);
            }
            return StartShell(path, null, null) is { } error ? error : FileResult.Done("Opened", Path.GetFileName(path), path);
        }

        if (FindWindow(where) is { } window)
        {
            WindowFocuser.FocusWindow(window);
            return FileResult.Done("Explorer", $"{where.Label} is already open", where.Path);
        }
        if (where.Path is not null || where.ShellUri is not null)
        {
            var target = where.Path ?? where.ShellUri!;
            return StartExplorer(Quote(target)) is { } error ? error : FileResult.Done("Opened", where.Label, where.Path);
        }
        return FileResult.Warn("Nothing to open", "Explorer has no place to show for that");
    }

    // ---- terminals and apps ----

    public static FileResult OpenInTool(FilePlace place, FileTool tool)
    {
        var where = Resolve(place);
        if (where.Failure is { } failure) return failure;
        if (FolderOf(where) is not { } folder) return NoFolder(where);

        try
        {
            switch (tool)
            {
                case FileTool.Terminal:
                    // "Open in Terminal" in the context menu runs exactly this. wt.exe is the Windows Terminal execution alias.
                    var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
                    if (!File.Exists(wt)) return FileResult.Warn("Terminal not installed", "Windows Terminal is not installed. Try “PowerShell here”");
                    Start(new ProcessStartInfo(wt, $"-d {Quote(folder)}") { UseShellExecute = true, WorkingDirectory = folder });
                    return FileResult.Done("Terminal", Short(folder), folder);
                case FileTool.PowerShell:
                    // Windows PowerShell is always present. Starting it in the folder is the same as Set-Location there, without quoting a path into a command.
                    Start(new ProcessStartInfo("powershell.exe", "-NoLogo") { UseShellExecute = true, WorkingDirectory = folder });
                    return FileResult.Done("PowerShell", Short(folder), folder);
                default:
                    Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true, WorkingDirectory = folder });
                    return FileResult.Done("Command Prompt", Short(folder), folder);
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return FileResult.Fail("Could not start", e.Message);
        }
    }

    public static FileResult OpenInApp(FilePlace place, AppEntry app)
    {
        var where = Resolve(place);
        if (where.Failure is { } failure) return failure;
        if (where.Path is not { } path) return NoFolder(where);
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;

        // Notepad opens files; handing it a folder only makes it complain.
        if (app.DisplayName.Contains("notepad", StringComparison.OrdinalIgnoreCase) && Directory.Exists(path))
            return FileResult.Warn("Notepad opens files", "Select a file first, or open the folder in another app");

        if (!AppLauncher.LaunchWith(app, path, folder, out var error))
            return FileResult.Warn("Could not hand over the path", error ?? $"{app.DisplayName} can only be started without a path");
        return FileResult.Done(app.DisplayName, Short(path), path);
    }

    // ---- creating ----

    public static FileResult Create(FilePlace place, string? name, bool folder)
    {
        var where = Resolve(place);
        if (where.Failure is { } failure) return failure;
        if (FolderOf(where) is not { } parent) return NoFolder(where);

        var item = name ?? FileNames.Numbered(folder ? FileNames.DefaultFolder : FileNames.DefaultFile, n => File.Exists(Path.Combine(parent, n)) || Directory.Exists(Path.Combine(parent, n)));
        if (FileNames.Check(parent, item) is { } problem) return FileResult.Warn("Can't use that name", problem);
        var full = Path.Combine(parent, item);

        // Creating never replaces anything: what is already there is shown.
        if (Directory.Exists(full) || File.Exists(full))
        {
            bool sameKind = folder ? Directory.Exists(full) : File.Exists(full);
            if (!sameKind) return FileResult.Warn("Name taken", $"There is already a {(folder ? "file" : "folder")} called {item}");
            Show(full);
            return FileResult.Done("Already there", item, full);
        }

        try
        {
            if (folder) Directory.CreateDirectory(full);
            else using (new FileStream(full, FileMode.CreateNew, FileAccess.Write)) { }
        }
        catch (UnauthorizedAccessException) { return FileResult.Warn("Not allowed", $"Windows does not let MoonLeap create things in {Short(parent)}"); }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException) { return FileResult.Fail("Could not create it", e.Message); }

        Show(full);
        return FileResult.Done(folder ? "Folder created" : "File created", $"{item} in {Short(parent)}", full);
    }

    // ---- copying ----

    public static FileResult CopyPath(FilePlace place)
    {
        var where = Resolve(place);
        if (where.Failure is { } failure) return failure;
        if (where.Path is not { } path) return NoFolder(where);
        return SetClipboard(path)
            ? FileResult.Done("Path copied", Short(path), path)
            : FileResult.Warn("Clipboard busy", "Another app is using the clipboard. Try again");
    }

    // ---- places ----

    /// <summary>A place made concrete. Failure is set instead when it cannot be (nothing selected, no such folder).</summary>
    private sealed record Spot(string Label, string? Path, string? ShellUri, string? UrlMarker, FileResult? Failure = null);

    private static readonly (PlaceKind Kind, string Label, string Shell, Guid? Known, string? Marker)[] Known =
    [
        (PlaceKind.Downloads, "Downloads", "shell:Downloads", new("374DE290-123F-4565-9164-39C4925E467B"), null),
        (PlaceKind.Desktop, "Desktop", "shell:Desktop", new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), null),
        (PlaceKind.Documents, "Documents", "shell:Personal", new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), null),
        (PlaceKind.Pictures, "Pictures", "shell:My Pictures", new("33E28130-4E1E-4676-835A-98395C3BC3BB"), null),
        (PlaceKind.Music, "Music", "shell:My Music", new("4BD8D571-6D19-48D3-BE97-422220080E43"), null),
        (PlaceKind.Videos, "Videos", "shell:My Video", new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), null),
        (PlaceKind.Profile, "your user folder", "shell:Profile", new("5E6C858F-0E22-4760-9AFE-EA3317B67173"), null),
        (PlaceKind.Recent, "Recent files", "shell:Recent", new("AE50C081-EBD2-438A-8655-8A092E34987A"), null),
        (PlaceKind.RecycleBin, "the Recycle Bin", "shell:RecycleBinFolder", null, "645FF040-5081-101B-9F08-00AA002F954E"),
        (PlaceKind.ThisPc, "This PC", "shell:MyComputerFolder", null, "20D04FE0-3AEA-1069-A2D8-08002B30309D"),
        (PlaceKind.QuickAccess, "Quick access", "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}", null, "679f85cb-0220-4080-b29b-5540cc05aab6"),
    ];

    private static Spot Resolve(FilePlace place)
    {
        Spot basis;
        if (place.Kind is PlaceKind.Here or PlaceKind.Selection)
        {
            var views = ExplorerShell.Windows(withSelection: place.Kind == PlaceKind.Selection);
            if (views is null) return Fail("Explorer did not answer", "File Explorer is not responding");
            if (views.Count == 0) return new("", null, null, null, place.Kind == PlaceKind.Selection
                ? FileResult.Warn("Nothing selected", "Open File Explorer and select a file first")
                : FileResult.Warn("Which folder?", "Open a folder in File Explorer, or say where: “in Downloads”"));
            var front = views[0];
            if (place.Kind == PlaceKind.Selection)
            {
                if (front.Selected is null) return Fail("Nothing selected", "Select a file in File Explorer first");
                basis = new(Path.GetFileName(front.Selected) is { Length: > 0 } n ? n : front.Selected, front.Selected, null, null);
            }
            else basis = front.Path is { } here
                ? new(Short(here), here, null, null)
                : new("this place", null, null, front.Url, FileResult.Warn("No folder here", "This place in Explorer is not a folder on disk"));
        }
        else
        {
            var entry = Known.First(k => k.Kind == place.Kind);
            string? path = entry.Known is { } id ? KnownFolder(id) : null;
            if (entry.Known is not null && path is null) return Fail("Folder not found", $"Windows has no {entry.Label} folder");
            basis = new(entry.Label, path, entry.Shell, entry.Marker);
        }

        if (place.Child is not { } spoken) return basis;
        if (basis.Path is not { } parent || !Directory.Exists(parent)) return Fail("No folders there", $"{basis.Label} has no folders to look in");
        string? found;
        try { found = FileNames.FindChild(Directory.EnumerateDirectories(parent).Select(d => Path.GetFileName(d)), spoken); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return Fail("Can't look there", e.Message); }
        return found is null
            ? Fail("No such folder", $"No folder like “{spoken}” in {basis.Label}")
            : new(found, Path.Combine(parent, found), null, null);
    }

    private static Spot Fail(string title, string detail) => new("", null, null, null, FileResult.Warn(title, detail));

    private static string? FolderOf(Spot where) =>
        where.Path is not { } p ? null : Directory.Exists(p) ? p : File.Exists(p) ? Path.GetDirectoryName(p) : null;

    private static FileResult NoFolder(Spot where) =>
        FileResult.Warn("No folder for that", where.Label.Length == 0 ? "That place is not a folder on disk" : $"{where.Label} is not a folder on disk");

    private static unsafe string? KnownFolder(Guid id)
    {
        nint path;
        return SHGetKnownFolderPath(&id, 0, 0, &path) >= 0 ? TakeString(path) : null;
    }

    // ---- Explorer windows ----

    /// <summary>The Explorer window already showing this place (its active tab), so "open downloads" does not stack up a second one.</summary>
    private static HWND? FindWindow(Spot where)
    {
        var views = ExplorerShell.Windows(withSelection: false);
        if (views is null) return null;
        foreach (var v in views)
        {
            bool same = where.Path is { } p && v.Path is { } vp && string.Equals(vp.TrimEnd('\\'), p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || where.Path is null && where.UrlMarker is { } m && v.Url?.Contains(m, StringComparison.OrdinalIgnoreCase) == true;
            if (same) return new HWND(v.Window);
        }
        return null;
    }

    private static FileResult? StartExplorer(string arguments) => StartShell("explorer.exe", arguments, null);

    private static FileResult? StartShell(string file, string? arguments, string? directory)
    {
        try
        {
            Start(new ProcessStartInfo(file) { Arguments = arguments ?? "", UseShellExecute = true, WorkingDirectory = directory ?? "" });
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return FileResult.Fail("Could not open it", e.Message);
        }
    }

    private static void Start(ProcessStartInfo info) => Process.Start(info)?.Dispose();

    /// <summary>Explorer, with the item selected in its own folder. Reuses the window if that folder is already open.</summary>
    private static unsafe void Show(string path)
    {
        bool shown = OnShellThread<string>(() =>
        {
            nint pidl;
            fixed (char* name = path)
                if (SHParseDisplayName(name, 0, &pidl, 0, null) < 0) return null;
            try { return SHOpenFolderAndSelectItems(pidl, 0, null, 0) >= 0 ? "ok" : null; }
            finally { CoTaskMemFree(pidl); }
        }) is not null;
        if (!shown) StartExplorer($"/select,{Quote(path)}");
    }

    // ---- small helpers ----

    /// <summary>A command-line argument for CreateProcess: quoted, with the backslashes before the closing quote doubled so "C:\" does not swallow it.</summary>
    internal static string Quote(string value)
    {
        int slashes = value.Length - value.TrimEnd('\\').Length;
        return "\"" + value + new string('\\', slashes) + "\"";
    }

    private static string Short(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        return name.Length > 0 ? name : path;
    }

    private static unsafe bool SetClipboard(string text)
    {
        // A window owns the clipboard while it holds the text; with no owner the data cannot be set.
        fixed (char* cls = "STATIC")
        {
            var owner = CreateWindowEx(0, cls, null, 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, 0, 0);
            if (owner == 0) return false;
            try
            {
                bool opened = false;
                for (int i = 0; i < 10 && !(opened = OpenClipboard(owner) != 0); i++) Thread.Sleep(20);
                if (!opened) return false;
                try
                {
                    EmptyClipboard();
                    nuint bytes = (nuint)((text.Length + 1) * 2);
                    var memory = GlobalAlloc(0x0002 /* GMEM_MOVEABLE */, bytes);
                    if (memory == 0) return false;
                    var locked = (char*)GlobalLock(memory);
                    if (locked is null) { GlobalFree(memory); return false; }
                    text.AsSpan().CopyTo(new Span<char>(locked, text.Length));
                    locked[text.Length] = '\0';
                    GlobalUnlock(memory);
                    if (SetClipboardData(CfUnicodeText, memory) == 0) { GlobalFree(memory); return false; } // on success the clipboard owns the memory
                    return true;
                }
                finally { CloseClipboard(); }
            }
            finally { DestroyWindow(owner); }
        }
    }

    /// <summary>For a diagnostic: what Explorer reports right now.</summary>
    public static IEnumerable<string> Describe()
    {
        var views = ExplorerShell.Windows(withSelection: true);
        if (views is null) { yield return "Explorer did not answer"; yield break; }
        if (views.Count == 0) yield return "No File Explorer window is open";
        foreach (var v in views)
            yield return $"{v.Window:X}  path={v.Path ?? "(virtual)"}  selected={v.Selected ?? "(none)"}  url={v.Url}";
    }
}
