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
public enum ActionOrigin { Reflex, Agent, Skill, Remote }

/// <summary>How an agent acts: only pointing (DryRun), with the real mouse and keyboard (Drive), or through UI Automation with the pointer still (Background).</summary>
public enum ActMode { DryRun, Drive, Background }

public enum Verdict { Deny, Confirm, Allow }

/// <param name="Kind">What is about to happen.</param>
/// <param name="Target">The app id, process name, contact, file or element label the action is aimed at.</param>
/// <param name="Detail">Extra words for the check: the keys for <see cref="ActionKind.PressKeys"/>, the text for TypeText, the label of a clicked element.</param>
/// <param name="TargetIsPassword">The element is a password or other secret field.</param>
/// <param name="Name">The friendly name used in messages ("File Explorer" for the id "explorerwin:"); the target when null.</param>
public sealed record ActionRecord(
    ActionKind Kind,
    string Target,
    string? Detail = null,
    ActionOrigin Origin = ActionOrigin.Reflex,
    ActMode Mode = ActMode.Drive,
    bool TargetIsPassword = false,
    string? Name = null)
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
    private static readonly string[] RiskyWords =
    [
        "send", "pay", "buy", "purchase", "order", "checkout", "check out", "place order", "subscribe", "donate", "transfer",
        "delete", "remove", "erase", "discard", "uninstall", "format", "reset", "submit", "post", "publish", "share", "sign in",
        "log in", "login", "sign out", "confirm", "accept", "agree", "install", "allow", "grant", "approve", "call",
    ];

    // Shortcuts that act on Windows itself rather than the app in front. Never pressed in Background mode, always asked otherwise.
    private static readonly HashSet<string> WindowsKeys = new(StringComparer.Ordinal) { "win", "lwin", "rwin", "windows", "super", "meta" };
    private static readonly string[][] SystemCombos =
        [["ctrl", "alt", "del"], ["ctrl", "alt", "delete"], ["ctrl", "shift", "esc"], ["ctrl", "shift", "escape"], ["alt", "f4"], ["alt", "tab"]];

    public static GateVerdict Evaluate(ActionRecord action)
    {
        if (action is null || string.IsNullOrWhiteSpace(action.Target) || !Enum.IsDefined(action.Kind)
            || !Enum.IsDefined(action.Origin) || !Enum.IsDefined(action.Mode))
            return Deny("The action is incomplete, so it was not run.");

        if (action.TargetIsPassword && action.Kind is ActionKind.TypeText or ActionKind.ReadField or ActionKind.Click or ActionKind.PressKeys)
            return Deny("MoonLeap never reads or types into password fields.");

        var untrusted = action.Origin != ActionOrigin.Reflex;
        var name = action.Shown;
        return action.Kind switch
        {
            ActionKind.OpenApp or ActionKind.WindowChange or ActionKind.VirtualDesktop or ActionKind.OpenPlace => Allow(),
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
            ActionKind.ReadField or ActionKind.TypeText => Allow(),
            ActionKind.PressKeys => Keys(action),
            ActionKind.Click => untrusted && IsRisky(action.Detail ?? name) ? Confirm($"\"{action.Detail ?? name}\" may send, pay, delete or sign in.") : Allow(),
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

    /// <summary>True when the words name an action that sends, pays, deletes, publishes or signs in.</summary>
    public static bool IsRisky(string label)
    {
        var words = " " + Normalize(label) + " ";
        return RiskyWords.Any(w => words.Contains(" " + w + " ", StringComparison.Ordinal));
    }

    /// <summary>Force closing would end Windows itself, the File Explorer shell, or a program other apps share.</summary>
    public static bool NeverForceEnd(string target) =>
        IsProtected(target) || string.Equals(target.Trim(), ExplorerWindowsId, StringComparison.OrdinalIgnoreCase) || SharedProcesses.IsShared(ProcessName(target));

    private static GateVerdict Keys(ActionRecord action)
    {
        var shown = action.Detail ?? action.Target;
        var parts = shown.ToLowerInvariant().Split(['+', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        if (parts.Count == 0) return Deny("The keys are missing, so nothing was pressed.");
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

    private static string Normalize(string text) =>
        string.Join(' ', text.ToLowerInvariant().Split([' ', '\t', '\r', '\n', '_', '-', '.', ',', ':', '!', '?', '"', '\''], StringSplitOptions.RemoveEmptyEntries));

    private static GateVerdict Allow() => new(Verdict.Allow, "");
    private static GateVerdict Confirm(string reason) => new(Verdict.Confirm, reason);
    private static GateVerdict Deny(string reason) => new(Verdict.Deny, reason);
}
