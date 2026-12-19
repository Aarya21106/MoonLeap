using System.Text.RegularExpressions;
using MoonLeap.Core.Apps;

namespace MoonLeap.Core.Nlu;

/// <summary>A Windows settings page or system tool MoonLeap may open. Only entries in <see cref="SystemSettings.All"/> can ever be launched.</summary>
public sealed record SettingsTarget(string Name, string FileName, string? Arguments, params string[] Aliases)
{
    /// <summary>Title of the window this target opens, used to close it again.</summary>
    public string WindowTitle =>
        FileName.StartsWith("ms-settings:", StringComparison.Ordinal) ? "Settings" :
        FileName.StartsWith("windowsdefender:", StringComparison.Ordinal) ? "Windows Security" : Name switch
    {
        "Sound Control Panel" or "Recording Devices" => "Sound",
        "System Protection" => "System Properties",
        "Startup Folder" => "Startup",
        "Local Users and Groups" => "lusrmgr - [Local Users and Groups (Local)]",
        "Certificates" => "certmgr - [Certificates - Current User]",
        "Windows Firewall Advanced" => "Windows Defender Firewall with Advanced Security",
        "Windows Firewall" => "Windows Defender Firewall",
        "Windows Security" => "Windows Security",
        _ => Name,
    };
}

public static partial class SystemSettings
{
    private static SettingsTarget T(string name, string file, string? args, params string[] aliases) => new(name, file, args, aliases);

    // Allowlist: fixed commands only, never built from what the user said.
    public static readonly IReadOnlyList<SettingsTarget> All =
    [
        T("Environment Variables", "rundll32.exe", "sysdm.cpl,EditEnvironmentVariables",
            "environment variables", "environment variable", "environmental variables", "env variables", "env vars", "path variables", "system variables",
            "system environment", "system environments", "system environment variables", "environment settings", "environment variable settings"),
        T("Power Options", "control.exe", "powercfg.cpl",
            "power plan", "power plans", "power options", "power option", "power mode plan", "change power plan"),
        T("Power & Sleep Settings", "ms-settings:powersleep", null, "power and sleep", "sleep settings", "power settings", "screen and sleep"),
        T("Battery Settings", "ms-settings:batterysaver", null, "battery", "battery saver", "battery settings"),
        T("System Properties", "SystemPropertiesAdvanced.exe", null,
            "system properties", "advanced system settings", "advanced system properties"),
        T("Device Manager", "devmgmt.msc", null, "device manager", "devices manager"),
        T("Task Manager", "taskmgr.exe", null, "task manager"),
        T("Services", "services.msc", null, "services", "windows services"),
        T("Disk Management", "diskmgmt.msc", null, "disk management", "disk manager"),
        T("Event Viewer", "eventvwr.msc", null, "event viewer", "event logs"),
        T("Computer Management", "compmgmt.msc", null, "computer management"),
        T("Resource Monitor", "resmon.exe", null, "resource monitor"),
        T("System Information", "msinfo32.exe", null, "system information", "system info"),
        T("Control Panel", "control.exe", null, "control panel"),
        T("Programs and Features", "control.exe", "appwiz.cpl", "programs and features", "uninstall programs", "uninstall a program", "add or remove programs"),
        T("Network Connections", "control.exe", "ncpa.cpl", "network connections", "network adapters", "adapter settings"),
        T("Sound Control Panel", "control.exe", "mmsys.cpl", "sound control panel", "sound devices", "playback devices"),
        T("Windows Firewall", "control.exe", "firewall.cpl", "firewall", "windows firewall", "firewall settings"),
        T("Settings", "ms-settings:", null, "settings", "windows settings"),
        T("Display Settings", "ms-settings:display", null, "display settings", "display", "screen resolution", "resolution"),
        T("Advanced Display Settings", "ms-settings:advanceddisplay", null, "advanced display settings", "advanced display", "advanced display setting", "refresh rate", "monitor refresh rate"),
        T("Sound Settings", "ms-settings:sound", null, "sound settings", "sound", "volume settings"),
        T("Wi-Fi Settings", "ms-settings:network-wifi", null, "wifi", "wifi settings", "wireless settings"),
        T("Network Settings", "ms-settings:network", null, "network settings", "network and internet", "network"),
        T("Bluetooth Settings", "ms-settings:bluetooth", null, "bluetooth", "bluetooth settings", "bluetooth and devices"),
        T("Windows Update", "ms-settings:windowsupdate", null, "windows update", "updates", "check for updates"),
        T("Default Apps", "ms-settings:defaultapps", null, "default apps", "default programs"),
        T("Startup Apps", "ms-settings:startupapps", null, "startup apps", "startup programs", "startup settings"),
        T("Installed Apps", "ms-settings:appsfeatures", null, "installed apps", "apps and features", "apps settings"),
        T("Storage Settings", "ms-settings:storagesense", null, "storage", "storage settings", "storage sense"),
        T("Date & Time Settings", "ms-settings:dateandtime", null, "date and time", "time settings", "date settings", "time and date"),
        T("Microphone Privacy", "ms-settings:privacy-microphone", null, "microphone settings", "microphone privacy"),
        T("Personalization", "ms-settings:personalization", null, "personalization", "personalisation", "wallpaper settings"),
        T("Windows Security", "windowsdefender:", null, "windows security", "windows defender", "defender"),

        // Tools with their own window (open and close both work).
        T("Task Scheduler", "taskschd.msc", null, "task scheduler", "scheduled tasks"),
        T("Reliability Monitor", "perfmon.exe", "/rel", "reliability monitor", "reliability history"),
        T("Performance Options", "SystemPropertiesPerformance.exe", null, "performance options", "virtual memory", "visual effects"),
        T("Windows Features", "optionalfeatures.exe", null, "windows features", "turn windows features on or off", "optional windows features"),
        T("File Explorer Options", "rundll32.exe", "shell32.dll,Options_RunDLL 7", "file explorer options", "folder options", "explorer options", "show hidden files", "show file extensions"),
        T("Indexing Options", "control.exe", "/name Microsoft.IndexingOptions", "indexing options", "search indexing"),
        T("Credential Manager", "control.exe", "/name Microsoft.CredentialManager", "credential manager", "saved passwords", "windows credentials"),
        T("Remote Desktop Connection", "mstsc.exe", null, "remote desktop connection", "remote desktop client", "rdp client"),
        T("System Restore", "rstrui.exe", null, "system restore", "restore wizard"),
        T("System Protection", "SystemPropertiesProtection.exe", null, "system protection", "restore point", "create a restore point"),
        T("Windows Firewall Advanced", "wf.msc", null, "advanced firewall", "firewall rules", "firewall with advanced security", "inbound rules", "outbound rules"),
        T("Local Group Policy Editor", "gpedit.msc", null, "group policy", "group policy editor", "local group policy editor", "gpedit"),
        T("User Accounts", "netplwiz.exe", null, "user accounts", "netplwiz", "automatic sign in", "auto login"),
        T("Local Users and Groups", "lusrmgr.msc", null, "local users and groups", "users and groups", "lusrmgr"),
        T("Registry Editor", "regedit.exe", null, "registry editor", "registry", "regedit"),
        T("Recording Devices", "rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,,1", "recording devices", "microphone devices", "input devices", "microphone levels"),
        T("Mouse Properties", "rundll32.exe", "shell32.dll,Control_RunDLL main.cpl,,2", "mouse properties", "mouse settings", "pointer speed", "pointer precision"),
        T("DirectX Diagnostic Tool", "dxdiag.exe", null, "directx diagnostic tool", "dxdiag", "directx diagnostics"),
        T("System Configuration", "msconfig.exe", null, "system configuration", "msconfig", "safe boot"),
        T("BitLocker Drive Encryption", "control.exe", "/name Microsoft.BitLockerDriveEncryption", "bitlocker", "bitlocker drive encryption", "drive encryption"),
        T("Certificates", "certmgr.msc", null, "certificates", "certificate manager", "my certificates"),
        T("Startup Folder", "explorer.exe", "shell:startup", "startup folder"),
        T("ClearType Text Tuner", "cttune.exe", null, "cleartype", "cleartype text tuner", "text tuner", "blurry text"),
        T("Character Map", "charmap.exe", null, "character map", "special characters"),
        T("Optimize Drives", "dfrgui.exe", null, "optimize drives", "defragment", "defrag", "disk defragmenter"),
        T("Desktop Icon Settings", "rundll32.exe", "shell32.dll,Control_RunDLL desk.cpl,,0", "desktop icon settings", "desktop icons", "desktop icon"),

        // Settings pages (all share the one Settings window).
        T("Volume Mixer", "ms-settings:apps-volume", null, "volume mixer", "app volume", "per app volume"),
        T("Graphics Settings", "ms-settings:display-advancedgraphics", null, "graphics settings", "graphics preference", "gpu settings"),
        T("HDR Settings", "ms-settings:display-hdr", null, "hdr settings", "hdr", "hdr display"),
        T("Night Light", "ms-settings:nightlight", null, "night light", "night mode"),
        T("Known Networks", "ms-settings:network-wifisettings", null, "known networks", "saved wifi networks", "forget wifi network", "manage known networks"),
        T("Mobile Hotspot", "ms-settings:network-mobilehotspot", null, "mobile hotspot", "hotspot", "wifi hotspot"),
        T("Proxy Settings", "ms-settings:network-proxy", null, "proxy settings", "proxy server"),
        T("VPN Settings", "ms-settings:network-vpn", null, "vpn settings", "vpn"),
        T("Advanced Sharing Settings", "ms-settings:network-advancedsharing", null, "advanced sharing settings", "network discovery", "file sharing settings"),
        T("Printers & Scanners", "ms-settings:printers", null, "printers and scanners", "printers", "printer settings", "scanners"),
        T("Sign-in Options", "ms-settings:signinoptions", null, "sign in options", "signin options", "windows hello", "pin settings"),
        T("Developer Settings", "ms-settings:developers", null, "for developers", "developer settings", "developer mode"),
        T("Optional Features", "ms-settings:optionalfeatures", null, "optional features", "add a feature", "openssh settings"),
        T("System Components", "ms-settings:systemcomponents", null, "system components"),
        T("Storage Recommendations", "ms-settings:storagerecommendations", null, "storage recommendations", "cleanup recommendations", "free up space"),
        T("Delivery Optimization", "ms-settings:delivery-optimization", null, "delivery optimization"),
        T("Update History", "ms-settings:windowsupdate-history", null, "update history", "windows update history"),
        T("Uninstall Updates", "ms-settings:windowsupdate-uninstallupdates", null, "uninstall updates", "remove updates", "uninstall an update"),
        T("Optional Driver Updates", "ms-settings:windowsupdate-optionalupdates", null, "optional updates", "optional driver updates", "driver updates"),
        T("Recovery Settings", "ms-settings:recovery", null, "recovery settings", "recovery options", "reset this pc", "advanced startup"),
        T("Language Settings", "ms-settings:regionlanguage", null, "language settings", "language and region", "keyboard languages", "add a language"),
        T("Region Formats", "ms-settings:regionformatting", null, "region formats", "regional format", "region settings"),
        T("Text Size", "ms-settings:easeofaccess-display", null, "text size", "font size", "make text bigger"),
        T("Clipboard Settings", "ms-settings:clipboard", null, "clipboard settings", "clipboard history"),
        T("Camera Privacy", "ms-settings:privacy-webcam", null, "camera privacy", "camera settings", "webcam privacy"),
        T("Remote Desktop Settings", "ms-settings:remotedesktop", null, "remote desktop settings", "enable remote desktop"),
        T("Do Not Disturb", "ms-settings:quiethours", null, "do not disturb", "focus assist", "quiet hours"),
        T("Game Mode", "ms-settings:gaming-gamemode", null, "game mode", "gaming settings"),
        T("Game Captures", "ms-settings:gaming-gamedvr", null, "game captures", "captures settings", "background recording"),
        T("Passkeys", "ms-settings:passkeys-advancedoptions", null, "passkeys", "passkey settings"),
        T("Saved Passkeys", "ms-settings:savedpasskeys", null, "saved passkeys"),
        T("Speech Settings", "ms-settings:speech", null, "speech settings", "speech language", "voice settings"),
        T("Recall Settings", "ms-settings:recall", null, "recall settings", "windows recall", "recall"),
        T("Recall Advanced Settings", "ms-settings:recall-advanced", null, "recall advanced settings"),

        // Windows Security pages (share the Windows Security window). Nothing here starts a scan or an update.
        T("Security Exclusions", "windowsdefender://exclusions/", null, "defender exclusions", "security exclusions", "antivirus exclusions"),
        T("Core Isolation", "windowsdefender://coreisolation/", null, "core isolation", "memory integrity"),
        T("Ransomware Protection", "windowsdefender://ransomwareprotection/", null, "ransomware protection", "controlled folder access"),
        T("Protected Folders", "windowsdefender://protectedfolders/", null, "protected folders"),
        T("Protection History", "windowsdefender://history", null, "protection history", "defender history", "quarantine history"),
    ];

    private static readonly Dictionary<string, SettingsTarget> Index = Build();

    /// <summary>Id prefix of the catalog entries made from <see cref="All"/>.</summary>
    public const string IdPrefix = "settings:";

    /// <summary>Every target as an app-like entry, so the matcher can rank settings pages and apps in one list by how they sound.</summary>
    public static readonly IReadOnlyList<AppEntry> Entries =
        All.Select(t => new AppEntry(t.Name, IdPrefix + t.Name, t.Aliases)).ToList();

    /// <summary>The target behind an entry from <see cref="Entries"/>, or null for an ordinary app.</summary>
    public static SettingsTarget? FromEntry(AppEntry entry) =>
        entry.Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? All.FirstOrDefault(t => t.Name == entry.Id[IdPrefix.Length..]) : null;

    [GeneratedRegex(@"^(?<v>open|show|launch|start|go to|take me to|pull up|bring up|change|edit|set|set up|adjust|manage|configure|view|check for|check|close|closed|closing|quit|exit|shut down|shut|stop|end)\s+(?:the\s+|my\s+|up\s+)*(?<t>.+)$")]
    private static partial Regex Request();

    [GeneratedRegex(@"\s+(?:window|panel|page|dialog|menu|screen|app|settings|setting)$")]
    private static partial Regex Suffix();

    /// <summary>Resolves "open power plan" or "edit the environment variables" to a known target. Only exact alias matches count, so ordinary app names fall through to the app launcher.</summary>
    public static (SettingsTarget Target, bool Close)? FromUtterance(string transcript)
    {
        var m = Request().Match(TextNormalizer.Normalize(transcript));
        if (!m.Success || m.Groups["t"].Value.Split(' ').Length > CommandParser.MaxTargetWords) return null; // ordinary talking, not a command
        if (Find(m.Groups["t"].Value) is not { } target) return null;
        return (target, m.Groups["v"].Value is "close" or "closed" or "closing" or "quit" or "exit" or "shut down" or "shut" or "stop" or "end");
    }

    /// <summary>True when the words are exactly a settings page's name or alias, with nothing mumbled around them ("advanced display settings").</summary>
    public static bool IsExactName(string name)
    {
        if (Index.ContainsKey(TextNormalizer.Squash(name))) return true;
        return Index.ContainsKey(TextNormalizer.Squash(Suffix().Replace(TextNormalizer.Normalize(name), "")));
    }

    public static SettingsTarget? Find(string name)
    {
        var key = TextNormalizer.Squash(name);
        if (Index.TryGetValue(key, out var hit)) return hit;
        var words = Suffix().Replace(TextNormalizer.Normalize(name), "");
        if (Index.TryGetValue(TextNormalizer.Squash(words), out hit)) return hit;
        if (IsAppNotSetting(words)) return null; // "windows terminal" sounds like "windows services" but is an app
        return BySound(words);
    }

    // Apps whose names sound like a settings entry: never matched by sound ("windows terminal" is not Services).
    private static readonly string[] AppsNotSettings = ["terminal", "command prompt", "powershell", "cmd", "console", "shell", "bash", "wsl"];

    private static bool IsAppNotSetting(string words)
    {
        var padded = " " + words + " ";
        return AppsNotSettings.Any(a => padded.Contains(" " + a + " ", StringComparison.Ordinal));
    }

    private const double SoundThreshold = 0.85;
    private const double SoundMargin = 0.05;

    /// <summary>Tolerates a transcript that sounds like a settings name ("environment variabels", "power plant"). Needs a long name, a close sound and a clear winner.</summary>
    private static SettingsTarget? BySound(string words)
    {
        if (TextNormalizer.Squash(words).Length < 8) return null;
        var heard = SoundMatcher.Encode(words);
        SettingsTarget? best = null;
        double bestScore = 0, second = 0;
        foreach (var (aliasWords, target) in Phrases.Value)
        {
            double score = SoundMatcher.Similarity(heard, SoundMatcher.Encode(aliasWords));
            if (score > bestScore)
            {
                if (best != target) second = bestScore;
                best = target; bestScore = score;
            }
            else if (target != best && score > second) second = score;
        }
        return bestScore >= SoundThreshold && bestScore - second >= SoundMargin ? best : null;
    }

    private static readonly Lazy<List<(string Words, SettingsTarget Target)>> Phrases = new(() =>
        All.SelectMany(t => t.Aliases.Append(t.Name).Select(a => (TextNormalizer.Normalize(a), t)))
           .Where(p => TextNormalizer.Squash(p.Item1).Length >= 8).Distinct().ToList());

    private static Dictionary<string, SettingsTarget> Build()
    {
        var map = new Dictionary<string, SettingsTarget>();
        foreach (var t in All)
            foreach (var alias in t.Aliases.Append(t.Name))
                map.TryAdd(TextNormalizer.Squash(alias), t);
        return map;
    }
}
