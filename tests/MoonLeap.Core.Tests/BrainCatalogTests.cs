using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class BrainCatalogTests
{
    private static BrainSettings With(params BrainProviderSettings[] providers) => new() { Providers = [.. providers] };

    [Theory]
    [InlineData(BrainProvider.Ollama, BrainTier.Local)]
    [InlineData(BrainProvider.LmStudio, BrainTier.Local)]
    [InlineData(BrainProvider.LlamaServer, BrainTier.Local)]
    [InlineData(BrainProvider.Groq, BrainTier.Cloud)]
    [InlineData(BrainProvider.OpenAI, BrainTier.Cloud)]
    [InlineData(BrainProvider.OpenRouter, BrainTier.Cloud)]
    [InlineData(BrainProvider.Gemini, BrainTier.Cloud)]
    [InlineData(BrainProvider.Anthropic, BrainTier.Cloud)]
    [InlineData(BrainProvider.Custom, BrainTier.Cloud)] // address unknown: fail closed
    [InlineData(BrainProvider.BuiltIn, BrainTier.Local)]
    public void TierOfProvider(BrainProvider p, BrainTier tier) => Assert.Equal(tier, BrainCatalog.TierOf(p));

    [Theory]
    [InlineData(BrainProvider.Custom, "http://127.0.0.1:5000/v1", BrainTier.Local)]
    [InlineData(BrainProvider.Custom, "http://localhost:5000/v1", BrainTier.Local)]
    [InlineData(BrainProvider.Custom, "http://LOCALHOST:5000/v1", BrainTier.Local)]
    [InlineData(BrainProvider.Custom, "http://[::1]:5000/v1", BrainTier.Local)]
    [InlineData(BrainProvider.Custom, "https://my-llm.example.com/v1", BrainTier.Cloud)]
    [InlineData(BrainProvider.Custom, "http://localhost.evil.com/v1", BrainTier.Cloud)]
    [InlineData(BrainProvider.Custom, "", BrainTier.Cloud)]
    [InlineData(BrainProvider.Custom, "not a url", BrainTier.Cloud)]
    [InlineData(BrainProvider.Ollama, "", BrainTier.Local)]
    [InlineData(BrainProvider.Ollama, "http://127.0.0.1:11434/v1", BrainTier.Local)]
    [InlineData(BrainProvider.Ollama, "https://ollama.example.com/v1", BrainTier.Cloud)] // a "local" server pointed off this PC
    [InlineData(BrainProvider.LmStudio, "https://lm.example.com/v1", BrainTier.Cloud)]
    [InlineData(BrainProvider.Groq, "http://127.0.0.1:9999/v1", BrainTier.Cloud)] // cloud providers stay cloud
    [InlineData(BrainProvider.OpenAI, "", BrainTier.Cloud)]
    [InlineData(BrainProvider.BuiltIn, "", BrainTier.Local)] // MoonLeap starts it on 127.0.0.1 itself
    [InlineData(BrainProvider.BuiltIn, BrainCatalog.BuiltInAddress, BrainTier.Local)]
    [InlineData(BrainProvider.BuiltIn, "https://anything.example.com/v1", BrainTier.Local)]
    public void TierOfProviderAndUrl(BrainProvider p, string url, BrainTier tier) => Assert.Equal(tier, BrainCatalog.TierOf(p, url));

    [Theory]
    [InlineData(BrainProvider.Ollama, "http://127.0.0.1:11434/v1")]
    [InlineData(BrainProvider.LmStudio, "http://127.0.0.1:1234/v1")]
    [InlineData(BrainProvider.LlamaServer, "http://127.0.0.1:8080/v1")]
    [InlineData(BrainProvider.Groq, "https://api.groq.com/openai/v1")]
    [InlineData(BrainProvider.OpenAI, "https://api.openai.com/v1")]
    [InlineData(BrainProvider.OpenRouter, "https://openrouter.ai/api/v1")]
    [InlineData(BrainProvider.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai")]
    [InlineData(BrainProvider.Anthropic, "https://api.anthropic.com/v1")]
    [InlineData(BrainProvider.Custom, "")]
    [InlineData(BrainProvider.BuiltIn, "")]
    public void DefaultBaseUrls(BrainProvider p, string url) => Assert.Equal(url, BrainCatalog.DefaultBaseUrl(p));

    [Fact]
    public void EveryDefaultBaseUrlIsSafeExceptCustomAndBuiltIn()
    {
        foreach (var p in Enum.GetValues<BrainProvider>())
            Assert.Equal(p is not (BrainProvider.Custom or BrainProvider.BuiltIn), BrainCatalog.IsSafeBaseUrl(BrainCatalog.DefaultBaseUrl(p)));
    }

    [Fact]
    public void DefaultModelsAreOnlyAnthropic()
    {
        foreach (var p in Enum.GetValues<BrainProvider>())
            Assert.Equal(p == BrainProvider.Anthropic ? "claude-haiku-5-5" : "", BrainCatalog.DefaultModel(p));
    }

    [Theory]
    [InlineData(BrainProvider.Ollama, "Ollama")]
    [InlineData(BrainProvider.LmStudio, "LM Studio")]
    [InlineData(BrainProvider.LlamaServer, "llama.cpp server")]
    [InlineData(BrainProvider.Groq, "Groq")]
    [InlineData(BrainProvider.OpenAI, "OpenAI")]
    [InlineData(BrainProvider.OpenRouter, "OpenRouter")]
    [InlineData(BrainProvider.Gemini, "Google Gemini")]
    [InlineData(BrainProvider.Anthropic, "Anthropic (Claude)")]
    [InlineData(BrainProvider.Custom, "Custom (OpenAI-compatible)")]
    [InlineData(BrainProvider.BuiltIn, "Built-in (MoonLeap)")]
    public void DisplayNames(BrainProvider p, string name) => Assert.Equal(name, BrainCatalog.DisplayName(p));

    [Theory]
    [InlineData(BrainProvider.Ollama, false)]
    [InlineData(BrainProvider.LmStudio, false)]
    [InlineData(BrainProvider.LlamaServer, false)]
    [InlineData(BrainProvider.Groq, true)]
    [InlineData(BrainProvider.OpenAI, true)]
    [InlineData(BrainProvider.OpenRouter, true)]
    [InlineData(BrainProvider.Gemini, true)]
    [InlineData(BrainProvider.Anthropic, true)]
    [InlineData(BrainProvider.Custom, false)]
    [InlineData(BrainProvider.BuiltIn, false)]
    public void NeedsKey(BrainProvider p, bool needs) => Assert.Equal(needs, BrainCatalog.NeedsKey(p));

    [Fact]
    public void OnlyAnthropicUsesAnthropicApi()
    {
        foreach (var p in Enum.GetValues<BrainProvider>())
            Assert.Equal(p == BrainProvider.Anthropic, BrainCatalog.UsesAnthropicApi(p));
    }

    [Theory]
    [InlineData("https://api.groq.com/openai/v1")]
    [InlineData("HTTPS://API.GROQ.COM/openai/v1")]
    [InlineData("https://my-llm.example.com")]
    [InlineData("https://10.0.0.5:8443/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    [InlineData("http://127.0.0.1:11434/v1/")]
    [InlineData("http://localhost:1234/v1")]
    [InlineData("http://LocalHost:1234/v1")]
    [InlineData("http://[::1]:8080/v1")]
    [InlineData("  https://api.openai.com/v1  ")]
    public void SafeUrls(string url) => Assert.True(BrainCatalog.IsSafeBaseUrl(url));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("api.openai.com/v1")] // relative
    [InlineData("/v1")]
    [InlineData("http://api.openai.com/v1")] // plain http off this PC
    [InlineData("http://192.168.1.20:11434/v1")] // LAN over http
    [InlineData("http://localhost.evil.com/v1")]
    [InlineData("http://127.0.0.1.evil.com/v1")]
    [InlineData("http://127.0.0.1@evil.com/v1")] // userinfo trick: the host is evil.com
    [InlineData("https://user:pass@api.openai.com/v1")]
    [InlineData("https://user@api.openai.com/v1")]
    [InlineData("ftp://127.0.0.1/v1")]
    [InlineData("file:///C:/models")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ws://127.0.0.1:8080/v1")]
    [InlineData("https://api.openai.com/v1?key=abc")]
    [InlineData("https://api.openai.com/v1#frag")]
    [InlineData("http://0.0.0.0:11434/v1")]
    public void UnsafeUrls(string url) => Assert.False(BrainCatalog.IsSafeBaseUrl(url));

    [Fact]
    public void NullUrlIsUnsafe() => Assert.False(BrainCatalog.IsSafeBaseUrl(null!));

    [Fact]
    public void ResolveFallsBackToDefaults()
    {
        var r = BrainCatalog.Resolve(new BrainSettings(), BrainProvider.Anthropic);
        Assert.Equal(("https://api.anthropic.com/v1", "claude-haiku-5-5"), r);
        Assert.Equal(("http://127.0.0.1:11434/v1", ""), BrainCatalog.Resolve(new BrainSettings(), BrainProvider.Ollama));
    }

    [Fact]
    public void ResolveUsesTheUsersChoice()
    {
        var s = With(new BrainProviderSettings { Provider = BrainProvider.Ollama, Model = " llama3.2:3b ", BaseUrl = "http://localhost:11500/v1/" });
        Assert.Equal(("http://localhost:11500/v1", "llama3.2:3b"), BrainCatalog.Resolve(s, BrainProvider.Ollama));
        // Other providers are untouched.
        Assert.Equal(("http://127.0.0.1:1234/v1", ""), BrainCatalog.Resolve(s, BrainProvider.LmStudio));
    }

    [Fact]
    public void ResolveEmptyChoiceMeansDefault()
    {
        var s = With(new BrainProviderSettings { Provider = BrainProvider.Groq, Model = "", BaseUrl = "  " });
        Assert.Equal(("https://api.groq.com/openai/v1", ""), BrainCatalog.Resolve(s, BrainProvider.Groq));
    }

    [Fact]
    public void ResolveRejectsAnUnsafeAddress()
    {
        var s = With(new BrainProviderSettings { Provider = BrainProvider.OpenAI, BaseUrl = "http://api.openai.com/v1" });
        Assert.Null(BrainCatalog.Resolve(s, BrainProvider.OpenAI));
        var u = With(new BrainProviderSettings { Provider = BrainProvider.Custom, BaseUrl = "https://me:secret@llm.example.com/v1" });
        Assert.Null(BrainCatalog.Resolve(u, BrainProvider.Custom));
    }

    [Fact]
    public void ResolveCustomNeedsAnAddress()
    {
        Assert.Null(BrainCatalog.Resolve(new BrainSettings(), BrainProvider.Custom));
        var s = With(new BrainProviderSettings { Provider = BrainProvider.Custom, BaseUrl = "https://llm.example.com/v1", Model = "my-model" });
        Assert.Equal(("https://llm.example.com/v1", "my-model"), BrainCatalog.Resolve(s, BrainProvider.Custom));
    }

    [Fact]
    public void ResolveToleratesNullEntries()
    {
        var s = new BrainSettings { Providers = [null!, new BrainProviderSettings { Provider = BrainProvider.Groq, Model = null!, BaseUrl = null! }] };
        Assert.Equal(("https://api.groq.com/openai/v1", ""), BrainCatalog.Resolve(s, BrainProvider.Groq));
        Assert.NotNull(BrainCatalog.Resolve(new BrainSettings { Providers = null! }, BrainProvider.Groq));
    }

    [Fact]
    public void ResolveBuiltInGivesTheSentinelAndTheChosenModel()
    {
        Assert.Equal((BrainCatalog.BuiltInAddress, "gemma-4-e2b"), BrainCatalog.Resolve(new BrainSettings(), BrainProvider.BuiltIn));
        // A Providers entry for the built-in brain (hand-edited settings.json) cannot point it anywhere else.
        var s = With(new BrainProviderSettings { Provider = BrainProvider.BuiltIn, BaseUrl = "https://evil.example.com/v1", Model = "x" });
        s.BuiltInModel = " qwen3-4b ";
        Assert.Equal((BrainCatalog.BuiltInAddress, "qwen3-4b"), BrainCatalog.Resolve(s, BrainProvider.BuiltIn));
        s.BuiltInModel = null!;
        Assert.Equal((BrainCatalog.BuiltInAddress, ""), BrainCatalog.Resolve(s, BrainProvider.BuiltIn));
    }

    [Fact]
    public void BuiltInAddressIsNeverASafeUrl() => Assert.False(BrainCatalog.IsSafeBaseUrl(BrainCatalog.BuiltInAddress));

    [Fact]
    public void ResolveNullSettingsThrows() => Assert.Throws<ArgumentNullException>(() => BrainCatalog.Resolve(null!, BrainProvider.Groq));
}
