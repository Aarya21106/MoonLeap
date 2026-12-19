namespace MoonLeap.Core.Nlu;

/// <summary>One thing MoonLeap can do, described for people to browse and search.</summary>
/// <param name="Feature">The switch on the Commands page that controls it (<see cref="CommandFeature"/>).</param>
/// <param name="Aliases">Other names that work when spoken.</param>
/// <param name="Keywords">Extra words only used for search, such as "crash" for the Reliability Monitor.</param>
public sealed record CatalogEntry(
    string Group, string Title, string Description,
    IReadOnlyList<string> Examples, IReadOnlyList<string> Aliases, IReadOnlyList<string> Keywords,
    CommandFeature Feature);

public enum CommandFeature { OpenApps, CloseApps, ForceClose, WindowControl, VirtualDesktops, ChromeSearch, WhatsApp, SystemSettings, Files, Always }

/// <summary>Everything MoonLeap supports. Windows tools and settings pages come straight from <see cref="SystemSettings.All"/>, so the list can never drift from what really works.</summary>
public static partial class CommandCatalog
{
    public const string GroupApps = "Apps";
    public const string GroupWindows = "Windows & desktops";
    public const string GroupFiles = "Files & folders";
    public const string GroupWeb = "Web & messaging";
    public const string GroupTools = "Windows tools";
    public const string GroupPages = "Settings pages";
    public const string GroupSecurity = "Windows Security";
    public const string GroupAnswers = "Answers";
    public const string GroupBrowser = "Browser";
    public const string GroupEditing = "Editing";
    public const string GroupScreen = "Screen questions";
    public const string GroupAgent = "Agent tasks";

    public static readonly IReadOnlyList<string> Groups = [GroupApps, GroupWindows, GroupFiles, GroupBrowser, GroupEditing, GroupWeb, GroupScreen, GroupAgent, GroupTools, GroupPages, GroupSecurity, GroupAnswers];

    private static readonly string[] None = [];

    private static CatalogEntry E(string group, string title, string description, string[] examples, CommandFeature feature, string[]? aliases = null, string[]? keywords = null) =>
        new(group, title, description, examples, aliases ?? None, keywords ?? None, feature);

    private static List<CatalogEntry> Build()
    {
        List<CatalogEntry> list =
        [
            E(GroupApps, "Open an app", "Starts an app, or brings it to the front if it is already running. Close-sounding names are matched by how they sound, so “open Spotifi” still works.",
                ["open Spotify", "launch VS Code", "start Notepad", "switch to Chrome"], CommandFeature.OpenApps,
                ["launch", "start", "run", "fire up", "bring up", "switch to"], ["program", "application", "software", "run"]),
            E(GroupApps, "Music controls", "Presses the media keys, so it works with Spotify, YouTube in the browser and most players. Windows has one play/pause key, so “play” and “pause” both toggle.",
                ["pause the music", "next song", "previous song", "play some music", "turn it up", "mute"], CommandFeature.Always,
                ["skip", "resume", "louder", "quieter", "volume up", "volume down"], ["media", "song", "track", "spotify", "audio", "sound"]),
            E(GroupApps, "Play a song", "Finds the song in Spotify and plays the best match (on YouTube it opens the results, or when Spotify is not installed). Say the artist too if there are several songs with that name. An installed game or app with that name is opened instead.",
                ["play Believer on Spotify", "open Spotify and play Believer", "play lofi beats on YouTube"], CommandFeature.Always,
                null, ["music", "song", "spotify", "youtube", "listen"]),
            E(GroupWeb, "Dictate anywhere", "Hold Right Alt, speak, and let go: the words are typed where your cursor is. Or hold Ctrl+Win and say “type …”. Say “new line”, “comma”, “full stop”; “send it” presses Enter and “scratch that” removes what was just typed. Never types into password boxes.",
                ["type I'll be there in five minutes", "dictate hello comma how are you", "send it", "scratch that"], CommandFeature.Always,
                ["type", "dictate", "write"], ["dictation", "voice typing", "speech to text", "keyboard", "right alt"]),
            E(GroupApps, "Close an app", "Asks the app to close, so it can still ask you to save.",
                ["close Chrome", "quit Spotify", "exit Notepad", "shut down Cursor"], CommandFeature.CloseApps,
                ["quit", "exit", "shut down", "stop", "end"], ["kill", "terminate", "program", "application"]),
            E(GroupApps, "Close every window of a kind", "Closes all matching apps at once, for example every browser.",
                ["close all browsers", "close all Chrome windows"], CommandFeature.CloseApps, null, ["everything", "all windows", "many"]),
            E(GroupApps, "Force close an app", "Ends the app immediately, so unsaved work is lost. MoonLeap always asks you to confirm.",
                ["force close Notepad", "kill Chrome", "terminate Cursor"], CommandFeature.ForceClose,
                ["force quit", "kill", "terminate"], ["frozen", "stuck", "not responding", "hung", "crash"]),

            E(GroupWindows, "Maximize or full screen", "Maximize fills the screen above the taskbar. Full screen uses the app's own full screen (F11 in browsers) and maximizes everything else. Say “open Chrome full screen” to do it as it opens.",
                ["maximize Chrome", "make Spotify full screen", "open Chrome full screen", "make it bigger"], CommandFeature.WindowControl,
                ["maximise", "fullscreen", "full screen", "enlarge", "expand"], ["big", "bigger", "fill the screen"]),
            E(GroupWindows, "Minimize or hide", "Sends the window to the taskbar. “Hide” is the same as “minimize”, so the taskbar button always brings it back.",
                ["minimize Chrome", "hide Spotify", "send Chrome to the taskbar", "get this out of the way"], CommandFeature.WindowControl,
                ["minimise", "hide", "park"], ["small", "smaller", "taskbar", "away", "out of the way"]),
            E(GroupWindows, "Restore a window", "Brings a minimized window back, or returns a maximized one to its normal size.",
                ["restore Chrome", "bring Chrome back", "exit full screen", "restore down"], CommandFeature.WindowControl, null, ["unminimize", "unmaximize", "unhide", "windowed mode", "normal size"]),
            E(GroupWindows, "Show desktop", "Minimizes every window. Say it again and they come back. “Show Chrome” is not used for this: it is ambiguous, so it is left alone.",
                ["show desktop", "minimize everything", "hide all the windows"], CommandFeature.WindowControl, null, ["clear the screen", "desktop"]),
            E(GroupWindows, "New desktop", "Creates a virtual desktop and switches to it.",
                ["new desktop", "another desktop", "give me a new desktop"], CommandFeature.VirtualDesktops, null, ["virtual", "workspace", "space", "task view", "add", "fresh", "blank"]),
            E(GroupWindows, "Switch desktop", "Goes straight to a desktop by number, or to the next or previous one.",
                ["go to desktop 2", "second desktop", "last desktop", "next desktop", "other desktop"], CommandFeature.VirtualDesktops, null, ["virtual", "workspace", "space", "task view", "left", "right"]),
            E(GroupWindows, "Move an app to a desktop", "Moves every window of an app to a desktop and switches there. “This” means the window in front.",
                ["move Chrome to desktop 2", "send Spotify to a new desktop", "Chrome to desktop 2", "throw this on the other desktop"], CommandFeature.VirtualDesktops, ["send", "throw", "stick", "shift"], ["virtual", "workspace"]),
            E(GroupWindows, "Open an app on a desktop", "Opens the app and puts its window on that desktop. If the app is already open, its window is moved instead of starting a second copy.",
                ["open Notepad on desktop 2", "put Notepad on desktop 2", "run Notepad on a new desktop"], CommandFeature.VirtualDesktops, ["run", "put"], ["virtual", "workspace"]),
            E(GroupWindows, "Close a desktop", "Removes a desktop. Its windows move to a neighbouring desktop and nothing is closed. “Close desktop” alone is not used, because it could mean an app.",
                ["close this desktop", "close desktop 2", "close the last desktop"], CommandFeature.VirtualDesktops, ["remove", "delete"], ["get rid of", "drop"]),

            E(GroupFiles, "Open a folder", "Opens a known place or the folder in front. An Explorer window that is already showing it is brought forward. “Open desktop”, “open pictures” and “open file explorer” keep their usual meaning; say “the desktop folder” or “my pictures” for the folder.",
                ["open downloads", "open my documents", "open the pictures folder", "open recycle bin", "open this pc", "open the invoices folder in downloads"], CommandFeature.Files,
                ["go to", "show"], ["folder", "directory", "explorer", "location", "recent", "quick access"]),
            E(GroupFiles, "Terminal in a folder", "Opens Windows Terminal, PowerShell or Command Prompt in the folder in front, a place you name, or the folder of the selected file.",
                ["open in terminal", "powershell here", "open downloads in terminal", "open this folder in command prompt"], CommandFeature.Files,
                ["powershell here", "terminal here", "cmd here"], ["shell", "console", "command line", "cd"]),
            E(GroupFiles, "Open a folder or file in an app", "Starts the app with the path, in that folder. Visual Studio Code opens the folder; Notepad opens the file. Executable files are shown in Explorer, not run.",
                ["open this folder in vs code", "open downloads in code", "open the selected file in notepad"], CommandFeature.Files, null, ["editor", "with", "open with"]),
            E(GroupFiles, "Create a folder or file", "Makes it in the folder in front or the place you name, then selects it in Explorer. Nothing is replaced: if the name exists, it is just shown. Say “dot” for a full stop.",
                ["create a folder called invoices", "new folder photos in downloads", "create a file called notes dot txt", "new folder"], CommandFeature.Files,
                ["new folder", "new file", "make a folder"], ["mkdir", "directory", "text file", "touch", "add"]),
            E(GroupFiles, "Copy a path", "Puts the full path of the folder in front, a place, or the selected file on the clipboard.",
                ["copy this path", "copy the downloads path", "copy the path of the selected file"], CommandFeature.Files, ["copy path"], ["clipboard", "location", "address"]),

            E(GroupWeb, "Search in Chrome", "Opens Chrome with a Google search for what you said.",
                ["search Chrome for best mechanical keyboard", "google weather in Pune", "look up cats on Chrome", "open Chrome and search for YouTube"], CommandFeature.ChromeSearch,
                ["google", "look up"], ["web", "internet", "browser", "find online"]),
            E(GroupWeb, "WhatsApp: message a contact", "Opens the chat. If you did not say the words, MoonLeap asks for them, types them, then asks “send this message to …?” and sends on yes or Y.",
                ["send a message to Mom", "message Rahul on WhatsApp I'll be late", "send a message to Mom, tell her I'm late"], CommandFeature.WhatsApp,
                null, ["text", "chat", "send", "sms", "contact"]),
            E(GroupWeb, "WhatsApp: open a chat", "Opens the conversation with a saved contact. Contacts live in contacts.json (Privacy & data).",
                ["open WhatsApp chat with Mom", "message Rahul on WhatsApp"], CommandFeature.WhatsApp, null, ["text", "contact", "conversation"]),
            E(GroupWeb, "WhatsApp: call a contact", "Opens the chat and asks “call …?”. The call starts only when you say yes or press Y. Say “video call” for video. Needs a saved contact.",
                ["call Mom", "video call Julian Class", "call Rahul on WhatsApp"], CommandFeature.WhatsApp, null, ["ring", "phone", "dial", "voice call"]),
            E(GroupWeb, "WhatsApp: open or draft to a group", "Finds a group by name in WhatsApp's chat search and opens it. With a message, the text is typed and MoonLeap asks before sending it.",
                ["open the family group", "message the college group on WhatsApp see you at 5"], CommandFeature.WhatsApp, null, ["group", "chat", "text"]),
            E(GroupWeb, "WhatsApp: search", "Runs a search inside WhatsApp.",
                ["search WhatsApp for invoice", "find invoice on WhatsApp"], CommandFeature.WhatsApp, null, ["find"]),

            E(GroupAnswers, "Answer yes or no", "When MoonLeap asks something like “Close Cursor?”, answer out loud or press Y or N. Turn voice answers off on the Commands page.",
                ["yes", "no"], CommandFeature.Always, ["yes", "no", "cancel"], ["confirm", "question", "reply"]),
        ];

        foreach (var t in SystemSettings.All)
        {
            var group = t.FileName.StartsWith("ms-settings:", StringComparison.Ordinal) ? GroupPages
                : t.FileName.StartsWith("windowsdefender:", StringComparison.Ordinal) && t.Name != "Windows Security" ? GroupSecurity
                : GroupTools;
            if (t.Name is "Settings" or "Windows Security") group = GroupTools;
            var say = t.Aliases.Length > 0 ? t.Aliases[0] : t.Name.ToLowerInvariant();
            var description = Descriptions.TryGetValue(t.Name, out var d) ? d
                : group == GroupPages ? $"Opens {t.Name} in Windows Settings."
                : group == GroupSecurity ? $"Opens {t.Name} in Windows Security."
                : $"Opens {t.Name}.";
            list.Add(new CatalogEntry(group, t.Name, description, [$"open {say}", $"close {say}"], t.Aliases, Keywords.TryGetValue(t.Name, out var k) ? k : None, CommandFeature.SystemSettings));
        }
        AddGuideEntries(list); // browser, editing, screen questions and agent tasks: CommandCatalog.Guide.cs
        return list;
    }

    private static readonly Dictionary<string, string> Descriptions = new()
    {
        ["Task Scheduler"] = "Tasks that run on a schedule or at sign-in.",
        ["Reliability Monitor"] = "A crash timeline: which app or driver failed, and when.",
        ["Performance Options"] = "Visual effects and virtual memory (the Change button on its Advanced tab).",
        ["Windows Features"] = "Turn Windows features on or off: WSL, Hyper-V, Sandbox, .NET, SMB. Asks for administrator.",
        ["File Explorer Options"] = "Show hidden files and file name extensions (View tab).",
        ["Indexing Options"] = "Which folders Windows Search indexes. The fix when search cannot find a file.",
        ["Credential Manager"] = "Saved Windows and web passwords.",
        ["Remote Desktop Connection"] = "Connect from this PC to another one. Turning incoming connections on is “Remote Desktop Settings”.",
        ["System Restore"] = "Opens the restore wizard. Nothing is restored until you finish it.",
        ["System Protection"] = "Create a restore point. Closing it closes any System Properties window.",
        ["Windows Firewall Advanced"] = "Inbound and outbound firewall rules. “Firewall” is the simple control panel.",
        ["Local Group Policy Editor"] = "Windows policy editor. Pro and Enterprise only.",
        ["User Accounts"] = "The old dialog with “Users must enter a user name and password to use this computer”.",
        ["Local Users and Groups"] = "The user and group list. Pro and Enterprise only.",
        ["Registry Editor"] = "Opens regedit. Opening it changes nothing.",
        ["Recording Devices"] = "The Sound window on the Recording tab: microphone list, levels and default device.",
        ["Mouse Properties"] = "Pointer speed and “Enhance pointer precision”.",
        ["DirectX Diagnostic Tool"] = "Which GPU, sound device and drivers Windows sees. Takes a few seconds to fill in.",
        ["System Configuration"] = "Safe boot and the boot menu (msconfig).",
        ["BitLocker Drive Encryption"] = "Drive-by-drive encryption. Pro and Enterprise.",
        ["Certificates"] = "Certificates for the current user.",
        ["Startup Folder"] = "The real folder holding startup shortcuts. Closing it closes any folder window titled Startup.",
        ["ClearType Text Tuner"] = "Fix blurry text on a screen.",
        ["Character Map"] = "Find and copy special characters.",
        ["Optimize Drives"] = "Defragment and trim drives.",
        ["Desktop Icon Settings"] = "Show This PC, Recycle Bin and other desktop icons.",
        ["Advanced Display Settings"] = "Refresh rate selector.",
        ["Volume Mixer"] = "Per-app volume and which output device each app uses.",
        ["Graphics Settings"] = "Choose which GPU each app uses.",
        ["Known Networks"] = "The list where you forget a Wi-Fi network.",
        ["Mobile Hotspot"] = "Share this PC's connection over Wi-Fi.",
        ["Advanced Sharing Settings"] = "Network discovery and file sharing.",
        ["Sign-in Options"] = "PIN, password and Windows Hello.",
        ["Developer Settings"] = "Developer Mode and the taskbar End Task switch.",
        ["Optional Features"] = "OpenSSH, fonts and other add-on features. “Windows Features” is the older checklist.",
        ["System Components"] = "Inbox pieces of Windows that no longer appear under Installed apps.",
        ["Storage Recommendations"] = "Cleanup suggestions under Storage.",
        ["Delivery Optimization"] = "Whether Windows uses your connection to upload updates to other PCs.",
        ["Uninstall Updates"] = "Remove a bad update.",
        ["Optional Driver Updates"] = "Driver updates Windows has not installed by itself.",
        ["Recovery Settings"] = "Reset this PC and Advanced startup. Opening the page does not reset anything.",
        ["Region Formats"] = "Date, time and currency patterns.",
        ["Text Size"] = "Make text bigger (Accessibility).",
        ["Clipboard Settings"] = "Turn clipboard history on. The history panel itself is Win+V.",
        ["Remote Desktop Settings"] = "Allow incoming Remote Desktop connections.",
        ["Do Not Disturb"] = "Silence notifications (the old Focus assist).",
        ["Game Captures"] = "Where background recording is switched off.",
        ["Speech Settings"] = "Speech language for voice features.",
        ["Recall Settings"] = "The Recall switch.",
        ["Security Exclusions"] = "Files and folders Windows Security skips. Explains a build or script being blocked.",
        ["Core Isolation"] = "Memory integrity.",
        ["Ransomware Protection"] = "Controlled folder access.",
        ["Protection History"] = "What Windows Security blocked or quarantined.",
        ["Windows Security"] = "Opens the Windows Security home page.",
        ["Environment Variables"] = "Edit PATH and other variables.",
    };

    // Words people use that never appear in the names.
    private static readonly Dictionary<string, string[]> Keywords = new()
    {
        ["Task Scheduler"] = ["cron", "automate", "schedule"],
        ["Reliability Monitor"] = ["crash", "crashes", "blue screen", "failed", "stability", "history", "bsod"],
        ["Performance Options"] = ["slow", "ram", "pagefile", "page file", "animations"],
        ["Windows Features"] = ["wsl", "hyper-v", "sandbox", "dotnet", "smb", "linux", "virtualization"],
        ["File Explorer Options"] = ["hidden", "extension", "extensions", "folder view"],
        ["Indexing Options"] = ["search", "find files", "index"],
        ["Credential Manager"] = ["password", "passwords", "login", "saved"],
        ["System Restore"] = ["undo", "rollback", "recover"],
        ["System Protection"] = ["backup", "snapshot"],
        ["Windows Firewall Advanced"] = ["port", "ports", "block", "allow"],
        ["Windows Firewall"] = ["block", "allow", "network security"],
        ["User Accounts"] = ["autologin", "sign in", "password prompt", "skip password"],
        ["Registry Editor"] = ["regedit", "hive", "keys"],
        ["Recording Devices"] = ["microphone", "mic", "input", "headset"],
        ["Sound Control Panel"] = ["speaker", "speakers", "audio", "output", "headphones"],
        ["Sound Settings"] = ["audio", "speaker", "speakers", "headphones", "output"],
        ["Mouse Properties"] = ["cursor", "pointer", "acceleration", "dpi"],
        ["DirectX Diagnostic Tool"] = ["gpu", "graphics card", "driver", "specs", "hardware"],
        ["System Information"] = ["specs", "hardware", "bios", "cpu"],
        ["System Configuration"] = ["boot", "safe mode", "startup"],
        ["Startup Folder"] = ["autostart", "run at login"],
        ["Startup Apps"] = ["autostart", "boot", "login", "slow boot"],
        ["ClearType Text Tuner"] = ["blurry", "fuzzy", "font", "sharp"],
        ["Optimize Drives"] = ["ssd", "trim", "disk", "slow disk"],
        ["Wi-Fi Settings"] = ["internet", "wireless", "connect", "network"],
        ["Network Settings"] = ["internet", "connection", "ethernet", "wifi"],
        ["Known Networks"] = ["forget", "saved", "password", "wifi"],
        ["Mobile Hotspot"] = ["tether", "share internet", "wifi"],
        ["VPN Settings"] = ["tailscale", "private network", "tunnel"],
        ["Proxy Settings"] = ["proxy", "corporate"],
        ["Display Settings"] = ["monitor", "screen", "brightness", "scale", "scaling", "orientation", "resolution"],
        ["Advanced Display Settings"] = ["hz", "144", "60", "monitor", "fps"],
        ["Night Light"] = ["blue light", "eye strain", "warm", "evening"],
        ["HDR Settings"] = ["high dynamic range", "colors", "monitor"],
        ["Graphics Settings"] = ["gpu", "nvidia", "amd", "game performance"],
        ["Volume Mixer"] = ["per app", "louder", "quieter", "mute app"],
        ["Bluetooth Settings"] = ["pair", "headphones", "devices", "wireless"],
        ["Windows Update"] = ["upgrade", "patch", "patches", "restart"],
        ["Uninstall Updates"] = ["rollback", "broken update", "remove patch"],
        ["Recovery Settings"] = ["reset", "factory", "reinstall", "advanced startup"],
        ["Installed Apps"] = ["uninstall", "remove program", "programs"],
        ["Programs and Features"] = ["uninstall", "remove program", "software"],
        ["Default Apps"] = ["default browser", "file association", "open with"],
        ["Storage Settings"] = ["disk space", "cleanup", "free space", "full"],
        ["Storage Recommendations"] = ["disk space", "temporary files", "clean"],
        ["Personalization"] = ["wallpaper", "background", "theme", "dark mode", "colors", "lock screen", "taskbar"],
        ["Date & Time Settings"] = ["clock", "timezone", "time zone"],
        ["Region Formats"] = ["locale", "currency", "date format"],
        ["Language Settings"] = ["keyboard", "layout", "input language"],
        ["Text Size"] = ["font", "zoom", "larger", "accessibility", "readability"],
        ["Sign-in Options"] = ["pin", "fingerprint", "face", "password", "login"],
        ["Camera Privacy"] = ["webcam", "permission", "allow apps"],
        ["Microphone Privacy"] = ["mic", "permission", "allow apps", "recording"],
        ["Printers & Scanners"] = ["print", "printing", "scan"],
        ["Developer Settings"] = ["dev mode", "end task", "sudo"],
        ["Clipboard Settings"] = ["copy", "paste", "history", "win v"],
        ["Do Not Disturb"] = ["notifications", "quiet", "mute", "focus"],
        ["Game Mode"] = ["gaming", "fps", "performance"],
        ["Game Captures"] = ["xbox", "game bar", "recording", "dvr"],
        ["Speech Settings"] = ["voice", "dictation", "microphone"],
        ["Recall Settings"] = ["ai", "snapshots", "copilot"],
        ["Security Exclusions"] = ["whitelist", "allowlist", "blocked", "false positive", "antivirus"],
        ["Core Isolation"] = ["vbs", "virtualization", "security"],
        ["Ransomware Protection"] = ["protected folders", "blocked write"],
        ["Protection History"] = ["quarantine", "threats", "virus", "blocked"],
        ["Windows Security"] = ["antivirus", "virus", "defender", "malware"],
        ["Environment Variables"] = ["path", "env"],
        ["Power Options"] = ["sleep", "battery", "performance", "never sleep"],
        ["Power & Sleep Settings"] = ["screen off", "timeout", "sleep", "hibernate"],
        ["Device Manager"] = ["driver", "drivers", "hardware", "yellow warning"],
        ["Task Manager"] = ["processes", "cpu", "memory", "performance", "frozen", "kill"],
        ["Event Viewer"] = ["logs", "errors", "crash"],
        ["Services"] = ["background", "daemon", "start stop"],
        ["Disk Management"] = ["partition", "format", "drive letter", "usb"],
        ["Resource Monitor"] = ["network usage", "disk usage", "cpu", "memory"],
        ["Remote Desktop Connection"] = ["rdp", "mstsc", "remote", "connect to pc"],
        ["Remote Desktop Settings"] = ["rdp", "incoming", "allow remote"],
        ["BitLocker Drive Encryption"] = ["encrypt", "lock drive", "recovery key"],
        ["Certificates"] = ["certmgr", "trusted roots", "ssl"],
        ["Local Group Policy Editor"] = ["gpedit", "policy", "policies"],
        ["Local Users and Groups"] = ["accounts", "administrators", "lusrmgr"],
    };

    // Last on purpose: static fields initialise in order, and Build() reads the tables above.
    public static readonly IReadOnlyList<CatalogEntry> All = Build();
}
