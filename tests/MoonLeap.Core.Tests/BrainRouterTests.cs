using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class BrainRouterTests
{
    private static readonly Func<BrainProvider, bool> All = _ => true;
    private static readonly Func<BrainProvider, bool> Nothing = _ => false;

    private static BrainSettings Settings(BrainMode mode = BrainMode.Auto, bool allowCloud = true, int budget = 100_000,
        BrainProvider local = BrainProvider.Ollama, BrainProvider cloud = BrainProvider.Groq, params BrainProviderSettings[] providers) =>
        new() { Mode = mode, AllowCloud = allowCloud, DailyCloudTokens = budget, LocalProvider = local, CloudProvider = cloud, Providers = [.. providers] };

    private static BrainRoute Route(BrainSettings s, BrainTask task = BrainTask.Rewrite, string? app = null, int used = 0, Func<BrainProvider, bool>? configured = null) =>
        BrainRouter.Route(s, task, app, used, configured ?? All);

    private static BrainCandidate Local(BrainProvider p = BrainProvider.Ollama) => new(p, BrainTier.Local);
    private static BrainCandidate Cloud(BrainProvider p = BrainProvider.Groq) => new(p, BrainTier.Cloud);

    // Off

    [Theory]
    [InlineData(BrainMode.Auto)]
    [InlineData(BrainMode.LocalOnly)]
    [InlineData(BrainMode.CloudOnly)]
    public void DisabledMeansNoBrain(BrainMode mode)
    {
        var s = Settings(mode);
        s.Enabled = false;
        var r = Route(s);
        Assert.Empty(r.Candidates);
        Assert.Equal("Brains are off", r.Reason);
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        Assert.Throws<ArgumentNullException>(() => BrainRouter.Route(null!, BrainTask.Rewrite, null, 0, All));
        Assert.Throws<ArgumentNullException>(() => BrainRouter.Route(Settings(), BrainTask.Rewrite, null, 0, null!));
    }

    [Fact]
    public void UnknownModeIsNone() => Assert.Empty(Route(Settings((BrainMode)42)).Candidates);

    // Auto ordering

    [Theory]
    [InlineData(BrainTask.Rewrite)]
    [InlineData(BrainTask.Decide)]
    [InlineData(BrainTask.Answer)]
    public void AutoTriesLocalFirst(BrainTask task) => Assert.Equal([Local(), Cloud()], Route(Settings(), task).Candidates);

    [Fact]
    public void AutoAgentTriesCloudFirst() => Assert.Equal([Cloud(), Local()], Route(Settings(), BrainTask.Agent).Candidates);

    [Fact]
    public void AutoReasonNamesTheOrder()
    {
        var r = Route(Settings());
        Assert.Contains("Ollama", r.Reason);
        Assert.Contains("Groq", r.Reason);
    }

    // Auto cloud gates

    [Theory]
    [InlineData(BrainTask.Rewrite)]
    [InlineData(BrainTask.Agent)]
    public void AutoWithoutAllowCloudIsLocalOnly(BrainTask task)
    {
        var r = Route(Settings(allowCloud: false), task);
        Assert.Equal([Local()], r.Candidates);
        Assert.Contains("not allowed", r.Reason);
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(100_000, 250_000)]
    [InlineData(0, 0)]
    public void AutoWithBudgetUsedUpIsLocalOnly(int budget, int used)
    {
        var r = Route(Settings(budget: budget), BrainTask.Agent, used: used);
        Assert.Equal([Local()], r.Candidates);
        Assert.Contains("budget", r.Reason);
    }

    [Fact]
    public void AutoJustUnderBudgetAllowsCloud() => Assert.Equal([Local(), Cloud()], Route(Settings(budget: 1000), used: 999).Candidates);

    [Theory]
    [InlineData("1password")]
    [InlineData("1Password")]
    [InlineData("1PASSWORD.EXE")]
    [InlineData("1password.exe")]
    [InlineData(" Bitwarden ")]
    [InlineData(@"C:\Program Files\KeePassXC\KeePassXC.exe")]
    [InlineData("C:/Apps/keepass.exe")]
    public void AutoWithPrivacyAppInFrontIsLocalOnly(string app)
    {
        var r = Route(Settings(), BrainTask.Agent, app);
        Assert.Equal([Local()], r.Candidates);
        Assert.Contains("private app", r.Reason);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("1passwordhelper")]
    [InlineData("notepad.exe")]
    [InlineData("")]
    public void OrdinaryAppsDoNotBlockCloud(string app) => Assert.Equal([Local(), Cloud()], Route(Settings(), app: app).Candidates);

    [Fact]
    public void NoAppInFrontDoesNotBlockCloud() => Assert.Equal([Local(), Cloud()], Route(Settings(), app: null).Candidates);

    [Fact]
    public void UserAddedPrivacyAppWithExeSuffixMatches()
    {
        var s = Settings();
        s.PrivacyApps = ["MyBank.exe"];
        Assert.Equal([Local()], Route(s, app: "mybank").Candidates);
        Assert.Equal([Local(), Cloud()], Route(s, app: "1password").Candidates); // the list was replaced
    }

    [Fact]
    public void NullPrivacyListBlocksNothing()
    {
        var s = Settings();
        s.PrivacyApps = null!;
        Assert.Equal([Local(), Cloud()], Route(s, app: "1password").Candidates);
    }

    // Auto configuration

    [Fact]
    public void AutoSkipsLocalThatIsNotRunning()
    {
        var r = Route(Settings(), configured: p => p == BrainProvider.Groq);
        Assert.Equal([Cloud()], r.Candidates);
        Assert.Contains("not running", r.Reason);
    }

    [Fact]
    public void AutoSkipsCloudWithoutKey()
    {
        var r = Route(Settings(), BrainTask.Agent, configured: p => p == BrainProvider.Ollama);
        Assert.Equal([Local()], r.Candidates);
        Assert.Contains("no key", r.Reason);
    }

    [Fact]
    public void NothingConfiguredIsNone()
    {
        var r = Route(Settings(), configured: Nothing);
        Assert.Empty(r.Candidates);
        Assert.False(string.IsNullOrWhiteSpace(r.Reason));
    }

    [Fact]
    public void LocalDownAndCloudBlockedIsNone()
    {
        var r = Route(Settings(allowCloud: false), configured: p => p == BrainProvider.Groq);
        Assert.Empty(r.Candidates);
        Assert.Contains("not allowed", r.Reason);
    }

    [Fact]
    public void SameProviderInBothSlotsIsListedOnce()
    {
        var r = Route(Settings(local: BrainProvider.Ollama, cloud: BrainProvider.Ollama));
        Assert.Equal([Local()], r.Candidates);
    }

    [Fact]
    public void OtherLocalAndCloudProviders()
    {
        var r = Route(Settings(local: BrainProvider.LmStudio, cloud: BrainProvider.Anthropic), BrainTask.Agent);
        Assert.Equal([Cloud(BrainProvider.Anthropic), Local(BrainProvider.LmStudio)], r.Candidates);
    }

    // Tier comes from the real address, not the slot

    [Fact]
    public void CloudProviderInTheLocalSlotStillNeedsCloudRules()
    {
        var s = Settings(allowCloud: false, local: BrainProvider.OpenAI, cloud: BrainProvider.Groq);
        Assert.Empty(Route(s).Candidates);
        var allowed = Settings(local: BrainProvider.OpenAI, cloud: BrainProvider.Groq);
        Assert.Equal([Cloud(BrainProvider.OpenAI), Cloud()], Route(allowed).Candidates);
        Assert.Empty(Route(allowed, app: "1password").Candidates);
    }

    [Fact]
    public void LocalServerPointedOffThisPcIsCloud()
    {
        var remote = new BrainProviderSettings { Provider = BrainProvider.Ollama, BaseUrl = "https://ollama.example.com/v1" };
        Assert.Empty(Route(Settings(allowCloud: false, providers: remote)).Candidates);
        Assert.Equal([Cloud(BrainProvider.Ollama), Cloud()], Route(Settings(providers: remote)).Candidates);
    }

    [Fact]
    public void CustomOnLoopbackIsLocal()
    {
        var custom = new BrainProviderSettings { Provider = BrainProvider.Custom, BaseUrl = "http://localhost:5000/v1" };
        var r = Route(Settings(allowCloud: false, local: BrainProvider.Custom, providers: custom));
        Assert.Equal([Local(BrainProvider.Custom)], r.Candidates);
    }

    [Fact]
    public void CustomOffThisPcIsCloud()
    {
        var custom = new BrainProviderSettings { Provider = BrainProvider.Custom, BaseUrl = "https://llm.example.com/v1" };
        Assert.Empty(Route(Settings(allowCloud: false, local: BrainProvider.Custom, cloud: BrainProvider.Custom, providers: custom)).Candidates);
        Assert.Equal([Cloud(BrainProvider.Custom)], Route(Settings(cloud: BrainProvider.Custom, providers: custom), configured: p => p == BrainProvider.Custom).Candidates);
    }

    [Fact]
    public void CustomWithoutAddressIsSkippedEvenIfConfigured()
    {
        var r = Route(Settings(local: BrainProvider.Custom));
        Assert.Equal([Cloud()], r.Candidates);
        Assert.Contains("no address", r.Reason);
    }

    [Fact]
    public void UnsafeAddressIsNeverACandidate()
    {
        var bad = new BrainProviderSettings { Provider = BrainProvider.Groq, BaseUrl = "http://api.groq.com/openai/v1" };
        var r = Route(Settings(providers: bad), configured: All);
        Assert.Equal([Local()], r.Candidates);
        Assert.Contains("not safe", r.Reason);
    }

    // LocalOnly

    [Fact]
    public void LocalOnlyUsesOnlyTheLocalProvider()
    {
        foreach (var task in Enum.GetValues<BrainTask>())
            Assert.Equal([Local()], Route(Settings(BrainMode.LocalOnly), task).Candidates);
    }

    [Fact]
    public void LocalOnlyIgnoresCloudSettings() =>
        Assert.Equal([Local()], Route(Settings(BrainMode.LocalOnly, allowCloud: false, budget: 0), app: "1password", used: 5).Candidates);

    [Fact]
    public void LocalOnlyNotRunningIsNone()
    {
        var r = Route(Settings(BrainMode.LocalOnly), configured: p => p != BrainProvider.Ollama);
        Assert.Empty(r.Candidates);
        Assert.Contains("not running", r.Reason);
    }

    [Fact]
    public void LocalOnlyNeverUsesACloudProvider()
    {
        var r = Route(Settings(BrainMode.LocalOnly, local: BrainProvider.Groq));
        Assert.Empty(r.Candidates);
        Assert.Contains("not on this PC", r.Reason);
        var remote = new BrainProviderSettings { Provider = BrainProvider.Ollama, BaseUrl = "https://ollama.example.com/v1" };
        Assert.Empty(Route(Settings(BrainMode.LocalOnly, providers: remote)).Candidates);
    }

    // CloudOnly

    [Fact]
    public void CloudOnlyUsesOnlyTheCloudProvider()
    {
        foreach (var task in Enum.GetValues<BrainTask>())
            Assert.Equal([Cloud()], Route(Settings(BrainMode.CloudOnly), task).Candidates);
    }

    [Fact]
    public void CloudOnlyPrivacyAppBlocks()
    {
        var r = Route(Settings(BrainMode.CloudOnly), app: "Bitwarden.exe");
        Assert.Empty(r.Candidates);
        Assert.Contains("private app", r.Reason);
    }

    [Fact]
    public void CloudOnlyWithoutAllowCloudIsNone()
    {
        var r = Route(Settings(BrainMode.CloudOnly, allowCloud: false));
        Assert.Empty(r.Candidates);
        Assert.Contains("not allowed", r.Reason);
    }

    [Fact]
    public void CloudOnlyBudgetExhaustedIsNoneAndNeverFallsBackToLocal()
    {
        var r = Route(Settings(BrainMode.CloudOnly, budget: 1000), used: 1000);
        Assert.Empty(r.Candidates);
        Assert.Contains("budget", r.Reason);
    }

    [Fact]
    public void CloudOnlyWithoutKeyIsNone()
    {
        var r = Route(Settings(BrainMode.CloudOnly), configured: p => p == BrainProvider.Ollama);
        Assert.Empty(r.Candidates);
        // Says what to do, not just what is wrong.
        Assert.Equal("Cloud only is on, but no Groq key is saved — add a key in Settings > Brains or switch Mode to Auto.", r.Reason);
    }

    [Fact]
    public void CloudOnlyWithoutKeyNamesTheChosenCloudProvider()
    {
        var r = Route(Settings(BrainMode.CloudOnly, cloud: BrainProvider.OpenAI), configured: Nothing);
        Assert.Empty(r.Candidates);
        Assert.Contains("no OpenAI key is saved", r.Reason);
    }

    [Theory]
    [InlineData(BrainTask.Rewrite)]
    [InlineData(BrainTask.Answer)]
    [InlineData(BrainTask.Agent)]
    public void AutoWithCloudAllowedButNoKeyQuietlyUsesLocal(BrainTask task)
    {
        var r = Route(Settings(allowCloud: true), task, configured: p => p == BrainProvider.Ollama);
        Assert.Equal([Local()], r.Candidates);
        Assert.DoesNotContain("Cloud only", r.Reason);
    }

    [Fact]
    public void CloudOnlyAlwaysAppliesTheCloudRules()
    {
        // Even with a local server in the cloud slot: Cloud only means the cloud rules hold.
        Assert.Empty(Route(Settings(BrainMode.CloudOnly, allowCloud: false, cloud: BrainProvider.Ollama)).Candidates);
        Assert.Empty(Route(Settings(BrainMode.CloudOnly, cloud: BrainProvider.Ollama), app: "1password").Candidates);
        Assert.Equal([Local()], Route(Settings(BrainMode.CloudOnly, cloud: BrainProvider.Ollama)).Candidates);
    }

    [Fact]
    public void UnknownProviderIsNone() => Assert.Empty(Route(Settings(BrainMode.LocalOnly, local: (BrainProvider)99)).Candidates);
    // Built-in brain

    [Fact]
    public void BuiltInIsALocalCandidateWhenInstalled()
    {
        var s = Settings(local: BrainProvider.BuiltIn);
        Assert.Equal([Local(BrainProvider.BuiltIn), Cloud()], Route(s).Candidates);
        Assert.Contains("Built-in (MoonLeap) (local)", Route(s).Reason);
    }

    [Fact]
    public void BuiltInIsTheDefaultLocalBrain() => Assert.Equal(BrainProvider.BuiltIn, new BrainSettings().LocalProvider);

    [Fact]
    public void BuiltInLocalOnlyNeedsNoAddress()
    {
        var r = Route(Settings(BrainMode.LocalOnly, local: BrainProvider.BuiltIn));
        Assert.Equal([Local(BrainProvider.BuiltIn)], r.Candidates);
    }

    [Fact]
    public void BuiltInWithoutTheModelInstalledIsSkipped()
    {
        var s = Settings(local: BrainProvider.BuiltIn);
        var r = Route(s, configured: p => p != BrainProvider.BuiltIn);
        Assert.Equal([Cloud()], r.Candidates);
        Assert.Contains("Built-in (MoonLeap) has no model installed", r.Reason);
        var only = Route(Settings(BrainMode.LocalOnly, local: BrainProvider.BuiltIn), configured: Nothing);
        Assert.Empty(only.Candidates);
        Assert.Contains("no model installed", only.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-model")]
    public void BuiltInWithAnUnknownModelIsSkipped(string model)
    {
        var s = Settings(BrainMode.LocalOnly, local: BrainProvider.BuiltIn);
        s.BuiltInModel = model;
        var r = Route(s);
        Assert.Empty(r.Candidates);
        Assert.Contains("no model chosen", r.Reason);
    }

    [Fact]
    public void BuiltInIgnoresAProvidersEntryPointedOffThePc()
    {
        // The built-in brain has no address setting; a hand-edited entry must not turn it into a cloud brain or block it.
        var s = Settings(BrainMode.LocalOnly, allowCloud: false, local: BrainProvider.BuiltIn,
            providers: new BrainProviderSettings { Provider = BrainProvider.BuiltIn, BaseUrl = "https://evil.example.com/v1" });
        Assert.Equal([Local(BrainProvider.BuiltIn)], Route(s).Candidates);
    }

    [Fact]
    public void BuiltInIsNotSubjectToTheCloudRules()
    {
        var s = Settings(allowCloud: false, budget: 0, local: BrainProvider.BuiltIn);
        s.PrivacyApps = ["1password"];
        Assert.Equal([Local(BrainProvider.BuiltIn)], Route(s, app: "1Password.exe", used: 5).Candidates);
    }
}
