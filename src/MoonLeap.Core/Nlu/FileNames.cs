using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Pure checks for names that were spoken, so nothing the recogniser invents can leave its folder or collide with a Windows device.
/// Everything here is testable with no window open.
/// </summary>
public static class FileNames
{
    public const string DefaultFolder = "New folder";
    public const string DefaultFile = "New Text Document.txt";

    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>Why <paramref name="name"/> cannot be a single file or folder name, or null when it can. Says nothing about what already exists.</summary>
    public static string? Problem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name is empty";
        if (name != name.Trim()) return "The name starts or ends with a space";
        if (name is "." or "..") return "That name points at a folder, not a new item";
        if (name.Length > 255) return "The name is too long";
        foreach (char c in name)
            if (c < ' ' || Array.IndexOf(Forbidden, c) >= 0) return c < ' ' ? "The name has a control character" : $"A name cannot contain {c}";
        if (name[^1] is '.' or ' ') return "A name cannot end with a dot or a space";
        var stem = name.Split('.')[0].TrimEnd(' ');
        if (Devices.Contains(stem)) return $"{stem.ToUpperInvariant()} is reserved by Windows";
        return null;
    }

    /// <summary>True when <paramref name="name"/>, joined to <paramref name="parent"/>, is a direct child of it and nowhere else.</summary>
    public static bool StaysInside(string parent, string name)
    {
        try
        {
            var root = Path.GetFullPath(parent).TrimEnd('\\', '/');
            var full = Path.GetFullPath(Path.Combine(parent, name));
            var dir = Path.GetDirectoryName(full)?.TrimEnd('\\', '/');
            return dir is not null && string.Equals(dir, root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>The reason a spoken name cannot be created under <paramref name="parent"/>, or null when it can.</summary>
    public static string? Check(string parent, string? name) => Problem(name) ?? (StaysInside(parent, name!) ? null : "That name would leave the folder");

    /// <summary>Explorer's own numbering: "New folder", "New folder (2)", "New Text Document.txt", "New Text Document (2).txt".</summary>
    public static string Numbered(string fileName, Func<string, bool> exists)
    {
        if (!exists(fileName)) return fileName;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; i < 1000; i++)
            if (!exists($"{stem} ({i}){ext}")) return $"{stem} ({i}){ext}";
        return fileName;
    }

    /// <summary>"notes dot txt" is how the recogniser hears "notes.txt".</summary>
    public static string FromSpeech(string spoken)
    {
        var s = spoken.Trim().Trim('"', '\'', '“', '”').Trim();
        s = Regex.Replace(s, @"(?<=\S)\s+dot\s+(?=\S)", ".", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        s = Regex.Replace(s, @"\s+", " ");
        return s.TrimEnd('.', ',', '!', '?', ';', ' ').Trim();
    }

    /// <summary>
    /// The existing name that was meant by <paramref name="spoken"/>: the same letters ignoring case, spaces and punctuation, else a single name that starts
    /// with it, else a single name that sounds like it. Null when nothing fits or two fit equally well.
    /// </summary>
    public static string? FindChild(IEnumerable<string> names, string spoken)
    {
        var all = names.ToList();
        var want = TextNormalizer.Squash(spoken);
        if (want.Length == 0) return null;

        var same = all.Where(n => TextNormalizer.Squash(n) == want).ToList();
        if (same.Count > 0) return same.FirstOrDefault(n => n.Equals(spoken, StringComparison.Ordinal)) ?? same.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).First();

        if (want.Length >= 3)
        {
            var starts = all.Where(n => TextNormalizer.Squash(n).StartsWith(want, StringComparison.Ordinal)).ToList();
            if (starts.Count == 1) return starts[0];
        }

        var heard = TextNormalizer.Normalize(spoken);
        var scored = all.Select(n => (Name: n, Score: SoundMatcher.Compare(heard, TextNormalizer.Normalize(n)))).OrderByDescending(s => s.Score).Take(2).ToList();
        return scored.Count > 0 && scored[0].Score >= 0.85 && (scored.Count == 1 || scored[0].Score - scored[1].Score >= 0.08) ? scored[0].Name : null;
    }
}
