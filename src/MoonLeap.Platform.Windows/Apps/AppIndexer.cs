using System.Diagnostics;
using System.Text;
using MoonLeap.Core.Apps;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Lists everything in the Start menu (classic and Store apps) via Get-StartApps.</summary>
public static class AppIndexer
{
    public static async Task<IReadOnlyList<AppEntry>> LoadInstalledAsync()
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-Command",
                "[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-StartApps | ConvertTo-Csv -NoTypeInformation",
            },
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start PowerShell.");
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        var apps = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var fields = ParseCsvLine(line.TrimEnd('\r'));
            if (fields.Count < 2 || fields[0].Length == 0 || fields[1].Length == 0) continue;
            if (fields[0].Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
            apps.TryAdd(fields[1], new AppEntry(fields[0], fields[1]));
        }
        return apps.Values.ToList();
    }

    internal static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}
