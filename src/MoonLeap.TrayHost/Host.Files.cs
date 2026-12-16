using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

// Folders and files through the shell. Nothing is deleted, renamed or moved.
internal sealed partial class MoonLeapHost
{
    string DescribePlace(FilePlace p)
    {
        var place = p.Kind switch { PlaceKind.Here => "this folder", PlaceKind.Selection => "the selected item", PlaceKind.RecycleBin => "the Recycle Bin", PlaceKind.ThisPc => "This PC", PlaceKind.QuickAccess => "Quick access", PlaceKind.Profile => "your user folder", _ => p.Kind.ToString() };
        return p.Child is null ? place : $"“{p.Child}” in {place}";
    }

    /// <summary>Folders and files through the shell: open a place, a terminal or app in it, create a folder or file, copy a path. Nothing is deleted, renamed or moved.</summary>
    async Task HandleFilesAsync(FilesIntent f)
    {
        if (!Cfg().Commands.Files) { Blocked("File commands"); return; }
        var place = DescribePlace(f.Place);
        var toolName = f.Tool switch { FileTool.Terminal => "Terminal", FileTool.PowerShell => "PowerShell", FileTool.CommandPrompt => "Command Prompt", _ => f.App ?? "app" };
        Console.WriteLine(f.Action switch
        {
            FileAction.Open => $"  -> Open {place}",
            FileAction.OpenIn => $"  -> Open {place} in {toolName}",
            FileAction.Create => $"  -> Create {(f.Folder ? "folder" : "file")} {(f.Name is null ? "(default name)" : $"\"{f.Name}\"")} in {place}",
            _ => $"  -> Copy the path of {place}",
        });
        if (dry) return;

        FileResult result;
        switch (f.Action)
        {
            case FileAction.Open:
                notch.Show(NotchKind.Working, "Opening", place);
                result = await Task.Run(() => FileCommands.Open(f.Place));
                break;
            case FileAction.OpenIn when f.Tool != FileTool.App:
                notch.Show(NotchKind.Working, toolName, place);
                result = await Task.Run(() => FileCommands.OpenInTool(f.Place, f.Tool));
                break;
            case FileAction.OpenIn:
                if (!Allowed(CommandVerb.Open)) { Blocked("Opening apps"); return; }
                if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Open, f.App!, false)) is not { } apps) return;
                var app = apps[0];
                if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName);
                notch.Show(NotchKind.Working, app.DisplayName, place);
                result = await Task.Run(() => FileCommands.OpenInApp(f.Place, app));
                break;
            case FileAction.Create:
                notch.Show(NotchKind.Working, f.Folder ? "Creating folder" : "Creating file", f.Name ?? place);
                result = await Task.Run(() => FileCommands.Create(f.Place, f.Name, f.Folder));
                break;
            default:
                notch.Show(NotchKind.Working, "Copying path", place);
                result = await Task.Run(() => FileCommands.CopyPath(f.Place));
                break;
        }
        Console.WriteLine($"  {result.Title}{(result.Detail.Length > 0 ? $": {result.Detail}" : "")}{(result.Path is { } p && result.Detail != p ? $" ({p})" : "")}");
        notch.Show(result.Kind, result.Title, NotchPolicy.TailForDisplay(result.Detail, 44));
    }
}
