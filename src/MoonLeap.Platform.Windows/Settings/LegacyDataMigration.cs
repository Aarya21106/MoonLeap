using MoonLeap.Core.Settings;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>
/// MoonLeap was called Daxon until 2026-12-16 and kept its data in %APPDATA%\Daxon and %LOCALAPPDATA%\Daxon. The rename moved every
/// path to ...\MoonLeap, so after updating, the installed speech models, settings and everything learned looked gone. This moves
/// them across once. Nothing the user made under the new name is overwritten: a file is replaced only when the new copy is what a
/// fresh start writes (default settings, an empty contact list). Whatever could not be moved stays in the old folder, untouched.
/// </summary>
public static class LegacyDataMigration
{
    private const string OldName = "Daxon", NewName = "MoonLeap";

    /// <summary>Moves what is missing under the new name. Returns the paths moved; empty when there was nothing to do. Never throws.</summary>
    public static IReadOnlyList<string> MigrateFromDaxon()
    {
        var moved = new List<string>();
        foreach (var root in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
        {
            try
            {
                var baseDir = Environment.GetFolderPath(root);
                var oldDir = Path.Combine(baseDir, OldName);
                if (!Directory.Exists(oldDir)) continue;
                var newDir = Path.Combine(baseDir, NewName);
                Directory.CreateDirectory(newDir);
                foreach (var entry in Directory.EnumerateFileSystemEntries(oldDir).ToList())
                {
                    var target = Path.Combine(newDir, Path.GetFileName(entry));
                    try
                    {
                        if (Directory.Exists(entry)) MoveFolder(entry, target, moved);
                        else if (!File.Exists(target) || IsFreshStartFile(target))
                        {
                            File.Move(entry, target, overwrite: true);
                            moved.Add(target);
                        }
                    }
                    catch (IOException) { }            // in use (a model loaded by an old copy still running): try again next start
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return moved;
    }

    /// <summary>A whole folder moves in one step when the new name has none; otherwise only its missing items move (one level deep, e.g. one model each).</summary>
    private static void MoveFolder(string from, string to, List<string> moved)
    {
        if (!Directory.Exists(to))
        {
            Directory.Move(from, to);
            moved.Add(to);
            return;
        }
        foreach (var child in Directory.EnumerateFileSystemEntries(from).ToList())
        {
            var target = Path.Combine(to, Path.GetFileName(child));
            if (Directory.Exists(target) || File.Exists(target)) continue;
            if (Directory.Exists(child)) Directory.Move(child, target);
            else File.Move(child, target);
            moved.Add(target);
        }
    }

    /// <summary>Files a fresh MoonLeap writes on its first start, which the user's own copy from before the rename should replace.</summary>
    private static bool IsFreshStartFile(string path) => Path.GetFileName(path).ToLowerInvariant() switch
    {
        "settings.json" => MoonLeapSettings.Parse(File.ReadAllText(path)).ToJson() == new MoonLeapSettings().ToJson(),
        "contacts.json" => File.ReadAllText(path).Trim() is "" or "{}",
        _ => false,
    };
}
