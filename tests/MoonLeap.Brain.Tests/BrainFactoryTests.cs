using System.Text.Json;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain.Tests;

public class BrainFactoryTests
{
    [Fact]
    public void AnthropicGetsTheMessagesBrainEverythingElseTheOpenAiOne()
    {
        var http = new HttpClient(new FakeHandler(() => FakeHandler.Json("{}")));
        Assert.IsType<AnthropicBrain>(BrainFactory.Create(BrainProvider.Anthropic, BrainTier.Cloud, "https://api.anthropic.com/v1", "m", "k", http, TimeSpan.FromSeconds(5)));
        foreach (var p in Enum.GetValues<BrainProvider>().Where(p => p != BrainProvider.Anthropic))
        {
            var brain = BrainFactory.Create(p, BrainTier.Local, "http://127.0.0.1:1/v1", "m", null, http, TimeSpan.FromSeconds(5));
            Assert.IsType<OpenAiCompatBrain>(brain);
            Assert.Equal(p, brain.Provider);
            Assert.Equal(BrainTier.Local, brain.Tier);
            Assert.Equal("m", brain.Model);
        }
    }

    [Fact]
    public void CreateNeverThrowsForABadAddress()
    {
        var http = new HttpClient(new FakeHandler(() => FakeHandler.Json("{}")));
        var brain = BrainFactory.Create(BrainProvider.Custom, BrainTier.Cloud, "ftp://nope", "m", "k", http, TimeSpan.FromSeconds(5));
        Assert.NotNull(brain);
    }

    [Fact]
    public async Task ListModelsUsesTheProvidersDialect()
    {
        var h = new FakeHandler(() => FakeHandler.Json("{\"data\":[{\"id\":\"b\"},{\"id\":\"a\"}]}"));
        var http = new HttpClient(h);
        Assert.Equal(["a", "b"], await BrainFactory.ListModelsAsync(BrainProvider.Groq, "https://api.groq.com/openai/v1", "gsk_x", http, CancellationToken.None));
        Assert.NotNull(h.Last.Headers.Authorization);
        Assert.Equal(["b", "a"], await BrainFactory.ListModelsAsync(BrainProvider.Anthropic, "https://api.anthropic.com/v1", "sk-ant-x", http, CancellationToken.None));
        Assert.True(h.Last.Headers.Contains("x-api-key"));
    }

    /// <summary>
    /// The test project turns off reflection-based JSON (JsonSerializerIsReflectionEnabledByDefault=false), so these
    /// round trips only work through the source-generated BrainJsonContext, as under Native AOT.
    /// </summary>
    [Fact]
    public void RequestBodiesComeFromTheSourceGeneratedContext()
    {
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
        var body = JsonSerializer.Serialize(new OpenAiChatRequest
        {
            Model = "m",
            Messages = [new WireMessage { Role = "user", Content = "hi" }],
            MaxTokens = 5,
        }, BrainJsonContext.Default.OpenAiChatRequest);
        Assert.Equal("{\"model\":\"m\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}],\"max_tokens\":5,\"temperature\":0,\"stream\":false}", body);

        var anthropic = JsonSerializer.Serialize(new AnthropicRequest { Model = "c", MaxTokens = 1, System = "s" }, BrainJsonContext.Default.AnthropicRequest);
        Assert.Contains("\"system\":\"s\"", anthropic);
        Assert.DoesNotContain("stop_sequences", anthropic);
    }

    [Fact]
    public void SanitizeRedactsBeforeCutting()
    {
        var key = "sk-proj-abcdefghijklmnop";
        var text = new string('.', 195) + key;
        var clean = BrainHttp.Sanitize(text, key);
        Assert.DoesNotContain("sk-proj", clean);
        Assert.DoesNotContain("abcdef", clean);
        Assert.True(clean.Length <= BrainHttp.MaxErrorChars + 3);
    }
}
