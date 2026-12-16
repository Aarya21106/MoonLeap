namespace MoonLeap.Core.Nlu;

/// <summary>Decides whether a confirmed phrase is a sensible nickname for an app, so one odd mishearing does not become permanent.</summary>
public static class AliasPolicy
{
    private static readonly HashSet<string> Verbs = new()
    {
        "open", "opened", "opening", "close", "closed", "closing", "launch", "launched", "start", "quit", "exit", "stop", "end", "run", "kill", "force", "terminate",
    };
    private static readonly HashSet<string> Fillers = new()
    {
        "it", "this", "that", "them", "there", "here", "one", "app", "apps", "application", "program", "window", "windows", "the", "a", "an", "my", "please",
    };

    /// <summary>"this one", "it": points at something instead of naming it, so there is nothing to look up.</summary>
    public static bool IsVague(string target)
    {
        var words = TextNormalizer.Normalize(target).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 || words.All(Fillers.Contains);
    }

    public static bool IsLearnable(string spoken)
    {
        var words = TextNormalizer.Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 3) return false;
        if (words.Any(Verbs.Contains)) return false;      // "close it": a command mistaken for a name
        if (words.All(Fillers.Contains)) return false;    // "it", "the app"
        return string.Concat(words).Length >= 3;
    }
}
