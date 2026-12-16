using System.Diagnostics;
using MoonLeap.Core.Apps;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// An app's processes held by handle, not by number. Windows reuses process ids, so a bare id seen a moment ago can name
/// a different program by the time it is closed or killed; a held <see cref="Process"/> cannot.
/// </summary>
internal sealed class AppProcesses : IDisposable
{
    private readonly Dictionary<uint, Process> _byPid = new();

    public HashSet<uint> Pids => [.. _byPid.Keys];
    public bool IsEmpty => _byPid.Count == 0;

    /// <summary>Every running process with one of these names, plus everything they started since.</summary>
    public static AppProcesses OfNames(IEnumerable<string> names)
    {
        var roots = new List<Process>();
        foreach (var name in names) roots.AddRange(Process.GetProcessesByName(name));
        return FromRoots(roots);
    }

    public static AppProcesses OfPid(uint pid)
    {
        try { return FromRoots([Process.GetProcessById((int)pid)]); }
        catch (Exception) { return new AppProcesses(); }
    }

    private static AppProcesses FromRoots(List<Process> roots)
    {
        var set = new AppProcesses();
        foreach (var root in roots) set.Add(root);
        if (set._byPid.Count == 0) return set;

        // Children are found through the parent id of a single Toolhelp snapshot, then checked: a child that began before its
        // "parent" belongs to a process id that was reused, not to this app.
        var children = ProcessInspector.Snapshot().Where(n => n.ParentPid != n.Pid).ToLookup(n => n.ParentPid);
        var queue = new Queue<Process>(set._byPid.Values);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            DateTime parentStart;
            try { parentStart = parent.StartTime; } catch (Exception) { continue; }
            foreach (var node in children[(uint)parent.Id])
            {
                if (set._byPid.ContainsKey(node.Pid) || SharedProcesses.IsShared(node.Name)) continue;
                try
                {
                    var child = Process.GetProcessById((int)node.Pid);
                    if (child.StartTime < parentStart || !set.Add(child)) { child.Dispose(); continue; }
                    queue.Enqueue(child);
                }
                catch (Exception) { /* gone, or Windows would not let MoonLeap look at it */ }
            }
        }
        return set;
    }

    private bool Add(Process p)
    {
        if (!_byPid.TryAdd((uint)p.Id, p)) { p.Dispose(); return false; }
        return true;
    }

    public int Alive
    {
        get
        {
            int alive = 0;
            foreach (var p in _byPid.Values)
            {
                try { if (!p.HasExited) alive++; }
                catch (Exception) { alive++; } // cannot tell: assume it is still there
            }
            return alive;
        }
    }

    /// <summary>Polls until every process has exited or the time is up. Returns the number still alive.</summary>
    public async Task<int> WaitForExitAsync(TimeSpan wait)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        int alive = Alive;
        while (alive > 0 && Stopwatch.GetTimestamp() < deadline)
        {
            await Task.Delay(50);
            alive = Alive;
        }
        return alive;
    }

    /// <summary>TerminateProcess on each held process, children first. Returns how many Windows refused.</summary>
    public int Terminate()
    {
        int denied = 0;
        foreach (var p in _byPid.Values.Reverse())
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { /* already gone */ }
            catch (System.ComponentModel.Win32Exception) { denied++; }
            catch (Exception) { /* exited between the check and the kill */ }
        }
        return denied;
    }

    public void Dispose()
    {
        foreach (var p in _byPid.Values) p.Dispose();
        _byPid.Clear();
    }
}
