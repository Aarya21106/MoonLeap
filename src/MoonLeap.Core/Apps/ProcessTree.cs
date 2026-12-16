namespace MoonLeap.Core.Apps;

public readonly record struct ProcessNode(uint Pid, uint ParentPid, string Name);

public static class ProcessTree
{
    /// <summary>The given processes plus everything they started, directly or indirectly (a launcher's game, for example).</summary>
    public static HashSet<uint> WithDescendants(IReadOnlyList<ProcessNode> all, IEnumerable<uint> roots)
    {
        var result = new HashSet<uint>(roots);
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var p in all)
                if (p.ParentPid != p.Pid && result.Contains(p.ParentPid) && result.Add(p.Pid)) grew = true;
        }
        return result;
    }
}
