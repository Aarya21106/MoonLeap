using MoonLeap.Core.Agent;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using Xunit.Abstractions;

namespace MoonLeap.Core.Tests;

/// <summary>
/// Many ways of saying each command, generated as [wrapper] x [verb] x [thing] x [tail], so the parser is measured on sentences nobody
/// wrote down one by one. Each family must get at least 95% right, and the negatives (talk, questions, negations) must do nothing.
/// </summary>
public class VariationTests(ITestOutputHelper output)
{
    private static readonly string[] Wrappers = ["", "can you ", "could you please ", "hey moon ", "please ", "i want you to ", "just ", "would you mind ", "can you see if you can ", "go ahead and "];
    private static readonly string[] Tails = ["", " for me", " now", " please", " quickly"];

    private const double Required = 0.95;

    private static readonly IReadOnlyList<AppEntry> Installed = UtteranceAccuracyTests.LoadCatalog();

    private static AppEntry App(string name) => Installed.FirstOrDefault(a => a.DisplayName == name) ?? new AppEntry(name, name);

    private static IEnumerable<string> Combine(IEnumerable<string> wrappers, IEnumerable<string> cores, IEnumerable<string> tails) =>
        from w in wrappers from c in cores from t in tails select w + c + t;

    /// <summary>"would you mind open notepad" is not English: after "would you mind" the verb is the -ing form.</summary>
    private static string Fix(string said) => said.StartsWith("would you mind ", StringComparison.Ordinal)
        ? "would you mind " + Gerund(said["would you mind ".Length..]) : said;

    private static string Gerund(string rest)
    {
        int space = rest.IndexOf(' ');
        var verb = space < 0 ? rest : rest[..space];
        var tail = space < 0 ? "" : rest[space..];
        var ing = verb.EndsWith("ing", StringComparison.Ordinal) ? verb : verb switch
        {
            "run" => "running", "shut" => "shutting", "quit" => "quitting", "get" => "getting", "put" => "putting",
            _ when verb.EndsWith('e') && !verb.EndsWith("ee", StringComparison.Ordinal) => verb[..^1] + "ing",
            _ => verb + "ing",
        };
        return ing + tail;
    }

    private void Score(string family, IEnumerable<string> sentences, Func<string, bool> right)
    {
        var all = sentences.Select(Fix).Distinct().ToList();
        var wrong = all.Where(s => !right(s)).ToList();
        double rate = 1 - (double)wrong.Count / all.Count;
        output.WriteLine($"{family}: {all.Count - wrong.Count}/{all.Count} right ({rate:P1})");
        foreach (var w in wrong.Take(40)) output.WriteLine($"  wrong: \"{w}\" -> {Describe(IntentParser.Parse(w))}");
        Assert.True(rate >= Required, $"{family}: only {rate:P1} right; see the test output");
    }

    private static string Describe(Intent? i) => i switch
    {
        InstantIntent ii => "instant " + string.Join(", ", ii.Steps.Select(CommandGrammar.Format)),
        AppIntent a => $"app {a.Command.Verb} '{a.Command.Target}'",
        null => "nothing",
        _ => i.ToString() ?? "",
    };

    private static string Act(string said, IReadOnlyList<AppEntry> running) => UtteranceAccuracyTests.Run(said, Installed, running).Action;

    [Fact]
    public void OpenApps()
    {
        string[] verbs = ["open", "launch", "start", "fire up", "bring up", "run", "pull up"];
        var apps = new Dictionary<string, string> { ["notepad"] = "Notepad", ["chrome"] = "Google Chrome", ["calculator"] = "Calculator", ["file explorer"] = "File Explorer" };
        var running = UtteranceAccuracyTests.RunningNames.Select(App).ToList();
        var expected = new Dictionary<string, string>();
        foreach (var (spoken, name) in apps)
            foreach (var s in Combine(Wrappers, verbs.Select(v => $"{v} {spoken}"), Tails)) expected[Fix(s)] = $"open|app:{name}";
        Score("open", expected.Keys, s => Act(s, running) == expected[s]);
    }

    [Fact]
    public void CloseApps()
    {
        string[] verbs = ["close", "exit", "quit", "shut", "get rid of"];
        var apps = new Dictionary<string, string> { ["notepad"] = "Notepad", ["chrome"] = "Google Chrome", ["calculator"] = "Calculator", ["spotify"] = "Spotify" };
        var running = UtteranceAccuracyTests.RunningNames.Append("Calculator").Select(App).ToList();
        var expected = new Dictionary<string, string>();
        foreach (var (spoken, name) in apps)
            foreach (var s in Combine(Wrappers, verbs.Select(v => $"{v} {spoken}"), Tails)) expected[Fix(s)] = name;
        // Close or quit both end the app; which one the verb picks is tested elsewhere.
        Score("close", expected.Keys, s => Act(s, running) is var a && (a == $"close|app:{expected[s]}" || a == $"quit|app:{expected[s]}"));
    }

    [Fact]
    public void PlayMusic()
    {
        string[] verbs = ["play", "put on", "queue up", "listen to", "start playing"];
        string[] songs = ["believer", "shape of you", "lofi beats"];
        var wrappers = Wrappers.Where(w => w != "would you mind ").Append("i want to hear ").ToList();
        var sentences = Combine(wrappers, verbs.SelectMany(v => songs.Select(s => $"{v} {s}")), Tails)
            .Select(s => s.Replace("i want to hear play ", "i want to hear ").Replace("i want to hear put on ", "i want to hear ")
                .Replace("i want to hear queue up ", "i want to hear ").Replace("i want to hear listen to ", "i want to hear ").Replace("i want to hear start playing ", "i want to hear "));
        Score("play", sentences, s => IntentParser.Parse(s) is PlayMusicIntent p && songs.Contains(p.Query.ToLowerInvariant()));
    }

    [Fact]
    public void WebSearch()
    {
        string[] verbs = ["search for", "search", "google", "look up", "search google for"];
        string[] queries = ["cats", "weather in chennai", "best laptops 2026"];
        var wrappers = Wrappers.Where(w => w is not ("would you mind " or "")).Prepend("").ToList();
        Score("search", Combine(wrappers, verbs.SelectMany(v => queries.Select(q => $"{v} {q}")), [""]),
            s => IntentParser.Parse(s) is WebSearchIntent w && queries.Contains(w.Query.ToLowerInvariant()));
    }

    [Fact]
    public void Volume()
    {
        string[] up = ["turn up the volume", "volume up", "increase the volume", "make it louder", "louder", "turn it up"];
        string[] down = ["turn down the volume", "volume down", "decrease the volume", "lower the volume", "quieter", "turn it down"];
        var wrappers = Wrappers.Where(w => w != "would you mind ").ToList();
        Score("volume up", Combine(wrappers, up, Tails), s => IntentParser.Parse(s) is MediaIntent { Action: MediaAction.VolumeUp });
        Score("volume down", Combine(wrappers, down, Tails), s => IntentParser.Parse(s) is MediaIntent { Action: MediaAction.VolumeDown });
    }

    [Fact]
    public void NewTab()
    {
        string[] cores = ["new tab", "open a new tab", "open new tab", "create a new tab", "give me a new tab", "open up a new tab", "another tab"];
        var wrappers = Wrappers.Where(w => w != "would you mind ").ToList();
        Score("new tab", Combine(wrappers, cores, Tails), s => IntentParser.Parse(s) is InstantIntent { Command: PressCommand { Keys: "ctrl+t" } });
    }

    [Fact]
    public void Scroll()
    {
        string[] down = ["scroll down", "scroll down a bit", "scroll the page down", "scroll down a lot", "page down"];
        var wrappers = Wrappers.Where(w => w != "would you mind ").ToList();
        Score("scroll", Combine(wrappers, down, Tails), s => IntentParser.Parse(s) is InstantIntent
        {
            Command: ScrollCommand { Direction: "down" } or PressCommand { Keys: "pagedown" },
        });
    }

    [Theory]
    // Talk, questions, statements and negations: never an action.
    [InlineData("I'll go left at the signal")]
    [InlineData("turn right after the bridge")]
    [InlineData("did you open notepad")]
    [InlineData("is chrome open")]
    [InlineData("I opened notepad yesterday")]
    [InlineData("don't open chrome")]
    [InlineData("can you see the error?")]
    [InlineData("could you tell me what this says?")]
    [InlineData("why is chrome so slow")]
    [InlineData("I was going to close spotify")]
    [InlineData("never close notepad")]
    [InlineData("we should go left here")]
    [InlineData("the next one is better")]
    [InlineData("swipe right on him")]
    [InlineData("I want to scratch that itch")]
    [InlineData("put on your shoes")]
    [InlineData("listen to me")]
    [InlineData("no no no")]
    [InlineData("never mind")]
    public void TalkDoesNothing(string said)
    {
        var running = UtteranceAccuracyTests.RunningNames.Select(App).ToList();
        Assert.Equal("none", Act(said, running));
        Assert.False(IntentParser.Parse(said) is InstantIntent or PlayMusicIntent or MediaIntent or WebSearchIntent or DesktopIntent, $"{said} -> {IntentParser.Parse(said)}");
    }
}
