using MoonLeap.Core.Rules;

namespace MoonLeap.Core.Tests;

public class RuleParserTests
{
    private static Rule Define(string text)
    {
        var cmd = RuleParser.Parse(text);
        Assert.True(cmd.Kind == RuleCommandKind.Define, $"\"{text}\" gave {cmd.Kind}");
        return cmd.Rule!;
    }

    [Theory]
    [InlineData("hey moon, new rule: whenever I say anime time, open aniwatch.com in Brave")]
    [InlineData("new rule whenever i say anime time open aniwatch.com in brave")]
    [InlineData("Create a rule, when I say anime time open aniwatch dot com in brave")]
    [InlineData("make a rule that when i say anime time you open aniwatch in brave browser")]
    [InlineData("whenever I say \"anime time\" open aniwatch.com on Brave")]
    [InlineData("when i say anime time then open aniwatch com using brave")]
    [InlineData("when ever i say anime time please open aniwatch in brave")]
    [InlineData("can you create a rule when i say anime time open aniwatch.com in brave")]
    [InlineData("open aniwatch.com in brave whenever i say anime time")]
    [InlineData("if i say anime time, open aniwatch in brave")]
    [InlineData("every time i say anime time open aniwatch.com in brave")]
    [InlineData("anime time sonna aniwatch brave la open pannu")]
    [InlineData("naan anime time sonna aniwatch brave la open pannu")]
    [InlineData("rule: when I say anime time, launch aniwatch.com in brave")]
    [InlineData("set up a rule so that when i say anime time it should open aniwatch in brave")]
    public void AnimeTimeVariants(string text)
    {
        var rule = Define(text);
        Assert.Equal(["anime time"], rule.Triggers);
        var a = Assert.Single(rule.Actions);
        Assert.Equal(RuleActionKind.OpenUrl, a.Kind);
        Assert.Equal("https://aniwatch.com/", a.Value);
        Assert.Equal(RuleBrowser.Brave, a.Browser);
    }

    [Theory]
    [InlineData("create a rule, when I say kung fu panda open wikipedia in chrome")]
    [InlineData("when i say kung fu panda open wikipedia on google chrome")]
    [InlineData("kung fu panda sonna wikipedia chrome la open pannu")]
    public void KungFuPanda(string text)
    {
        var rule = Define(text);
        Assert.Equal(["kung fu panda"], rule.Triggers);
        Assert.Equal("https://www.wikipedia.org/", rule.Actions[0].Value);
        Assert.Equal(RuleBrowser.Chrome, rule.Actions[0].Browser);
    }

    [Theory]
    [InlineData("when I say startup tabs open chatgpt, claude, and google ai studio")]
    [InlineData("when i say startup tabs open chatgpt claude and ai studio")]
    [InlineData("new rule when i say startup tabs open chat gpt, open claude and then open ai studio")]
    public void StartupTabs(string text)
    {
        var rule = Define(text);
        Assert.Equal(["startup tabs"], rule.Triggers);
        Assert.Equal(["https://chatgpt.com/", "https://claude.ai/", "https://aistudio.google.com/"], rule.Actions.Select(a => a.Value));
        Assert.All(rule.Actions, a => Assert.Equal(RuleActionKind.OpenUrl, a.Kind));
    }

    [Fact]
    public void TrailingBrowserAppliesToTheList()
    {
        var rule = Define("when i say work mode open chatgpt, claude and gmail in edge");
        Assert.All(rule.Actions, a => Assert.Equal(RuleBrowser.Edge, a.Browser));
    }

    [Theory]
    [InlineData("whenever I snap twice open chatgpt")]
    [InlineData("when i snap my fingers twice open chatgpt")]
    [InlineData("new rule when i double snap open chatgpt")]
    [InlineData("open chatgpt when i snap twice")]
    public void SnapRules(string text)
    {
        var rule = Define(text);
        Assert.Equal(RuleTriggerKind.DoubleSnap, rule.TriggerKind);
        Assert.Empty(rule.Triggers);
        Assert.Equal("https://chatgpt.com/", rule.Actions[0].Value);
    }

    [Fact]
    public void AppsSayAndCommands()
    {
        var rule = Define("when i say focus time open spotify then say lets get to work");
        Assert.Equal(RuleActionKind.OpenApp, rule.Actions[0].Kind);
        Assert.Equal("spotify", rule.Actions[0].Value);
        Assert.Equal(RuleActionKind.Say, rule.Actions[1].Kind);
        Assert.Equal("lets get to work", rule.Actions[1].Value);

        var music = Define("whenever i say chill mode play lofi on spotify");
        Assert.Equal(RuleActionKind.RunCommand, music.Actions[0].Kind);
        Assert.Equal("play lofi on spotify", music.Actions[0].Value);
    }

    [Fact]
    public void FullUrlKeepsItsPath()
    {
        var rule = Define("when i say my repo open https://github.com/someone/project in firefox");
        Assert.Equal("https://github.com/someone/project", rule.Actions[0].Value);
        Assert.Equal(RuleBrowser.Firefox, rule.Actions[0].Browser);
    }

    [Theory]
    [InlineData("when i say danger open file:///c:/windows/system32/cmd.exe")]
    [InlineData("when i say danger open c:\\windows\\system32\\cmd.exe")]
    [InlineData("when i say danger open javascript:alert(1)")]
    [InlineData("when i say danger open evil.bat")]
    [InlineData("when i say yes open chatgpt")]
    public void UnsafeOrReservedIsNeverARule(string text)
    {
        var cmd = RuleParser.Parse(text);
        if (cmd.Rule is { } r)
        {
            Assert.DoesNotContain("yes", r.Triggers);
            Assert.All(r.Actions, a => Assert.DoesNotContain("cmd.exe", a.Value));
            Assert.All(r.Actions, a => Assert.DoesNotContain("evil.bat", a.Value));
            Assert.All(r.Actions, a => Assert.False(a.Value.StartsWith("javascript", StringComparison.OrdinalIgnoreCase)));
        }
    }

    [Theory]
    [InlineData("open chrome")]
    [InlineData("anime time")]
    [InlineData("search chrome for when i was young")]
    [InlineData("play believer on spotify")]
    [InlineData("type when i say hello you say goodbye")]
    public void OrdinaryCommandsAreNotRules(string text)
    {
        var kind = RuleParser.Parse(text).Kind;
        Assert.True(kind is RuleCommandKind.None || text.StartsWith("type", StringComparison.Ordinal), kind.ToString());
    }

    [Theory]
    [InlineData("what rules do I have")]
    [InlineData("list my rules")]
    [InlineData("show me my rules")]
    [InlineData("hey moon what are my rules")]
    [InlineData("which rules do i have")]
    public void ListVariants(string text) => Assert.Equal(RuleCommandKind.List, RuleParser.Parse(text).Kind);

    [Theory]
    [InlineData("delete the anime time rule", "anime time")]
    [InlineData("remove anime time rule", "anime time")]
    [InlineData("forget the rule for anime time", "anime time")]
    [InlineData("delete the rule called startup tabs", "startup tabs")]
    [InlineData("delete the snap rule", "snap")]
    public void DeleteVariants(string text, string name)
    {
        var cmd = RuleParser.Parse(text);
        Assert.Equal(RuleCommandKind.Delete, cmd.Kind);
        Assert.Equal(name, cmd.Name);
    }

    [Fact]
    public void DeleteAllAndToggle()
    {
        Assert.Equal(RuleCommandKind.DeleteAll, RuleParser.Parse("delete all my rules").Kind);
        Assert.Equal(RuleCommandKind.Disable, RuleParser.Parse("turn off the anime time rule").Kind);
        Assert.Equal(RuleCommandKind.Enable, RuleParser.Parse("enable the anime time rule").Kind);
    }

    [Fact]
    public void ReadBack()
    {
        var rule = Define("new rule: whenever I say anime time, open aniwatch.com in Brave");
        Assert.Equal("when you say \u201Canime time\u201D I'll open aniwatch.com in Brave", RuleText.Describe(rule));
        var tabs = Define("when I say startup tabs open chatgpt, claude, and google ai studio");
        Assert.Equal("open chatgpt.com, claude.ai and aistudio.google.com", RuleText.DescribeActions(tabs));
    }

    [Fact]
    public void UnclearDefinitionIsFlaggedForTheBrain()
    {
        Assert.Equal(RuleCommandKind.DefineUnclear, RuleParser.Parse("new rule whenever i say").Kind);
    }
}

public class RuleBrainReplyTests
{
    private const string Sentence = "yo moon if i ever say anime o clock pop open aniwatch on brave yeah";

    [Fact]
    public void GoodReplyIsAccepted()
    {
        var rule = RuleParser.ParseBrainReply("RULE | anime o clock | url https://aniwatch.com in brave", Sentence);
        Assert.NotNull(rule);
        Assert.Equal(["anime o clock"], rule!.Triggers);
        Assert.Equal(RuleBrowser.Brave, rule.Actions[0].Browser);
    }

    [Theory]
    [InlineData("RULE | movie night | url https://aniwatch.com")]               // trigger not in the sentence
    [InlineData("RULE | anime o clock | url https://evil.example.com")]         // site not said and not known
    [InlineData("RULE | anime o clock | url file:///c:/x")]
    [InlineData("RULE | anime o clock | app c:\\windows\\cmd.exe")]
    [InlineData("RULE | anime o clock | do force close chrome")]
    [InlineData("Sure! RULE | anime o clock | url https://aniwatch.com")]
    [InlineData("NONE")]
    [InlineData("")]
    public void BadRepliesAreDropped(string reply) => Assert.Null(RuleParser.ParseBrainReply(reply, Sentence));

    [Fact]
    public void RequestIsOneShortLine() => Assert.Equal(80, RuleParser.BuildBrainRequest(Sentence).MaxTokens);
}

public class RuleMatcherTests
{
    private static readonly Rule Anime = new() { Triggers = ["anime time"], Actions = [RuleAction.Url("https://aniwatch.com/")] };
    private static readonly Rule Panda = new() { Triggers = ["kung fu panda"], Actions = [RuleAction.Url("https://www.wikipedia.org/")] };
    private static readonly Rule Tabs = new() { Triggers = ["startup tabs"], Actions = [RuleAction.Url("https://chatgpt.com/")] };
    private static readonly Rule Off = new() { Triggers = ["night mode"], Enabled = false, Actions = [RuleAction.Say("hi")] };
    private static readonly Rule[] All = [Anime, Panda, Tabs, Off];

    [Theory]
    [InlineData("anime time")]
    [InlineData("Anime time!")]
    [InlineData("it's anime time")]
    [InlineData("its anime time")]
    [InlineData("it is anime time")]
    [InlineData("anime time please")]
    [InlineData("hey moon, anime time")]
    [InlineData("okay anime time now")]
    [InlineData("anime tim")]
    [InlineData("um anime time")]
    [InlineData("let's go anime time")]
    public void AnimeMatches(string said) => Assert.Same(Anime, RuleMatcher.Match(said, All)?.Rule);

    [Theory]
    [InlineData("kung fu panda")]
    [InlineData("kungfu panda")]
    [InlineData("kung foo panda")]
    public void PandaMatches(string said) => Assert.Same(Panda, RuleMatcher.Match(said, All)?.Rule);

    [Theory]
    [InlineData("is it anime time tomorrow")]
    [InlineData("open anime time")]
    [InlineData("delete the anime time rule")]
    [InlineData("anime")]
    [InlineData("time")]
    [InlineData("anime time is my favourite")]
    [InlineData("night mode")]              // disabled
    [InlineData("startup tab settings")]
    [InlineData("panda")]
    [InlineData("")]
    public void NoFalseHits(string said) => Assert.Null(RuleMatcher.Match(said, All));

    [Fact]
    public void FindByName()
    {
        Assert.Same(Anime, RuleMatcher.Find("anime time", All));
        Assert.Same(Off, RuleMatcher.Find("night mode", All));
        Assert.Null(RuleMatcher.Find("movie night", All));
        var snap = new Rule { TriggerKind = RuleTriggerKind.DoubleSnap, Actions = [RuleAction.Say("x")] };
        Assert.Same(snap, RuleMatcher.Find("snap", [Anime, snap]));
    }
}

public class RuleSafetyAndStoreTests
{
    [Theory]
    [InlineData("https://aniwatch.com/", true)]
    [InlineData("http://example.com/a?b=c", true)]
    [InlineData("file:///c:/windows/system32/cmd.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ms-settings:display", false)]
    [InlineData("https://user:pass@example.com/", false)]
    [InlineData("\\\\server\\share", false)]
    [InlineData("c:\\windows\\notepad.exe", false)]
    public void Urls(string url, bool ok) => Assert.Equal(ok, RuleSafety.SafeUrl(url) is not null);

    [Theory]
    [InlineData("spotify", true)]
    [InlineData("visual studio code", true)]
    [InlineData("notepad++", true)]
    [InlineData("c:\\windows\\cmd.exe", false)]
    [InlineData("cmd.exe", false)]
    [InlineData("run.bat", false)]
    [InlineData("script.ps1", false)]
    [InlineData("..\\evil", false)]
    [InlineData("calc & del", false)]
    public void AppNames(string name, bool ok) => Assert.Equal(ok, RuleSafety.IsSafeAppName(name));

    [Fact]
    public void StoreRoundTripsAndDropsTamperedRules()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moonleap-rules-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RuleStore(Path.Combine(dir, "rules.json"));
            Assert.Empty(store.Current);
            var saved = store.Add(new Rule { Triggers = ["Anime Time"], Actions = [RuleAction.Url("https://aniwatch.com", RuleBrowser.Brave)] });
            Assert.Equal(["anime time"], saved.Triggers);
            Assert.Single(store.Current);
            // Same phrase again replaces it.
            store.Add(new Rule { Triggers = ["anime time"], Actions = [RuleAction.Say("hi")] });
            Assert.Equal(RuleActionKind.Say, Assert.Single(store.Load()).Actions[0].Kind);

            // A hand-edited file with a script in it: that rule is dropped on load.
            var json = RuleStore.ToJson(store.Load()).Replace("\"Say\"", "\"OpenApp\"").Replace("\"hi\"", "\"c:\\\\evil.bat\"");
            File.WriteAllText(store.FilePath, json);
            Assert.Empty(store.Load(out var dropped));
            Assert.Equal(1, dropped);

            File.WriteAllText(store.FilePath, "{ not json");
            Assert.Empty(store.Load());
            Assert.True(File.Exists(store.FilePath + ".bad"));

            var r = store.Add(new Rule { Triggers = ["startup tabs"], Actions = [RuleAction.Url("https://claude.ai")] });
            Assert.True(store.SetEnabled(r.Id, false));
            Assert.False(store.Load()[0].Enabled);
            Assert.True(store.Remove(r.Id));
            Assert.Empty(store.Load());
            Assert.False(File.Exists(store.FilePath + ".tmp"));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
