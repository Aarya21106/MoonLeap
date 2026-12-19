namespace MoonLeap.Core.Safety;

/// <summary>
/// One acting agent at a time, across processes: an exclusive handle (FileShare.None, DeleteOnClose) on a fixed file,
/// %LOCALAPPDATA%\MoonLeap\agent.lock. The path is not configurable, so no setting or flag can point two agents at different locks.
/// Windows closes the handle when the process exits or crashes, which releases the lock. If the file cannot be opened the run refuses.
/// </summary>
public sealed class AgentLock : IDisposable
{
    public const string RefusedMessage = "Another MoonLeap agent is already running. Stop it first (Esc twice), then try again.";

    private FileStream? stream;

    private AgentLock(FileStream stream) => this.stream = stream;

    /// <summary>The fixed lock file.</summary>
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "agent.lock");

    /// <summary>Takes the lock, or returns null when another agent holds it or it cannot be opened (fail closed).</summary>
    public static AgentLock? TryAcquire() => TryAcquire(DefaultPath);

    /// <summary>For tests only: the same at another path.</summary>
    public static AgentLock? TryAcquire(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return new AgentLock(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        stream?.Dispose();
        stream = null;
    }
}
