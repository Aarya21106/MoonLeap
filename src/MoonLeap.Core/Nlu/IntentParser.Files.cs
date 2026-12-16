using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>Where a files command points. Here is the File Explorer window in front; Child is a folder inside the place, found by name when the command runs.</summary>
public enum PlaceKind { Here, Selection, Downloads, Desktop, Documents, Pictures, Music, Videos, Profile, RecycleBin, ThisPc, QuickAccess, Recent }
public sealed record FilePlace(PlaceKind Kind, string? Child = null);

/// <summary>Open shows a place. OpenIn hands it to a terminal or an app. Create makes a folder or an empty file. CopyPath puts the full path on the clipboard.</summary>
public enum FileAction { Open, OpenIn, Create, CopyPath }
public enum FileTool { Terminal, PowerShell, CommandPrompt, App }

/// <summary>"open downloads", "open this folder in terminal", "create a folder called invoices", "copy this path".</summary>
/// <param name="Tool">For OpenIn: what receives the path. App means <paramref name="App"/>, an app name still to be resolved.</param>
/// <param name="Name">For Create: the spoken name, or null for Explorer's own ("New folder").</param>
public sealed record FilesIntent(FileAction Action, FilePlace Place, FileTool Tool = FileTool.Terminal, string? App = null, string? Name = null, bool Folder = true) : Intent;

/// <summary>
/// Folders and the shell. These phrases only match when the place is a known folder, "this", "here" or the selection, so "open chrome in a new window",
/// "open desktop", "open pictures" (an app) and "open the startup folder" (a settings command) are left to the parsers that own them.
/// </summary>
public static partial class IntentParser
{
    private const string ToolWords = @"(?:windows\s+terminal|terminal|windows\s+power\s?shell|power\s?shell|command\s+prompt|command\s+line|cmd(?:\.exe)?)";

    // "powershell here", "open terminal in downloads", "open a command prompt in this folder". Bare "open terminal" is the app, so a place is required.
    [GeneratedRegex(@"^(?:(?:open|launch|start|run)\s+)?(?:(?:an?|the|new|another)\s+)*(?<t>" + ToolWords + @")(?:\s+(?:window|prompt|session))?\s+(?:(?:in|at|inside|from|for|on|into)\s+(?<p>.+)|(?<here>here))$", Opt)]
    private static partial Regex ToolAtPlace();

    // "open downloads in terminal", "open this folder in vs code", "open in terminal", "open the selected file in notepad".
    [GeneratedRegex(@"^(?:open|launch|start|run)\s+(?:(?<p>.+)\s+)?(?:in|with|using)\s+(?:an?\s+|the\s+)?(?<t>.+?)(?:\s+(?:window|here))*$", Opt)]
    private static partial Regex OpenInTool();

    [GeneratedRegex(@"^(?:open|show|go to|take me to|navigate to|bring up)\s+(?<p>.+)$", Opt)]
    private static partial Regex OpenPlace();

    // "copy this path", "copy the downloads path", "copy path", "copy the path of the selected file", "copy the file path"
    [GeneratedRegex(@"^copy\s+(?:(?<pre>.+?)\s+)?(?:path|location|address)(?:\s+(?:of|to|for)\s+(?<of>.+))?$", Opt)]
    private static partial Regex CopyPath();

    // "create a folder called invoices", "new folder photos in downloads", "make a text file named notes dot txt", "new folder"
    [GeneratedRegex(@"^(?:(?:create|make|add)\s+(?:(?:an?|one)\s+)?(?:new\s+)?|new\s+)(?<k>folder|directory|file|text\s+file|text\s+document)(?<rest>\s+\S.*)?$", Opt)]
    private static partial Regex CreateItem();

    [GeneratedRegex(@"^(?:the\s+)?(?<c>.+?)\s+(?:folder|directory)\s+(?:in|inside|under|within|from|of|on)\s+(?:the\s+)?(?<p>.+)$", Opt)]
    private static partial Regex ChildInParent();

    [GeneratedRegex(@"^(?:the\s+)?(?<c>.+?)\s+(?:folder|directory)$", Opt)]
    private static partial Regex ChildOfHere();

    [GeneratedRegex(@"\s(?:in|inside|under|within|on|at)\s", Opt)]
    private static partial Regex PlaceWord();

    [GeneratedRegex(@"^(?:called|named|name|titled|with the name)\s+", Opt)]
    private static partial Regex NamePrefix();

    private static FilesIntent? ParseFiles(string raw)
    {
        if (Match(CopyPath(), raw) is { } cp)
        {
            var subject = Words(cp.Groups["of"].Success ? cp.Groups["of"].Value : cp.Groups["pre"].Value);
            if (subject.StartsWith("the ", StringComparison.Ordinal)) subject = subject[4..];
            if (subject.StartsWith("full ", StringComparison.Ordinal)) subject = subject[5..];
            FilePlace? place = subject switch
            {
                "" or "this" or "that" or "folder" or "directory" or "current" or "the" or "full" => new(PlaceKind.Here),
                "file" or "item" or "selected" => new(PlaceKind.Selection),
                _ => ParsePlace(subject, loose: true),
            };
            return place is null ? null : new FilesIntent(FileAction.CopyPath, place);
        }

        if (Match(CreateItem(), raw) is { } mk) return ParseCreate(mk);

        if (Match(ToolAtPlace(), raw) is { } tp)
        {
            var place = tp.Groups["here"].Success ? new FilePlace(PlaceKind.Here) : ParsePlace(tp.Groups["p"].Value, loose: true);
            return place is null || ToolOf(tp.Groups["t"].Value) is not { } tool ? null : new FilesIntent(FileAction.OpenIn, place, tool);
        }

        if (Match(OpenPlace(), raw) is { } op && ParsePlace(op.Groups["p"].Value, loose: false) is { } opened)
        {
            // "the startup folder" is a Windows tool MoonLeap already knows; only the folders it does not know are looked up by name.
            if (opened.Child is not null && SystemSettings.FromUtterance(raw) is not null) return null;
            return new FilesIntent(FileAction.Open, opened);
        }

        if (Match(OpenInTool(), raw) is { } it)
        {
            var t = Words(it.Groups["t"].Value);
            // "open chrome in a new window", "open the report in the background": not about a place.
            if (t.Length == 0 || NotATool.Contains(t.Split(' ')[0]) || ParsePlace(t, loose: false) is not null) return null;
            var tool = ToolOf(t);
            // Next to a terminal the words are plainly a folder ("the desktop in powershell"); next to an app they must be unmistakable.
            var place = it.Groups["p"].Success ? ParsePlace(it.Groups["p"].Value, loose: tool is not null) : new FilePlace(PlaceKind.Here);
            if (place is null) return null;
            if (t is "explorer" or "file explorer" or "windows explorer" or "file manager") return new FilesIntent(FileAction.Open, place);
            return tool is { } known ? new FilesIntent(FileAction.OpenIn, place, known) : new FilesIntent(FileAction.OpenIn, place, FileTool.App, CommandParser.CleanName(t));
        }
        return null;
    }

    private static readonly HashSet<string> NotATool = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "another", "new", "full", "same", "this", "that", "one", "my", "background", "foreground", "private", "incognito", "tab", "tabs", "desktop", "order",
    };

    private static FileTool? ToolOf(string spoken) => Regex.Replace(Words(spoken), @"^(?:(?:an?|the|new)\s+)+|\s+(?:window|prompt)$", "").Replace("windows ", "") switch
    {
        "terminal" or "wt" => FileTool.Terminal,
        "powershell" or "power shell" => FileTool.PowerShell,
        "command" or "command line" or "cmd" or "cmd.exe" => FileTool.CommandPrompt,
        _ => null,
    };

    private static FilesIntent? ParseCreate(Match m)
    {
        bool folder = m.Groups["k"].Value.ToLowerInvariant() is "folder" or "directory";
        var rest = NamePrefix().Replace(m.Groups["rest"].Value.Trim(), "").Trim();
        FilePlace? place = null;
        // The last "in/on/at ..." that names a place is where; anything before it is the name ("photos in downloads", "work in progress in downloads").
        var padded = " " + rest;
        foreach (var w in PlaceWord().Matches(padded).Reverse())
        {
            if (ParsePlace(padded[(w.Index + w.Length)..], loose: true) is not { Child: null } found) continue;
            place = found;
            rest = padded[..w.Index].Trim();
            break;
        }
        rest = NamePrefix().Replace(rest, "").Trim();
        var name = rest.Length == 0 ? null : FileNames.FromSpeech(rest);
        if (name is { Length: 0 }) name = null;
        return new FilesIntent(FileAction.Create, place ?? new FilePlace(PlaceKind.Here), Name: name, Folder: folder);
    }

    /// <summary>Lowercase, single-spaced, no end punctuation.</summary>
    private static string Words(string text) => Regex.Replace(TrailingPunctuation().Replace(text, "").ToLowerInvariant().Replace("’", "'"), @"\s+", " ").Trim();

    /// <summary>
    /// A place named in words. Strict (loose false) leaves out the words that are also apps or other commands when said bare:
    /// "desktop", "pictures", "music" and "videos" need "my" or "folder".
    /// </summary>
    internal static FilePlace? ParsePlace(string text, bool loose)
    {
        var t = Words(text);
        if (t.Length == 0) return null;

        if (ChildInParent().Match(t) is { Success: true } inParent)
        {
            var child = ChildName(inParent.Groups["c"].Value);
            var parent = ParsePlace(inParent.Groups["p"].Value, loose: true);
            return child is null || parent is not { Child: null } ? null : parent with { Child = child };
        }
        if (KnownPlace(t, loose) is { } kind) return new(kind);
        if (ChildOfHere().Match(t) is { Success: true } here && ChildName(here.Groups["c"].Value) is { } c) return new(PlaceKind.Here, c);
        return null;
    }

    private static string? ChildName(string spoken)
    {
        var name = Words(spoken);
        if (name.StartsWith("the ", StringComparison.Ordinal)) name = name[4..];
        if (name.Length is 0 or > 60 || name.Split(' ').Length > 6) return null;
        if (name is "new" or "this" or "that" or "a" or "an" or "my" or "folder" or "which" or "what") return null;
        return FileNames.Problem(name) is null ? name : null;
    }

    private static PlaceKind? KnownPlace(string t, bool loose)
    {
        if (t.StartsWith("the ", StringComparison.Ordinal)) t = t[4..];
        switch (t)
        {
            case "here" or "this folder" or "this directory" or "this location" or "current folder" or "current directory" or "this window": return PlaceKind.Here;
            case "selected file" or "selected files" or "selected folder" or "selected item" or "selected items" or "selection" or "this file" or "that file" or "highlighted file" or "highlighted item":
                return PlaceKind.Selection;
            case "this pc" or "this computer" or "my pc" or "my computer": return PlaceKind.ThisPc;
            case "quick access": return PlaceKind.QuickAccess;
            case "recycle bin" or "recycling bin": return PlaceKind.RecycleBin;
            case "recent files" or "recent items" or "recent folders" or "recent folder": return PlaceKind.Recent;
        }

        bool mine = false, folder = false;
        if (t.StartsWith("my ", StringComparison.Ordinal)) { mine = true; t = t[3..]; }
        if (t.EndsWith(" folder", StringComparison.Ordinal)) { folder = true; t = t[..^7]; }
        else if (t.EndsWith(" directory", StringComparison.Ordinal)) { folder = true; t = t[..^10]; }
        else if (t.EndsWith(" folders", StringComparison.Ordinal)) { folder = true; t = t[..^8]; }
        bool named = mine || folder || loose;
        switch (t)
        {
            case "downloads" or "download": return PlaceKind.Downloads;           // not app names, so bare is fine
            case "documents": return PlaceKind.Documents;
            case "document" or "docs": return named ? PlaceKind.Documents : null;
            case "desktop": return named ? PlaceKind.Desktop : null;             // "open desktop" and "go to desktop" are left alone
            case "pictures" or "picture": return named ? PlaceKind.Pictures : null;  // "open pictures" is the Photos app
            case "music": return named ? PlaceKind.Music : null;
            case "videos" or "video": return named ? PlaceKind.Videos : null;
            case "user" or "home" or "profile" or "user profile" or "personal": return mine || folder ? PlaceKind.Profile : null;
            case "recycle bin" or "recycling bin": return PlaceKind.RecycleBin;
            case "recent" or "recent files": return named ? PlaceKind.Recent : null;
        }
        return null;
    }
}
