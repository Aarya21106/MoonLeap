using System.Net;
using System.Text.Json;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain.Tests;

public class AnthropicBrainTests
{
    private const string Key = "sk-ant-api03-TestSecretKey0123456789abcdefXYZ";
    private const string Url = "https://api.anthropic.com/v1";

    private static readonly BrainRequest Ask = new(
        [
            new BrainMessage("system", "You are MoonLeap."),
            new BrainMessage("user", "open the door"),
            new BrainMessage("assistant", "Which door?"),
            new BrainMessage("system", "Answer in one line."),
            new BrainMessage("user", "the front door"),
        ],
        MaxTokens: 64, Temperature: 0.5, Stop: ["\n\n"]);

    private static AnthropicBrain Make(FakeHandler h, string url = Url, string? key = Key, TimeSpan? timeout = null) =>
        new(BrainTier.Cloud, url, "claude-haiku-4-5", key, new HttpClient(h), timeout ?? TimeSpan.FromSeconds(5));

    private static async Task<List<string>> Collect(IAsyncEnumerable<string> pieces)
    {
        var list = new List<string>();
        await foreach (var p in pieces) list.Add(p);
        return list;
    }

    [Fact]
    public async Task CompleteJoinsTheTextBlocksAndReadsUsage()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        var brain = Make(h);
        var reply = await brain.CompleteAsync(Ask, CancellationToken.None);
        Assert.Equal("Hello there", reply.Text);
        Assert.Equal(12, reply.InputTokens);
        Assert.Equal(6, reply.OutputTokens);
        Assert.Equal(BrainProvider.Anthropic, reply.Provider);
        Assert.Equal(BrainProvider.Anthropic, brain.Provider);
        Assert.Equal("claude-haiku-4-5", reply.Model);
    }

    [Fact]
    public async Task SendsTheRightHeadersAndBody()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        await Make(h).CompleteAsync(Ask, CancellationToken.None);

        var r = h.Last;
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal("https://api.anthropic.com/v1/messages", r.Uri.ToString());
        Assert.Equal(Key, Assert.Single(r.Headers.GetValues("x-api-key")));
        Assert.Equal("2023-06-01", Assert.Single(r.Headers.GetValues("anthropic-version")));
        Assert.Null(r.Headers.Authorization);

        using var doc = JsonDocument.Parse(r.Body);
        var root = doc.RootElement;
        Assert.Equal("claude-haiku-4-5", root.GetProperty("model").GetString());
        Assert.Equal(64, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0.5, root.GetProperty("temperature").GetDouble());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("You are MoonLeap.\n\nAnswer in one line.", root.GetProperty("system").GetString());
        Assert.Equal(["\n\n"], root.GetProperty("stop_sequences").EnumerateArray().Select(e => e.GetString()!).ToArray());
        var roles = root.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()!).ToArray();
        Assert.Equal(["user", "assistant", "user"], roles);
    }

    [Fact]
    public async Task NoSystemAndNoStopMeansNeitherField()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        await Make(h).CompleteAsync(new BrainRequest([new BrainMessage("user", "hi")]), CancellationToken.None);
        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.False(doc.RootElement.TryGetProperty("system", out _));
        Assert.False(doc.RootElement.TryGetProperty("stop_sequences", out _));
    }

    [Fact]
    public async Task StreamYieldsTextDeltasUntilMessageStop()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.AnthropicStream));
        var pieces = await Collect(Make(h).StreamAsync(Ask, CancellationToken.None));
        Assert.Equal(["Open", " the", " door"], pieces);
        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.True(doc.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task TruncatedStreamIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.AnthropicTruncatedStream));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task ErrorEventThrows()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.AnthropicOverloadedStream));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
        Assert.Contains("Overloaded", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, BrainFailure.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, BrainFailure.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, BrainFailure.BadResponse)]
    public async Task StatusCodesMapAndNeverLeakTheKey(HttpStatusCode status, BrainFailure expected)
    {
        var body = $"{{\"type\":\"error\",\"error\":{{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key {Key}\"}}}}";
        var h = new FakeHandler(() => FakeHandler.Json(body, status));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(expected, ex.Failure);
        Assert.DoesNotContain(Key, ex.ToString());
        Assert.DoesNotContain("TestSecretKey", ex.ToString());
    }

    [Fact]
    public async Task MalformedJsonIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Json("{\"content\":[{\"type\":\"text\",\"text\":\"Hel"));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task MissingContentIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Json("{\"type\":\"message\",\"usage\":{\"input_tokens\":1}}"));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task TimeoutIsATimeout()
    {
        var h = FakeHandler.Delayed(TimeSpan.FromSeconds(30));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, timeout: TimeSpan.FromMilliseconds(100)).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Timeout, ex.Failure);
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        var h = FakeHandler.Delayed(TimeSpan.FromSeconds(30));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Make(h, timeout: TimeSpan.FromSeconds(20)).CompleteAsync(Ask, cts.Token));
    }

    [Fact]
    public async Task KeyOverPlainHttpIsRefused()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, "http://proxy.example.com/v1").CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Refused, ex.Failure);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task MissingKeyIsNotConfigured()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.AnthropicMessage));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, key: " ").CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.NotConfigured, ex.Failure);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task ListModelsSendsTheHeadersAndReadsIds()
    {
        var h = new FakeHandler(() => FakeHandler.Json("""
            {"data":[{"type":"model","id":"claude-sonnet-4-5","display_name":"Claude Sonnet 4.5"},{"type":"model","id":"claude-haiku-4-5"}],"has_more":false}
            """));
        var models = await AnthropicBrain.ListModelsAsync(Url, Key, new HttpClient(h), CancellationToken.None);
        Assert.Equal(["claude-sonnet-4-5", "claude-haiku-4-5"], models);
        Assert.Equal(HttpMethod.Get, h.Last.Method);
        Assert.StartsWith("https://api.anthropic.com/v1/models", h.Last.Uri.ToString());
        Assert.Equal(Key, Assert.Single(h.Last.Headers.GetValues("x-api-key")));
        Assert.Equal("2023-06-01", Assert.Single(h.Last.Headers.GetValues("anthropic-version")));
    }
}
