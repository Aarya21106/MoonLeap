using MoonLeap.Core.Safety;

namespace MoonLeap.Core.Tests;

public class SafetyGateTests
{
    private static GateVerdict Eval(ActionKind kind, string target, string? detail = null, ActionOrigin origin = ActionOrigin.Reflex,
        ActMode mode = ActMode.Drive, bool password = false, string? name = null) =>
        SafetyGate.Evaluate(new ActionRecord(kind, target, detail, origin, mode, password, name));

    // Fail closed

    [Fact]
    public void NullRecordIsDenied() => Assert.True(SafetyGate.Evaluate(null!).Denied);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    public void MissingTargetIsDenied(string target) => Assert.True(Eval(ActionKind.OpenApp, target).Denied);

    [Fact]
    public void NullTargetIsDenied() => Assert.True(Eval(ActionKind.OpenApp, null!).Denied);

    [Fact]
    public void UnknownKindIsDenied() => Assert.True(Eval((ActionKind)999, "notepad").Denied);

    [Fact]
    public void UnknownOriginIsDenied() => Assert.True(Eval(ActionKind.OpenApp, "notepad", origin: (ActionOrigin)99).Denied);

    [Fact]
    public void UnknownModeIsDenied() => Assert.True(Eval(ActionKind.OpenApp, "notepad", mode: (ActMode)99).Denied);

    // Password fields

    [Theory]
    [InlineData(ActionKind.TypeText, ActionOrigin.Reflex)]
    [InlineData(ActionKind.ReadField, ActionOrigin.Reflex)]
    [InlineData(ActionKind.Click, ActionOrigin.Reflex)]
    [InlineData(ActionKind.PressKeys, ActionOrigin.Reflex)]
    [InlineData(ActionKind.TypeText, ActionOrigin.Agent)]
    [InlineData(ActionKind.ReadField, ActionOrigin.Agent)]
    public void PasswordFieldsAreNeverTouched(ActionKind kind, ActionOrigin origin)
    {
        var v = Eval(kind, "Password", "ctrl+v", origin, password: true);
        Assert.True(v.Denied);
        Assert.Contains("password", v.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TypingIntoANormalFieldIsAllowed() => Assert.True(Eval(ActionKind.TypeText, "Search", "hello", ActionOrigin.Agent).Allowed);

    // Opening, windows, places, files

    [Theory]
    [InlineData(ActionKind.OpenApp)]
    [InlineData(ActionKind.WindowChange)]
    [InlineData(ActionKind.VirtualDesktop)]
    [InlineData(ActionKind.OpenPlace)]
    public void HarmlessReflexActionsAreAllowed(ActionKind kind) => Assert.True(Eval(kind, "notepad").Allowed);

    [Fact]
    public void ReflexMayCreateFiles() => Assert.True(Eval(ActionKind.CreateFileOrFolder, "notes.txt").Allowed);

    [Theory]
    [InlineData(ActionOrigin.Agent)]
    [InlineData(ActionOrigin.Skill)]
    [InlineData(ActionOrigin.Remote)]
    public void UntrustedOriginsAskBeforeCreatingFiles(ActionOrigin origin)
    {
        var v = Eval(ActionKind.CreateFileOrFolder, "notes.txt", origin: origin);
        Assert.True(v.NeedsConfirmation);
        Assert.Contains("notes.txt", v.Reason);
    }

    // Close and quit

    [Theory]
    [InlineData(ActionKind.CloseApp)]
    [InlineData(ActionKind.QuitApp)]
    public void ReflexClosesNormalApps(ActionKind kind) => Assert.True(Eval(kind, "notepad").Allowed);

    [Theory]
    [InlineData(ActionKind.CloseApp)]
    [InlineData(ActionKind.QuitApp)]
    public void AgentAsksBeforeClosingApps(ActionKind kind) => Assert.True(Eval(kind, "notepad", origin: ActionOrigin.Agent).NeedsConfirmation);

    [Theory]
    [InlineData(ActionKind.CloseApp, "explorer")]
    [InlineData(ActionKind.CloseApp, "explorer.exe")]
    [InlineData(ActionKind.CloseApp, "EXPLORER")]
    [InlineData(ActionKind.CloseApp, "dwm")]
    [InlineData(ActionKind.CloseApp, "lsass")]
    [InlineData(ActionKind.CloseApp, "MoonLeap.TrayHost")]
    [InlineData(ActionKind.CloseApp, "moonleap.trayhost.exe")]
    [InlineData(ActionKind.QuitApp, "Explorer.EXE")]
    [InlineData(ActionKind.QuitApp, "dwm")]
    public void ProtectedProcessesAreNeverClosed(ActionKind kind, string target)
    {
        Assert.True(Eval(kind, target).Denied);
        Assert.True(Eval(kind, target, origin: ActionOrigin.Agent).Denied);
    }

    [Fact]
    public void ClosingFileExplorerWindowsIsAllowed() =>
        Assert.True(Eval(ActionKind.CloseApp, "explorerwin:", name: "File Explorer").Allowed);

    // Force close and background processes

    [Theory]
    [InlineData(ActionKind.ForceClose, "notepad")]
    [InlineData(ActionKind.ForceClose, "Spotify")]
    [InlineData(ActionKind.EndBackground, "notepad")]
    [InlineData(ActionKind.EndBackground, "Spotify")]
    public void ForceEndingANormalAppAsks(ActionKind kind, string target)
    {
        Assert.True(Eval(kind, target).NeedsConfirmation);
        Assert.True(Eval(kind, target, origin: ActionOrigin.Agent).NeedsConfirmation);
    }

    [Theory]
    [InlineData(ActionKind.ForceClose, "explorer")]
    [InlineData(ActionKind.ForceClose, "explorerwin:")]
    [InlineData(ActionKind.ForceClose, "ExplorerWin:")]
    [InlineData(ActionKind.ForceClose, "node")]
    [InlineData(ActionKind.ForceClose, "git.exe")]
    [InlineData(ActionKind.ForceClose, "svchost")]
    [InlineData(ActionKind.EndBackground, "explorer")]
    [InlineData(ActionKind.EndBackground, "explorerwin:")]
    [InlineData(ActionKind.EndBackground, "node")]
    [InlineData(ActionKind.EndBackground, "git.exe")]
    [InlineData(ActionKind.EndBackground, "svchost")]
    public void WindowsAndSharedProcessesAreNeverForceEnded(ActionKind kind, string target) => Assert.True(Eval(kind, target).Denied);

    [Fact]
    public void ForceCloseDenialUsesTheFriendlyName()
    {
        var v = Eval(ActionKind.ForceClose, "explorerwin:", name: "File Explorer");
        Assert.True(v.Denied);
        Assert.Contains("File Explorer", v.Reason);
        Assert.DoesNotContain("explorerwin:", v.Reason);
    }

    [Fact]
    public void ForceCloseDenialFallsBackToTheTarget() => Assert.Contains("svchost", Eval(ActionKind.ForceClose, "svchost", name: " ").Reason);

    // Administrator close

    [Fact]
    public void AdministratorCloseOfANormalAppAsks() => Assert.True(Eval(ActionKind.CloseAsAdministrator, "notepad").NeedsConfirmation);

    [Theory]
    [InlineData("explorer")]
    [InlineData("explorer.exe")]
    [InlineData("lsass")]
    [InlineData("MoonLeap.TrayHost")]
    public void AdministratorCloseOfAProtectedProcessIsDenied(string target) => Assert.True(Eval(ActionKind.CloseAsAdministrator, target).Denied);

    // Deleting and reaching people

    [Theory]
    [InlineData(ActionOrigin.Reflex)]
    [InlineData(ActionOrigin.Agent)]
    [InlineData(ActionOrigin.Remote)]
    public void FilesAreNeverDeleted(ActionOrigin origin) => Assert.True(Eval(ActionKind.DeleteFile, "notes.txt", origin: origin).Denied);

    [Theory]
    [InlineData(ActionKind.SendMessage, ActionOrigin.Reflex)]
    [InlineData(ActionKind.SendMessage, ActionOrigin.Agent)]
    [InlineData(ActionKind.PlaceCall, ActionOrigin.Reflex)]
    [InlineData(ActionKind.PlaceCall, ActionOrigin.Agent)]
    public void ReachingPeopleAsksAndNamesThem(ActionKind kind, ActionOrigin origin)
    {
        var v = Eval(kind, "contact:123", origin: origin, name: "Mom");
        Assert.True(v.NeedsConfirmation);
        Assert.Contains("Mom", v.Reason);
    }

    // Keys

    [Theory]
    [InlineData(ActMode.Drive)]
    [InlineData(ActMode.Background)]
    public void OrdinaryShortcutsAreAllowed(ActMode mode) => Assert.True(Eval(ActionKind.PressKeys, "keyboard", "ctrl+s", mode: mode).Allowed);

    [Theory]
    [InlineData("shift+delete")]
    [InlineData("Shift + Del")]
    [InlineData("win+d")]
    [InlineData("ctrl+alt+del")]
    [InlineData("alt+space")]
    [InlineData("shift+f10")]
    [InlineData("apps")]
    [InlineData("ctrl+shift+enter")]
    [InlineData("alt+esc")]
    [InlineData("ctrl+alt+tab")]
    public void DangerousShortcutsAskInDriveAndAreDeniedInBackground(string keys)
    {
        Assert.True(Eval(ActionKind.PressKeys, "keyboard", keys, ActionOrigin.Agent, ActMode.Drive).NeedsConfirmation);
        Assert.True(Eval(ActionKind.PressKeys, "keyboard", keys, ActionOrigin.Agent, ActMode.Background).Denied);
    }

    [Theory]
    [InlineData("+")]
    [InlineData(" + ")]
    [InlineData("++")]
    public void MissingKeysAreDenied(string keys) => Assert.True(Eval(ActionKind.PressKeys, "keyboard", keys).Denied);

    [Fact]
    public void KeysFallBackToTheTarget() => Assert.True(Eval(ActionKind.PressKeys, "win+r", mode: ActMode.Background).Denied);

    // Clicks

    [Fact]
    public void ReflexClicksAreAllowed() => Assert.True(Eval(ActionKind.Click, "button", "Send").Allowed);

    [Theory]
    [InlineData("Send")]
    [InlineData("Place order")]
    [InlineData("Delete")]
    [InlineData("Sign in")]
    public void AgentAsksBeforeRiskyClicks(string label)
    {
        var v = Eval(ActionKind.Click, "button", label, ActionOrigin.Agent);
        Assert.True(v.NeedsConfirmation);
        Assert.Contains(label, v.Reason);
    }

    [Theory]
    [InlineData("Next")]
    [InlineData("Search")]
    [InlineData("Settings")]
    public void AgentMayClickHarmlessButtons(string label) => Assert.True(Eval(ActionKind.Click, "button", label, ActionOrigin.Agent).Allowed);

    [Fact]
    public void ClickWithoutDetailChecksTheName() =>
        Assert.True(Eval(ActionKind.Click, "btn42", origin: ActionOrigin.Skill, name: "Buy now").NeedsConfirmation);

    // Direct checks

    [Theory]
    [InlineData("Send", true)]
    [InlineData("SEND NOW", true)]
    [InlineData("Place order", true)]
    [InlineData("Check out", true)]
    [InlineData("sign-in", true)]
    [InlineData("Log_in", true)]
    [InlineData("Delete?", true)]
    [InlineData("\"Pay\"", true)]
    [InlineData("sending", false)]
    [InlineData("resend", false)]
    [InlineData("Postpone", false)]
    [InlineData("Sharepoint", false)]
    [InlineData("Recall", false)]
    [InlineData("Next", false)]
    [InlineData("Settings", false)]
    [InlineData("", false)]
    public void RiskyWordsMatchWholeWordsOnly(string label, bool expected) => Assert.Equal(expected, SafetyGate.IsRisky(label));

    [Theory]
    [InlineData("explorer", true)]
    [InlineData("explorer.exe", true)]
    [InlineData(" Explorer.EXE ", true)]
    [InlineData("dwm", true)]
    [InlineData("LSASS", true)]
    [InlineData("MoonLeap.TrayHost", true)]
    [InlineData("notepad", false)]
    [InlineData("Spotify", false)]
    [InlineData("node", false)]
    public void ProtectedProcesses(string target, bool expected) => Assert.Equal(expected, SafetyGate.IsProtected(target));

    [Theory]
    [InlineData("explorer", true)]
    [InlineData("explorerwin:", true)]
    [InlineData("node", true)]
    [InlineData("git.exe", true)]
    [InlineData("svchost", true)]
    [InlineData("notepad", false)]
    [InlineData("Spotify", false)]
    public void NeverForceEndTargets(string target, bool expected) => Assert.Equal(expected, SafetyGate.NeverForceEnd(target));

    // Verdict helpers

    [Theory]
    [InlineData(Verdict.Allow, true, false, false)]
    [InlineData(Verdict.Confirm, false, true, false)]
    [InlineData(Verdict.Deny, false, false, true)]
    public void VerdictHelpers(Verdict verdict, bool allowed, bool confirm, bool denied)
    {
        var v = new GateVerdict(verdict, "");
        Assert.Equal(allowed, v.Allowed);
        Assert.Equal(confirm, v.NeedsConfirmation);
        Assert.Equal(denied, v.Denied);
    }

    // C1: terminals, consoles and the Run box

    [Theory]
    [InlineData("ConsoleWindowClass", null, null)]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", null, null)]
    [InlineData("PseudoConsoleWindow", null, null)]
    [InlineData("#32770", null, "Run")]
    [InlineData(null, "WindowsTerminal", null)]
    [InlineData(null, "powershell", null)]
    [InlineData(null, "cmd.exe", null)]
    [InlineData(null, "regedit", null)]
    public void AgentNeverTypesOrPressesIntoATerminal(string? cls, string? process, string? title)
    {
        foreach (var origin in new[] { ActionOrigin.Agent, ActionOrigin.Skill, ActionOrigin.Remote })
        {
            Assert.True(SafetyGate.Evaluate(new(ActionKind.TypeText, "app", "del /s *", origin, WindowClass: cls, Process: process, WindowTitle: title)).Denied);
            foreach (var keys in new[] { "enter", "e", "x", "ctrl+v", "shift+insert" })
                Assert.True(SafetyGate.Evaluate(new(ActionKind.PressKeys, "app", keys, origin, WindowClass: cls, Process: process, WindowTitle: title)).Denied, keys);
            foreach (var keys in new[] { "up", "pagedown", "home", "end", "tab", "esc", "shift+tab" })
                Assert.True(SafetyGate.Evaluate(new(ActionKind.PressKeys, "app", keys, origin, WindowClass: cls, Process: process, WindowTitle: title)).Allowed, keys);
        }
    }

    [Fact]
    public void AgentNeverTypesIntoAConsoleNamedByTheTarget() =>
        Assert.True(Eval(ActionKind.TypeText, "pwsh", "rm -r ~", ActionOrigin.Agent).Denied);

    [Fact]
    public void ADialogNotTitledRunIsNotAConsole() =>
        Assert.True(SafetyGate.Evaluate(new(ActionKind.TypeText, "notepad", "hi", ActionOrigin.Agent, WindowClass: "#32770", WindowTitle: "Save As")).Allowed);

    [Fact]
    public void TheUserMayTypeIntoATerminal() =>
        Assert.True(SafetyGate.Evaluate(new(ActionKind.TypeText, "app", "dir", ActionOrigin.Reflex, WindowClass: "ConsoleWindowClass")).Allowed);

    [Fact]
    public void WakeWordTypingIntoATerminalAsks()
    {
        Assert.True(SafetyGate.Evaluate(new(ActionKind.TypeText, "app", "dir", ActionOrigin.Wake, WindowClass: "ConsoleWindowClass")).NeedsConfirmation);
        Assert.True(SafetyGate.Evaluate(new(ActionKind.PressKeys, "app", "enter", ActionOrigin.Wake, Process: "cmd")).NeedsConfirmation);
        Assert.True(SafetyGate.Evaluate(new(ActionKind.PressKeys, "app", "win+r", ActionOrigin.Wake)).NeedsConfirmation);
        Assert.True(SafetyGate.Evaluate(new(ActionKind.TypeText, "notepad", "hi", ActionOrigin.Wake)).Allowed);
    }

    [Theory]
    [InlineData("terminal", null)]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Terminal")]
    [InlineData("C:\\Windows\\System32\\cmd.exe", "Command Prompt")]
    [InlineData("powershell", null)]
    [InlineData("wt", null)]
    [InlineData("run", null)]
    [InlineData("regedit.exe", "Registry Editor")]
    [InlineData("gpedit.msc", "Local Group Policy Editor")]
    [InlineData("services.msc", "Services")]
    [InlineData("taskschd.msc", "Task Scheduler")]
    [InlineData("netplwiz.exe", "User Accounts")]
    [InlineData("msconfig.exe", "System Configuration")]
    [InlineData("certmgr.msc", "Certificates")]
    [InlineData("control.exe", "Credential Manager")]
    [InlineData("rundll32.exe", "Environment Variables")]
    [InlineData("explorer.exe", "Startup Folder")]
    [InlineData("mstsc.exe", "Remote Desktop Connection")]
    [InlineData("mmc.exe", null)]
    [InlineData("C:\\Program Files\\Git\\git-bash.exe", "Git Bash")]
    public void AgentNeverOpensShellsOrAdminTools(string target, string? name)
    {
        Assert.True(Eval(ActionKind.OpenApp, target, origin: ActionOrigin.Agent, name: name).Denied);
        Assert.True(Eval(ActionKind.OpenPlace, target, origin: ActionOrigin.Remote, name: name).Denied);
        Assert.True(Eval(ActionKind.OpenApp, target, name: name).Allowed); // the user's own words still open it
        Assert.True(Eval(ActionKind.OpenApp, target, origin: ActionOrigin.Wake, name: name).NeedsConfirmation);
    }

    [Theory]
    [InlineData("notepad", "Notepad")]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("ms-settings:display", "Display Settings")]
    public void EveryOtherAgentOpenAsks(string target, string name)
    {
        var v = Eval(ActionKind.OpenApp, target, origin: ActionOrigin.Agent, name: name);
        Assert.True(v.NeedsConfirmation);
        Assert.True(Eval(ActionKind.OpenApp, target, origin: ActionOrigin.Wake, name: name).Allowed);
    }

    [Theory]
    [InlineData("Temple Run")]
    [InlineData("Spotify")]
    public void RunIsOnlyTheRunBoxWhenItIsTheWholeName(string name) => Assert.False(SafetyGate.IsShellOrAdminTool(name));

    // M1: shortcuts an agent never presses

    [Theory]
    [InlineData("win+r")]
    [InlineData("win+x")]
    [InlineData("win+e")]
    [InlineData("ctrl+esc")]
    [InlineData("ctrl+escape")]
    [InlineData("win")]
    [InlineData("windows")]
    [InlineData("ctrl+shift+esc")]
    [InlineData("alt+f4")]
    public void AgentNeverPressesWindowsLaunchers(string keys)
    {
        Assert.True(Eval(ActionKind.PressKeys, "keyboard", keys, ActionOrigin.Agent, ActMode.Drive).Denied);
        Assert.True(Eval(ActionKind.PressKeys, "keyboard", keys, ActionOrigin.Reflex, ActMode.Drive).NeedsConfirmation);
    }

    // Enter in a text box may send

    [Theory]
    [InlineData("enter", "edit", true)]
    [InlineData("ctrl+enter", "edit", true)]
    [InlineData("enter", null, true)]
    [InlineData("enter", "address", false)]
    [InlineData("enter", "search", false)]
    [InlineData("enter", "other", false)]
    [InlineData("tab", "edit", false)]
    public void AgentEnterInATextBoxAsks(string keys, string? focus, bool asks)
    {
        var v = SafetyGate.Evaluate(new(ActionKind.PressKeys, "chrome", keys, ActionOrigin.Agent, Focus: focus));
        Assert.Equal(asks, v.NeedsConfirmation);
        Assert.Equal(!asks, v.Allowed);
        Assert.True(SafetyGate.Evaluate(new(ActionKind.PressKeys, "chrome", keys, ActionOrigin.Reflex, Focus: focus)).Allowed);
    }

    // Dialogs whose OK deletes, sends, pays or removes

    [Theory]
    [InlineData("OK", "Delete 3 files? Are you sure you want to move these files to the Recycle Bin?", true)]
    [InlineData("Yes", "Send this message to 12 people?", true)]
    [InlineData("OK", "Remove the selected account?", true)]
    [InlineData("OK", "Pay ₹500 now?", true)]
    [InlineData("Cancel", "Delete 3 files?", false)]
    [InlineData("No", "Delete 3 files?", false)]
    [InlineData("Close", "Send this message?", false)]
    [InlineData("OK", "The file was saved.", false)]
    [InlineData("OK", "அழி இந்த கோப்பு?", true)]
    public void AgentClicksInRiskyDialogsAsk(string label, string dialog, bool asks)
    {
        var v = SafetyGate.Evaluate(new(ActionKind.Click, "explorer", label, ActionOrigin.Agent, Context: dialog));
        Assert.Equal(asks, v.NeedsConfirmation);
    }

    // H1: risky labels can not be disguised

    [Theory]
    [InlineData("Se\u200Bnd")]
    [InlineData("S\u200De\u2060nd")]
    [InlineData("\u0405\u0435nd")] // Cyrillic Ѕ and е in a Latin word
    [InlineData("Send→")]
    [InlineData("Send/Pay")]
    [InlineData("ＳＥＮＤ")] // fullwidth
    [InlineData("Run anyway")]
    [InlineData("More info")]
    [InlineData("Keep")]
    [InlineData("Open file")]
    [InlineData("Enable Content")]
    [InlineData("Yes")]
    [InlineData("Continue")]
    [InlineData("Trust")]
    [InlineData("End task")]
    [InlineData("Download")]
    [InlineData("Uninstall")]
    [InlineData("Submit")]
    [InlineData("Log in")]
    [InlineData("Anuppu")]
    [InlineData("anupu")]
    [InlineData("Azhi")]
    [InlineData("delete pannu")]
    [InlineData("pay pannu")]
    [InlineData("Vaangu")]
    [InlineData("அனுப்பு")]
    [InlineData("அழி")]
    [InlineData("வாங்கு")]
    public void DisguisedAndNewRiskyLabelsAsk(string label)
    {
        Assert.True(SafetyGate.IsRisky(label), label);
        Assert.True(Eval(ActionKind.Click, "button", label, ActionOrigin.Agent).NeedsConfirmation, label);
    }

    [Theory]
    [InlineData("Отправить")] // all Cyrillic: one script, not a disguise
    [InlineData("Running total")]
    [InlineData("Keyboard")]
    public void SingleScriptHarmlessLabelsStayAllowed(string label) => Assert.False(SafetyGate.IsRisky(label));

    // A one-line rewrite of the user's own words opens plain apps and sites without asking; everything else stays guarded.

    [Theory]
    [InlineData("notepad", "Notepad")]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("https://youtube.com", "YouTube")]
    public void RewriteOpensPlainAppsAndSitesWithoutAsking(string target, string name) =>
        Assert.True(Eval(ActionKind.OpenApp, target, origin: ActionOrigin.Rewrite, name: name).Allowed);

    [Fact]
    public void RewriteStaysGuardedForShellsAndRiskyActions()
    {
        Assert.True(Eval(ActionKind.OpenApp, "wt", origin: ActionOrigin.Rewrite, name: "Terminal").Denied);
        Assert.True(Eval(ActionKind.OpenPlace, "services.msc", origin: ActionOrigin.Rewrite, name: "Services").Denied);
        Assert.True(Eval(ActionKind.CloseApp, "notepad", origin: ActionOrigin.Rewrite).NeedsConfirmation);
        Assert.True(Eval(ActionKind.ForceClose, "notepad", origin: ActionOrigin.Rewrite).NeedsConfirmation);
        Assert.True(Eval(ActionKind.SendMessage, "Mom", origin: ActionOrigin.Rewrite).NeedsConfirmation);
        Assert.True(Eval(ActionKind.DeleteFile, "a.txt", origin: ActionOrigin.Rewrite).Denied);
        Assert.True(Eval(ActionKind.OpenApp, "notepad", origin: ActionOrigin.Agent, name: "Notepad").NeedsConfirmation); // agent loop still asks
    }
}
