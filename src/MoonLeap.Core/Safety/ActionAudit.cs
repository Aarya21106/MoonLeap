using System.Globalization;
using System.Text;

namespace MoonLeap.Core.Safety;

/// <summary>
/// The local audit log: one JSON line per agent, rule or skill action in %LOCALAPPDATA%\MoonLeap\logs\actions.jsonl, with the time,
/// origin, verdict, app and command verb. Never the typed text and never screen text. The file rotates to actions.1.jsonl at
/// <see cref="MaxBytes"/>. Writing never throws: an audit failure must not stop or change an action.
/// </summary>
public sealed class ActionAudit(string path)
{
    public const long MaxBytes = 5L * 1024 * 1024;
    private static readonly object FileLock = new();

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "logs", "actions.jsonl");

    public static ActionAudit Default { get; } = new(DefaultPath);

    public string FilePath { get; } = path;

    /// <summary>One JSON line. <paramref name="verb"/> is a command word ("click", "type", "press ctrl+s"), never what was typed.</summary>
    public static string Line(DateTimeOffset time, ActionOrigin origin, string verdict, string? app, string verb)
    {
        var sb = new StringBuilder(128).Append("{\"time\":\"").Append(time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))
            .Append("\",\"origin\":\"").Append(origin.ToString()).Append("\",\"verdict\":");
        Json(sb, verdict).Append(",\"app\":");
        Json(sb, app ?? "").Append(",\"verb\":");
        return Json(sb, verb).Append('}').ToString();
    }

    public void Record(ActionOrigin origin, string verdict, string? app, string verb)
    {
        try
        {
            var line = Line(DateTimeOffset.Now, origin, Cut(verdict, 40), Cut(app, 80), Cut(verb, 40)) + "\n";
            lock (FileLock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length + line.Length > MaxBytes)
                    File.Move(FilePath, System.IO.Path.ChangeExtension(FilePath, ".1.jsonl"), overwrite: true);
                File.AppendAllText(FilePath, line, new UTF8Encoding(false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Cut(string? s, int n) => (s ?? "").Length > n ? s![..n] : s ?? "";

    private static StringBuilder Json(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            if (c is '"' or '\\') sb.Append('\\').Append(c);
            else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.Append('"');
    }
}
