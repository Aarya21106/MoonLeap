using System.Text.Json;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain.Tests;

/// <summary>Screenshots for vision models: the content-array shapes of both dialects, and the limits the clients enforce.</summary>
public class VisionRequestTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
    private static readonly string Base64 = Convert.ToBase64String(Jpeg);

    private static BrainRequest WithImage(params BrainImage[] images) => new(
        [new BrainMessage("system", "You see the screen."), new BrainMessage("user", "what is this", images)], MaxTokens: 50);

    private static OpenAiCompatBrain OpenAi(FakeHandler h) =>
        new(BrainProvider.Ollama, BrainTier.Local, "http://127.0.0.1:11434/v1", "gemma4:e2b", null, new HttpClient(h), TimeSpan.FromSeconds(5));

    private static AnthropicBrain Anthropic(FakeHandler h) =>
        new(BrainTier.Cloud, "https://api.anthropic.com/v1", "claude-haiku-4-5", "sk-ant-api03-TestSecretKey0123456789abcdef", new HttpClient(h), TimeSpan.FromSeconds(5));

    [Fact]
    public async Task OpenAiSendsTheImageAsADataUrlPartThenTheText()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await OpenAi(h).CompleteAsync(WithImage(new BrainImage("image/jpeg", Jpeg)), CancellationToken.None);

        using var doc = JsonDocument.Parse(h.Last.Body);
        var messages = doc.RootElement.GetProperty("messages");
        Assert.Equal(JsonValueKind.String, messages[0].GetProperty("content").ValueKind); // the system prompt stays a plain string
        var parts = messages[1].GetProperty("content");
        Assert.Equal(JsonValueKind.Array, parts.ValueKind);
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal("image_url", parts[0].GetProperty("type").GetString());
        Assert.Equal("data:image/jpeg;base64," + Base64, parts[0].GetProperty("image_url").GetProperty("url").GetString());
        Assert.False(parts[0].TryGetProperty("text", out _));
        Assert.False(parts[0].TryGetProperty("source", out _));
        Assert.Equal("text", parts[1].GetProperty("type").GetString());
        Assert.Equal("what is this", parts[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task AnthropicSendsABase64SourceBlockThenTheText()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        await Anthropic(h).CompleteAsync(WithImage(new BrainImage("image/png", Jpeg)), CancellationToken.None);

        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.Equal("You see the screen.", doc.RootElement.GetProperty("system").GetString());
        var parts = doc.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal("image", parts[0].GetProperty("type").GetString());
        var source = parts[0].GetProperty("source");
        Assert.Equal("base64", source.GetProperty("type").GetString());
        Assert.Equal("image/png", source.GetProperty("media_type").GetString());
        Assert.Equal(Base64, source.GetProperty("data").GetString());
        Assert.False(parts[0].TryGetProperty("image_url", out _));
        Assert.Equal("text", parts[1].GetProperty("type").GetString());
        Assert.Equal("what is this", parts[1].GetProperty("text").GetString());
    }

    [Fact]
    public void TextOnlyMessagesKeepTheirExactBytes()
    {
        // Prompt caching depends on the same bytes: a message without images must serialize exactly as before vision existed.
        var body = JsonSerializer.Serialize(new OpenAiChatRequest
        {
            Model = "m",
            Messages = [BrainArgs.ToOpenAiWire(new BrainMessage("user", "hi")), BrainArgs.ToOpenAiWire(new BrainMessage("user", "yo", []))],
            MaxTokens = 5,
        }, BrainJsonContext.Default.OpenAiChatRequest);
        Assert.Equal("{\"model\":\"m\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"},{\"role\":\"user\",\"content\":\"yo\"}],\"max_tokens\":5,\"temperature\":0,\"stream\":false}", body);
    }

    [Fact]
    public async Task TooManyImageBytesAreRefusedBeforeAnythingIsSent()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        var big = new BrainImage("image/jpeg", new byte[BrainImage.MaxBytes / 2 + 1]);
        await Assert.ThrowsAsync<ArgumentException>(() => OpenAi(h).CompleteAsync(WithImage(big, big), CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("text/plain")]
    [InlineData("")]
    public async Task UnsupportedImageTypesAreRefused(string type)
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await Assert.ThrowsAsync<ArgumentException>(() => OpenAi(h).CompleteAsync(WithImage(new BrainImage(type, Jpeg)), CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task EmptyImagesAndImagesOnSystemMessagesAreRefused()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        await Assert.ThrowsAsync<ArgumentException>(() => Anthropic(h).CompleteAsync(WithImage(new BrainImage("image/jpeg", [])), CancellationToken.None));
        var onSystem = new BrainRequest([new BrainMessage("system", "s", [new BrainImage("image/jpeg", Jpeg)]), new BrainMessage("user", "u")]);
        await Assert.ThrowsAsync<ArgumentException>(() => Anthropic(h).CompleteAsync(onSystem, CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task StreamingRequestsCarryTheImageToo()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.OpenAiStream));
        await foreach (var _ in OpenAi(h).StreamAsync(WithImage(new BrainImage("image/jpeg", Jpeg)), CancellationToken.None)) { }
        Assert.Contains("\"image_url\"", h.Last.Body);
    }
}
