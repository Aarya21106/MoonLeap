using MoonLeap.Core.Settings;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>
/// Reads and writes %APPDATA%\MoonLeap\settings.json. The host keeps one instance, watches the file, and raises
/// <see cref="Changed"/> when the settings app saves, so toggles apply without a restart where possible.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap", "settings.json");

    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private string _lastJson = "";
    private volatile MoonLeapSettings _current = new();

    public MoonLeapSettings Current => _current;

    public event Action<MoonLeapSettings>? Changed;

    public static MoonLeapSettings LoadFromDisk()
    {
        try { return File.Exists(FilePath) ? MoonLeapSettings.Parse(ReadShared(FilePath)) : new MoonLeapSettings(); }
        catch (IOException) { return new MoonLeapSettings(); }
        catch (UnauthorizedAccessException) { return new MoonLeapSettings(); }
    }

    /// <summary>Atomic save (temp file, then replace) so the host never reads a half-written file.</summary>
    public static void Save(MoonLeapSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, settings.Normalize().ToJson());
        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>Loads the file (creating it with defaults on first run) and starts watching for changes.</summary>
    public static SettingsStore OpenAndWatch()
    {
        var store = new SettingsStore();
        if (!File.Exists(FilePath)) Save(new MoonLeapSettings());
        store._current = LoadFromDisk();
        store._lastJson = store._current.ToJson();
        store.StartWatching();
        return store;
    }

    private void StartWatching()
    {
        var dir = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(dir);
        _watcher = new FileSystemWatcher(dir, Path.GetFileName(FilePath)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        _watcher.Changed += (_, _) => Schedule();
        _watcher.Created += (_, _) => Schedule();
        _watcher.Renamed += (_, _) => Schedule();
        _watcher.EnableRaisingEvents = true;
    }

    // Editors and our own atomic save fire several events; wait for the burst to finish.
    private void Schedule()
    {
        lock (_gate) { (_debounce ??= new Timer(_ => Reload())).Change(150, Timeout.Infinite); }
    }

    private void Reload()
    {
        MoonLeapSettings loaded;
        try { loaded = LoadFromDisk(); }
        catch (Exception) { return; }
        var json = loaded.ToJson();
        lock (_gate)
        {
            if (json == _lastJson) return;
            _lastJson = json;
            _current = loaded;
        }
        Changed?.Invoke(loaded);
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
    }
}
