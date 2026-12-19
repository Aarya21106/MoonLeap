using System.Globalization;
using System.Text;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Safety;

/// <summary>What MoonLeap is about to do. New kinds must be added to <see cref="SafetyGate"/> on purpose: an unknown kind is denied.</summary>
public enum ActionKind
{
    OpenApp,
    CloseApp,
    QuitApp,
    /// <summary>End background processes left behind after the windows closed.</summary>
    EndBackground,
    /// <summary>Terminate an app without letting it save.</summary>
    ForceClose,
    /// <summary>Close or end an app through the elevated helper (Windows shows a UAC prompt).</summary>
    CloseAsAdministrator,
    WindowChange,
    VirtualDesktop,
    OpenPlace,
    CreateFileOrFolder,
    DeleteFile,
    SendMessage,
    PlaceCall,
    TypeText,
    PressKeys,
    Click,
    ReadField,
}

/// <summary>Who asked for the action. The reflex layer only runs allowlisted commands; agent, skill and remote actions are untrusted plans.</summary>
/// <remarks>Wake is the user's voice after "Hey Moon": theirs, but heard with an open microphone (a TV or another person can say it), so typing
/// into a terminal and system shortcuts are asked first.</remarks>
/// <remarks>Rewrite is a brain's one-line rewrite of the user's own words ("launch notepad pls" → "open notepad"): untrusted, except that a
/// plain open of an ordinary app or site goes ahead without asking.</remarks>
public enum ActionOrigin { Reflex, Agent, Skill, Remote, Wake, Rewrite }

/// <summary>How an agent acts: only pointing (DryRun), with the real mouse and keyboard (Drive), or through UI Automation with the pointer still (Background).</summary>
public enum ActMode { DryRun, Drive, Background }

public enum Verdict { Deny, Confirm, Allow }

/// <param name="Kind">What is about to happen.</param>
/// <param name="Target">The app id, process name, contact, file or element label the action is aimed at.</param>
/// <param name="Detail">Extra words for the check: the keys for <see cref="ActionKind.PressKeys"/>, the text for TypeText, the label of a clicked element.</param>
/// <param name="TargetIsPassword">The element is a password or other secret field.</param>
/// <param name="Name">The friendly name used in messages ("File Explorer" for the id "explorerwin:"); the target when null.</param>
/// <param name="WindowClass">The window class of the window the keys or text go to (ConsoleWindowClass for a console), when known.</param>
/// <param name="Process">The process that owns that window ("cmd", "WindowsTerminal"), when known.</param>
/// <param name="WindowTitle">That window's title ("Run" for the Run dialog), when known.</param>
/// <param name="Focus">What has the keyboard focus when keys are pressed, read live: "edit" (a text box where Enter may send), "address",
/// "search", "other" (not a text box); null when it could not be read (treated as a text box).</param>
/// <param name="Line">For TypeText and an Enter: everything the agent typed since its last Enter, this text included (see
/// <see cref="TypedLineTracker"/>), so a command split over several typings is judged whole.</param>
/// <param name="LineOverflow">That line is longer than the tracker keeps, so it cannot be checked: an untrusted plan is asked first.</param>
/// <param name="Context">For a click in a dialog: the dialog's title and text ("Delete 3 files?"), so its OK can be judged.</param>
public sealed record ActionRecord(
    ActionKind Kind,
    string Target,
    string? Detail = null,
    ActionOrigin Origin = ActionOrigin.Reflex,
    ActMode Mode = ActMode.Drive,
    bool TargetIsPassword = false,
    string? Name = null,
    string? WindowClass = null,
    string? Process = null,
    string? WindowTitle = null,
    string? Focus = null,
    string? Context = null,
    string? Line = null,
    bool LineOverflow = false)
{
    public string Shown => string.IsNullOrWhiteSpace(Name) ? Target : Name;
}

/// <param name="Reason">One short sentence for the console and the notch: why it was denied, or what the question protects.</param>
public sealed record GateVerdict(Verdict Verdict, string Reason)
{
    public bool Allowed => Verdict == Verdict.Allow;
    public bool NeedsConfirmation => Verdict == Verdict.Confirm;
    public bool Denied => Verdict == Verdict.Deny;
}

/// <summary>
/// The one place that decides whether an action may run: Allow, Confirm (ask the user first) or Deny. Every agent, skill, DOM,
/// MCP or remote action passes it, and the reflex paths that can lose data or reach other people (force close, administrator
/// close, sending, calling) ask it too. Pure and deterministic; anything it does not recognise is denied (fail closed).
/// </summary>
public static class SafetyGate
{
    // The Windows shell and the processes Windows needs to keep running. Ending any of them can log the user out or crash the PC.
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "wininit", "lsass", "services", "smss", "svchost", "sihost", "fontdrvhost",
        "ctfmon", "taskhostw", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "TextInputHost", "LockApp",
        "ApplicationFrameHost", "SecurityHealthService", "MsMpEng", "audiodg", "spoolsv", "System", "Registry", "Idle",
        "MoonLeap.TrayHost",
    };

    // Never force ended either: MoonLeap's id for File Explorer's windows, which live inside the shell process.
    private const string ExplorerWindowsId = "explorerwin:";

    // Clicks whose label means money, deleting, publishing or signing in: an agent must ask before pressing them.
    // Also the words of Windows' and Office's security prompts (SmartScreen "More info" / "Run anyway", "Enable content", "Keep").
    private static readonly string[] RiskyWords =
    [
        "send", "pay", "buy", "purchase", "order", "checkout", "check out", "place order", "subscribe", "donate", "transfer",
        "delete", "remove", "erase", "discard", "uninstall", "format", "reset", "submit", "post", "publish", "share", "sign in",
        "log in", "login", "sign out", "confirm", "accept", "agree", "install", "allow", "grant", "approve", "call",
        "run", "run anyway", "open file", "keep", "more info", "yes", "continue", "enable", "enable content", "trust", "end task",
        "download",
        // Tamil and Tanglish: send, delete, pay, buy.
        "anuppu", "anupu", "anuppunga", "anupunga", "anuppidu", "azhi", "azhichidu", "pannu delete", "pay pannu", "vaangu", "vangu",
        "அனுப்பு", "அனுப்புங்க", "அழி", "நீக்கு", "வாங்கு", "செலுத்து", "பணம் செலுத்து",
    ];

    // Dialog text that makes its OK risky ("Delete 3 files?"), and the buttons that only back out of it.
    private static readonly string[] RiskyDialogWords =
        ["delete", "send", "pay", "remove", "erase", "uninstall", "anuppu", "anupu", "azhi", "அனுப்பு", "அழி", "நீக்கு", "செலுத்து"];
    private static readonly HashSet<string> BackOutLabels = new(StringComparer.Ordinal) { "cancel", "no", "close", "don't", "dont", "not now" };

    // Consoles, terminals and the Run box: typed text there is a command line. An agent never types or presses keys into them.
    private static readonly HashSet<string> ConsoleClasses = new(StringComparer.OrdinalIgnoreCase)
        { "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow" };
    private static readonly HashSet<string> ConsoleProcesses = new(StringComparer.OrdinalIgnoreCase)
        { "cmd", "powershell", "pwsh", "wt", "WindowsTerminal", "OpenConsole", "conhost", "wsl", "bash", "mintty", "regedit", "powershell_ise" };

    // Keys that only move around: allowed even in a console (they cannot run anything there).
    private static readonly HashSet<string> NavigationKeys = new(StringComparer.Ordinal)
        { "up", "down", "left", "right", "pageup", "pagedown", "home", "end", "tab", "esc", "escape", "shift" };

    // Shells and admin tools an agent may never open (it could then type commands or change the system). Matched as whole words
    // of the target (process, file, id) and as phrases of the friendly name.
    private static readonly HashSet<string> ShellTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "pwsh", "wt", "windowsterminal", "terminal", "conhost", "openconsole", "wsl", "bash", "mintty",
        "regedit", "regedt32", "gpedit", "secpol", "services", "taskschd", "netplwiz", "msconfig", "certmgr", "mstsc", "rundll32",
        "mmc", "msc", "lusrmgr", "compmgmt", "credentialmanager", "sysdm", "control", "eventvwr", "devmgmt", "diskmgmt", "wf",
    };
    private static readonly string[] ShellPhrases =
    [
        "terminal", "command prompt", "powershell", "run", "run dialog", "run box", "registry", "group policy", "services",
        "task scheduler", "credential manager", "environment variables", "startup folder", "remote desktop", "control panel",
        "administrative tools", "windows tools", "user accounts", "local users", "system configuration", "certificates",
        "computer management", "security policy",
    ];

    // Shortcuts that act on Windows itself rather than the app in front. Never pressed in Background mode, always asked otherwise.
    private static readonly HashSet<string> WindowsKeys = new(StringComparer.Ordinal) { "win", "lwin", "rwin", "windows", "super", "meta", "start" };
    private static readonly string[][] SystemCombos =
    [
        ["ctrl", "alt", "delete"], ["ctrl", "shift", "esc"], ["alt", "f4"], ["alt", "tab"], ["ctrl", "esc"], ["alt", "space"],
        ["shift", "f10"], ["apps"], ["ctrl", "shift", "enter"], ["alt", "esc"], ["ctrl", "alt", "tab"],
    ];
    // Never pressed for an agent, whatever the user answers: they open Run, the power-user menu, Explorer, Start or Task Manager, or close the window.
    private static readonly string[][] AgentNeverCombos =
        [["win", "r"], ["win", "x"], ["win", "e"], ["ctrl", "esc"], ["win"], ["ctrl", "shift", "esc"], ["alt", "f4"]];

    public static GateVerdict Evaluate(ActionRecord action)
    {
        if (action is null || string.IsNullOrWhiteSpace(action.Target) || !Enum.IsDefined(action.Kind)
            || !Enum.IsDefined(action.Origin) || !Enum.IsDefined(action.Mode))
            return Deny("The action is incomplete, so it was not run.");

        if (action.TargetIsPassword && action.Kind is ActionKind.TypeText or ActionKind.ReadField or ActionKind.Click or ActionKind.PressKeys)
            return Deny("MoonLeap never reads or types into password fields.");

        var untrusted = IsUntrusted(action.Origin);
        var name = action.Shown;
        if (CommandText(action, untrusted) is { } commandVerdict) return commandVerdict;
        return action.Kind switch
        {
            ActionKind.OpenApp or ActionKind.OpenPlace => Open(action, untrusted),
            ActionKind.WindowChange or ActionKind.VirtualDesktop => Allow(),
            ActionKind.CreateFileOrFolder => untrusted ? Confirm($"Create \"{name}\"?") : Allow(),
            ActionKind.CloseApp or ActionKind.QuitApp => IsProtected(action.Target)
                ? Deny($"{name} is part of Windows and is never closed by MoonLeap.")
                : untrusted ? Confirm($"Close {name}?") : Allow(),
            ActionKind.EndBackground or ActionKind.ForceClose => NeverForceEnd(action.Target)
                ? Deny($"{name} is part of Windows or shared by other apps, so it is never force closed.")
                : Confirm("Unsaved work will be lost."),
            ActionKind.CloseAsAdministrator => IsProtected(action.Target)
                ? Deny($"{name} is part of Windows and is never closed by MoonLeap.")
                : Confirm("Windows will ask you to approve."),
            ActionKind.DeleteFile => Deny("MoonLeap never deletes files."),
            ActionKind.SendMessage => Confirm($"The message goes to {name}."),
            ActionKind.PlaceCall => Confirm($"This rings {name}."),
            ActionKind.ReadField => Allow(),
            ActionKind.TypeText => !IsConsoleTarget(action) ? Allow()
                : untrusted ? Deny("MoonLeap's agent never types into a terminal, console or the Run box.")
                : action.Origin == ActionOrigin.Wake ? Confirm("This types a command line into a terminal.") : Allow(),
            ActionKind.PressKeys => Keys(action),
            ActionKind.Click => !untrusted ? Allow()
                : IsRisky(action.Detail ?? name) ? Confirm($"\"{action.Detail ?? name}\" may send, pay, delete or sign in.")
                : RiskyDialog(action) ? Confirm($"The dialog asks to {DialogVerb(action.Context!)}.") : Allow(),
            _ => Deny("MoonLeap does not know this kind of action, so it was not run."),
        };
    }

    /// <summary>The action a spoken app command performs. Move goes to another desktop; the other window verbs change a window.</summary>
    public static ActionKind KindOf(CommandVerb verb) => verb switch
    {
        CommandVerb.Open => ActionKind.OpenApp,
        CommandVerb.Close => ActionKind.CloseApp,
        CommandVerb.Quit => ActionKind.QuitApp,
        CommandVerb.ForceClose => ActionKind.ForceClose,
        CommandVerb.Move => ActionKind.VirtualDesktop,
        _ => ActionKind.WindowChange,
    };

    /// <summary>The Windows shell or a process Windows needs ("explorer" or "explorer.exe"). Closing File Explorer *windows* (id "explorerwin:") is not protected; force ending them is, see <see cref="NeverForceEnd"/>.</summary>
    public static bool IsProtected(string target) => Protected.Contains(ProcessName(target));

    /// <summary>An agent's, a skill's or a remote plan: not the user's own words.</summary>
    public static bool IsUntrusted(ActionOrigin origin) => origin is ActionOrigin.Agent or ActionOrigin.Skill or ActionOrigin.Remote or ActionOrigin.Rewrite;

    /// <summary>
    /// True when the words name an action that sends, pays, deletes, publishes, signs in or runs something. The label is normalized
    /// first (NFKC, invisible format characters such as zero-width spaces removed, split on anything that is not a letter), and a word
    /// that mixes alphabets (a Cyrillic "Ѕ" in a Latin "Send") counts as risky: it is a disguise.
    /// </summary>
    public static bool IsRisky(string label)
    {
        var (normalized, mixed) = LabelWords(label);
        if (mixed) return true;
        var words = " " + normalized + " ";
        return RiskyWords.Any(w => words.Contains(" " + w + " ", StringComparison.Ordinal));
    }

    /// <summary>The keys or text go to a console, a terminal or the Run dialog (by window class, owning process or the app target).</summary>
    public static bool IsConsoleTarget(ActionRecord action)
    {
        if (action.WindowClass is { Length: > 0 } cls)
        {
            if (ConsoleClasses.Contains(cls)) return true;
            if (cls == "#32770" && string.Equals(action.WindowTitle?.Trim(), "Run", StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (action.Process is { Length: > 0 } process && ConsoleProcesses.Contains(ProcessName(process))) return true;
        return ConsoleProcesses.Contains(ProcessName(action.Target));
    }

    /// <summary>A shell, terminal, the Run box or an administrative tool (registry, services, group policy, any MMC snap-in, rundll32).</summary>
    public static bool IsShellOrAdminTool(params string?[] names)
    {
        foreach (var raw in names)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var text = raw.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            var tokens = new string(text.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Any(ShellTokens.Contains)) return true;
            var phrase = " " + string.Join(' ', tokens) + " ";
            if (ShellPhrases.Any(p => p == "run" ? phrase.Trim() == "run" : phrase.Contains(" " + p + " ", StringComparison.Ordinal))) return true;
        }
        return false;
    }

    /// <summary>Force closing would end Windows itself, the File Explorer shell, or a program other apps share.</summary>
    public static bool NeverForceEnd(string target) =>
        IsProtected(target) || string.Equals(target.Trim(), ExplorerWindowsId, StringComparison.OrdinalIgnoreCase) || SharedProcesses.IsShared(ProcessName(target));

    // A dialog whose text deletes, sends, pays or removes: its OK / Yes (anything but Cancel, No, Close) is asked first.
    private static bool RiskyDialog(ActionRecord action)
    {
        if (string.IsNullOrWhiteSpace(action.Context)) return false;
        var label = LabelWords(action.Detail ?? action.Shown).Words;
        if (BackOutLabels.Contains(label)) return false;
        return DialogVerb(action.Context) != "";
    }

    private static string DialogVerb(string context)
    {
        var (words, mixed) = LabelWords(context);
        if (mixed) return "do something disguised";
        var padded = " " + words + " ";
        return RiskyDialogWords.FirstOrDefault(w => padded.Contains(" " + w + " ", StringComparison.Ordinal)) ?? "";
    }

    private static GateVerdict Open(ActionRecord action, bool untrusted)
    {
        bool shell = IsShellOrAdminTool(action.Target, action.Name, action.Detail);
        if (untrusted)
            return shell ? Deny($"MoonLeap's agent never opens {action.Shown}: terminals and admin tools stay in your hands.")
                : action.Origin == ActionOrigin.Rewrite ? Allow() // the user's own words, reworded: a plain app or site opens
                : Confirm($"Open {action.Shown}?");
        return shell && action.Origin == ActionOrigin.Wake ? Confirm($"Open {action.Shown}?") : Allow();
    }

    private static string CanonicalKey(string key) => key switch
    {
        "escape" => "esc",
        "del" => "delete",
        "lwin" or "rwin" or "windows" or "super" or "meta" or "start" => "win",
        "control" => "ctrl",
        "context menu" or "application" => "apps",
        _ => key,
    };

    // Dangerous command text typed by a plan (or heard with an open microphone) is denied in any window, judged on this text and on
    // the whole line typed since the last Enter; a line too long to check is asked first.
    private static GateVerdict? CommandText(ActionRecord action, bool untrusted)
    {
        if (!untrusted && action.Origin != ActionOrigin.Wake) return null;
        bool enter = action.Kind == ActionKind.PressKeys && (action.Detail ?? action.Target).ToLowerInvariant()
            .Split(['+', ' '], StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } keys && keys[^1] is "enter" or "return";
        if (action.Kind != ActionKind.TypeText && !enter) return null;
        var rule = (action.Kind == ActionKind.TypeText ? CommandDenyList.Match(action.Detail) : null) ?? CommandDenyList.Match(action.Line);
        if (rule is not null) return Deny($"MoonLeap never types a dangerous command ({rule}).");
        return action.LineOverflow && action.Mode != ActMode.DryRun ? Confirm("The typed line is too long to check.") : null;
    }

    private static GateVerdict Keys(ActionRecord action)
    {
        var shown = action.Detail ?? action.Target;
        var parts = shown.ToLowerInvariant().Split(['+', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CanonicalKey).ToHashSet(StringComparer.Ordinal);
        if (parts.Count == 0) return Deny("The keys are missing, so nothing was pressed.");
        bool untrusted = IsUntrusted(action.Origin);
        if (untrusted && AgentNeverCombos.Any(combo => combo.Length == parts.Count && combo.All(parts.Contains)))
            return Deny($"MoonLeap's agent never presses {shown}.");
        if (IsConsoleTarget(action) && !parts.All(NavigationKeys.Contains))
        {
            if (untrusted) return Deny("MoonLeap's agent never presses keys in a terminal, console or the Run box.");
            if (action.Origin == ActionOrigin.Wake) return Confirm($"{shown} goes to a terminal.");
        }
        // Enter in a text box (a chat, a mail, a form) may send what is in it; address and search boxes only go somewhere.
        if (untrusted && parts.Contains("enter") && parts.All(p => p is "enter" or "ctrl")
            && action.Focus is null or "edit" && action.Mode != ActMode.DryRun)
            return Confirm("Enter may send what is in this text box.");
        if (parts.Contains("shift") && (parts.Contains("delete") || parts.Contains("del")))
            return action.Mode == ActMode.Background ? Deny("Shift+Delete deletes permanently.") : Confirm("Shift+Delete deletes permanently.");
        bool system = parts.Overlaps(WindowsKeys) || SystemCombos.Any(combo => combo.All(parts.Contains));
        if (!system) return Allow();
        return action.Mode == ActMode.Background
            ? Deny("System shortcuts are never pressed in Background mode.")
            : Confirm($"{shown} acts on Windows, not just the app.");
    }

    private static string ProcessName(string target)
    {
        var t = target.Trim();
        return t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t[..^4] : t;
    }

    // NFKC (fullwidth and styled letters become plain), drop format characters (zero-width space, joiners, bidi marks), lower case, and
    // keep only letters as word characters. Mixed is true when one word holds letters from more than one script.
    private static (string Words, bool Mixed) LabelWords(string text)
    {
        var flat = (text ?? "").Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(flat.Length);
        foreach (var c in flat)
        {
            var cat = char.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.Format) continue;
            bool word = char.IsLetter(c) || cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
            sb.Append(word ? char.ToLowerInvariant(c) : ' ');
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool mixed = words.Any(w => w.Select(Script).Distinct().Count() > 1);
        return (string.Join(' ', words), mixed);
    }

    // A rough script for a letter: enough to spot a Cyrillic or Greek look-alike inside a Latin word.
    private static int Script(char c) => c switch
    {
        < '\u0250' => 0,                     // Latin (basic and extended)
        >= '\u0370' and < '\u0400' => 1,    // Greek
        >= '\u0400' and < '\u0530' => 2,    // Cyrillic
        >= '\u0530' and < '\u0590' => 3,    // Armenian
        >= '\u1E00' and < '\u1F00' => 0,    // Latin extended additional
        >= '\u1F00' and < '\u2000' => 1,    // Greek extended
        _ => 4 + c / 0x80,
    };

    private static GateVerdict Allow() => new(Verdict.Allow, "");
    private static GateVerdict Confirm(string reason) => new(Verdict.Confirm, reason);
    private static GateVerdict Deny(string reason) => new(Verdict.Deny, reason);
}
