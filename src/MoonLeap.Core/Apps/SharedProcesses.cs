namespace MoonLeap.Core.Apps;

/// <summary>
/// Programs that many unrelated apps start or share. MoonLeap must never treat them as part of one app:
/// closing or force-ending "node" on behalf of an editor would end every Node process on the PC.
/// </summary>
public static class SharedProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "git", "node", "npm", "npx", "yarn", "pnpm", "bun", "deno", "python", "pythonw", "py", "java", "javaw", "dotnet", "go", "cargo", "rustc",
        "cmd", "powershell", "pwsh", "conhost", "bash", "sh", "wsl", "wslhost", "wslservice", "ssh", "curl", "tar", "icacls", "where", "findstr",
        "mmc", "wscript", "cscript", "rundll32", "dllhost", "regsvr32", "msiexec", "explorer", "svchost", "taskhostw", "RuntimeBroker",
        "backgroundTaskHost", "WerFault", "SearchHost", "ApplicationFrameHost", "sihost", "ctfmon", "fontdrvhost", "dwm", "csrss", "winlogon",
        "msedgewebview2", "crashpad_handler", "chrome_crashpad_handler",
    };

    public static bool IsShared(string processName) =>
        Names.Contains(processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName);
}
