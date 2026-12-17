using System.Net;
using System.Text.Json;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain.Tests;

public class OpenAiCompatBrainTests
{
    internal const string Key = "gsk_TestSecretKey0123456789abcdef";
    private const string GroqUrl = "https://api.groq.com/openai/v1";
    private const string OllamaUrl = "http://127.0.0.1:11434/v1";

    private static readonly BrainRequest Ask = new(
        [new BrainMessage("system", "You turn sentences into commands."), new BrainMessage("user", "please open notepad")],
        MaxTokens: 32, Temperature: 0.2, Stop: ["\n", "END"]);

    private static OpenAiCompatBrain Make(FakeHandler h, string url = GroqUrl, string? key = Key, TimeSpan? timeout = null, BrainProvider provider = BrainProvider.Groq) =>
        new(provider, BrainTier.Cloud, url, "llama-3.1-8b-instant", key, new HttpClient(h), timeout ?? TimeSpan.FromSeconds(5));

    private static async Task<List<string>> Collect(IAsyncEnumerable<string> pieces, CancellationToken ct = default)
    {
        var list = new List<string>();
        await foreach (var p in pieces.WithCancellation(ct)) list.Add(p);
        return list;
    }

    [Fact]
    public async Task CompleteReadsTheContentAndUsage()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        var reply = await Make(h).CompleteAsync(Ask, CancellationToken.None);
        Assert.Equal("open notepad", reply.Text);
        Assert.Equal(42, reply.InputTokens);
        Assert.Equal(3, reply.OutputTokens);
        Assert.Equal(BrainProvider.Groq, reply.Provider);
        Assert.Equal("llama-3.1-8b-instant", reply.Model);
        Assert.True(reply.Elapsed >= TimeSpan.Zero);
    }

    [Fact]
    public async Task MissingUsageCountsAsZero()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletionNoUsage));
        var reply = await Make(h).CompleteAsync(Ask, CancellationToken.None);
        Assert.Equal("yes", reply.Text);
        Assert.Equal(0, reply.InputTokens);
        Assert.Equal(0, reply.OutputTokens);
    }

    [Fact]
    public async Task SendsTheRightRequest()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await Make(h, GroqUrl + "/").CompleteAsync(Ask, CancellationToken.None);

        var r = h.Last;
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", r.Uri.ToString());
        Assert.Equal("Bearer", r.Headers.Authorization?.Scheme);
        Assert.Equal(Key, r.Headers.Authorization?.Parameter);

        using var doc = JsonDocument.Parse(r.Body);
        var root = doc.RootElement;
        Assert.Equal("llama-3.1-8b-instant", root.GetProperty("model").GetString());
        Assert.Equal(32, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0.2, root.GetProperty("temperature").GetDouble());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(["\n", "END"], root.GetProperty("stop").EnumerateArray().Select(e => e.GetString()!).ToArray());
        var messages = root.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("please open notepad", messages[1].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData(BrainTier.Local, false, "none")]
    [InlineData(BrainTier.Local, true, null)]
    [InlineData(BrainTier.Cloud, false, null)]
    public async Task LocalServersAreToldNotToThinkUnlessAsked(BrainTier tier, bool think, string? expected)
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        var brain = new OpenAiCompatBrain(BrainProvider.Ollama, tier, OllamaUrl, "gemma4:e2b", null, new HttpClient(h), TimeSpan.FromSeconds(5));
        await brain.CompleteAsync(new BrainRequest([new BrainMessage("user", "hi")], Think: think), CancellationToken.None);
        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.Equal(expected, doc.RootElement.TryGetProperty("reasoning_effort", out var v) ? v.GetString() : null);
    }

    [Fact]
    public async Task NoKeyMeansNoAuthorizationAndNoStopMeansNoStopField()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await Make(h, OllamaUrl, key: null, provider: BrainProvider.Ollama).CompleteAsync(new BrainRequest([new BrainMessage("user", "hi")]), CancellationToken.None);
        Assert.Null(h.Last.Headers.Authorization);
        Assert.Equal("http://127.0.0.1:11434/v1/chat/completions", h.Last.Uri.ToString());
        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.False(doc.RootElement.TryGetProperty("stop", out _));
        Assert.Equal(256, doc.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task StreamYieldsThePiecesUntilDone()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.OpenAiStream));
        var pieces = await Collect(Make(h).StreamAsync(Ask, CancellationToken.None));
        Assert.Equal(["Hello", ", ", "world"], pieces);
        using var doc = JsonDocument.Parse(h.Last.Body);
        Assert.True(doc.RootElement.GetProperty("stream").GetBoolean());
        Assert.Contains("text/event-stream", h.Last.Headers.Accept.ToString());
    }

    [Fact]
    public async Task OllamaStyleStreamWorks()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.OllamaStream));
        var pieces = await Collect(Make(h, OllamaUrl, key: null, provider: BrainProvider.Ollama).StreamAsync(Ask, CancellationToken.None));
        Assert.Equal("MoonLeap", string.Concat(pieces));
    }

    [Fact]
    public async Task StreamWithFinishReasonButNoDoneIsAccepted()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.FinishedWithoutDone));
        var pieces = await Collect(Make(h, OllamaUrl, key: null, provider: BrainProvider.LlamaServer).StreamAsync(Ask, CancellationToken.None));
        Assert.Equal(["ok"], pieces);
    }

    [Fact]
    public async Task TruncatedStreamIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Sse(Fixtures.TruncatedOpenAiStream));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task MalformedJsonIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":\"open no"));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{}}]}")]
    [InlineData("null")]
    public async Task MissingContentIsABadResponse(string json)
    {
        var h = new FakeHandler(() => FakeHandler.Json(json));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task ErrorInsideA200IsABadResponseWithoutTheKey()
    {
        var h = new FakeHandler(() => FakeHandler.Json($"{{\"error\":{{\"message\":\"upstream rejected key {Key}\",\"code\":502}}}}"));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, BrainFailure.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, BrainFailure.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, BrainFailure.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, BrainFailure.BadResponse)]
    [InlineData(HttpStatusCode.NotFound, BrainFailure.BadResponse)]
    public async Task StatusCodesMapAndNeverLeakTheKey(HttpStatusCode status, BrainFailure expected)
    {
        var body = $"{{\"error\":{{\"message\":\"Invalid API Key: {Key} (Authorization: Bearer {Key})\",\"type\":\"invalid_request_error\"}}}}";
        var h = new FakeHandler(() => FakeHandler.Json(body, status));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(expected, ex.Failure);
        Assert.Contains(((int)status).ToString(), ex.Message);
        Assert.DoesNotContain(Key, ex.ToString());
        Assert.DoesNotContain("TestSecretKey", ex.ToString());
    }

    [Fact]
    public async Task NonJsonErrorBodyIsCutTo200CharactersAndRedacted()
    {
        var body = new string('x', 150) + " " + Key + " " + new string('y', 500);
        var h = new FakeHandler(() => FakeHandler.Text(body, HttpStatusCode.InternalServerError));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
        Assert.DoesNotContain(Key, ex.Message);
        Assert.True(ex.Message.Length < 300, ex.Message);
    }

    [Fact]
    public async Task TimeoutIsATimeout()
    {
        var h = FakeHandler.Delayed(TimeSpan.FromSeconds(30));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, timeout: TimeSpan.FromMilliseconds(100)).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Timeout, ex.Failure);
    }

    [Fact]
    public async Task StreamTimeoutIsATimeout()
    {
        var h = FakeHandler.Delayed(TimeSpan.FromSeconds(30));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h, timeout: TimeSpan.FromMilliseconds(100)).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.Timeout, ex.Failure);
    }

    [Fact]
    public async Task KeepAlivesAloneStillTimeOut()
    {
        var h = new FakeHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new KeepAliveOnlyStream()) });
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h, timeout: TimeSpan.FromMilliseconds(300)).StreamAsync(Ask, CancellationToken.None)));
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
    public async Task CallerCancellationPropagatesFromAStream()
    {
        var h = FakeHandler.Delayed(TimeSpan.FromSeconds(30));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(Make(h, timeout: TimeSpan.FromSeconds(20)).StreamAsync(Ask, cts.Token), cts.Token));
    }

    [Fact]
    public async Task ConnectionRefusedIsUnreachable()
    {
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(FakeHandler.Refusing(), OllamaUrl, key: null).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Unreachable, ex.Failure);
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080/v1")]
    [InlineData("http://api.example.com/v1")]
    public async Task KeyOverPlainHttpToAnotherMachineIsRefused(string url)
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, url).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Refused, ex.Failure);
        Assert.Empty(h.Requests);
        var streamEx = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h, url).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.Refused, streamEx.Failure);
        Assert.Empty(h.Requests);
    }

    [Theory]
    [InlineData("http://localhost:1234/v1")]
    [InlineData("http://127.0.0.1:8080/v1")]
    [InlineData("http://[::1]:11434/v1")]
    public async Task KeyOverHttpToThisMachineIsAllowed(string url)
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await Make(h, url).CompleteAsync(Ask, CancellationToken.None);
        Assert.Single(h.Requests);
    }

    [Fact]
    public async Task NoKeyOverHttpToTheLanIsAllowed()
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        await Make(h, "http://192.168.1.20:11434/v1", key: null).CompleteAsync(Ask, CancellationToken.None);
        Assert.Single(h.Requests);
    }

    [Theory]
    [InlineData("ftp://example.com/v1")]
    [InlineData("file:///C:/models")]
    public async Task NonHttpSchemesAreRefused(string url)
    {
        var h = new FakeHandler(() => FakeHandler.Json(Fixtures.OpenAiCompletion));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h, url, key: null).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.Refused, ex.Failure);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task OversizedReplyIsABadResponse()
    {
        var huge = "{\"choices\":[{\"message\":{\"content\":\"" + new string('a', BrainHttp.MaxBodyBytes) + "\"}}]}";
        var h = new FakeHandler(() => FakeHandler.Json(huge));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Make(h).CompleteAsync(Ask, CancellationToken.None));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task OversizedStreamLineIsABadResponse()
    {
        var h = new FakeHandler(() => FakeHandler.Sse("data: " + new string('a', BrainHttp.MaxStreamBytes + 10)));
        var ex = await Assert.ThrowsAsync<BrainException>(() => Collect(Make(h).StreamAsync(Ask, CancellationToken.None)));
        Assert.Equal(BrainFailure.BadResponse, ex.Failure);
    }

    [Fact]
    public async Task ListModelsReturnsSortedIds()
    {
        var h = new FakeHandler(() => FakeHandler.Json("""
            {"object":"list","data":[{"id":"qwen2.5:7b","object":"model","owned_by":"library"},{"id":"llama3.2:latest","object":"model"},{"id":"gemma3:4b"}]}
            """));
        var models = await OpenAiCompatBrain.ListModelsAsync(GroqUrl, Key, new HttpClient(h), CancellationToken.None);
        Assert.Equal(["gemma3:4b", "llama3.2:latest", "qwen2.5:7b"], models);
        Assert.Equal(HttpMethod.Get, h.Last.Method);
        Assert.Equal("https://api.groq.com/openai/v1/models", h.Last.Uri.ToString());
        Assert.Equal(Key, h.Last.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task ListModelsMapsErrors()
    {
        var h = new FakeHandler(() => FakeHandler.Json("{\"error\":\"bad key\"}", HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<BrainException>(() => OpenAiCompatBrain.ListModelsAsync(GroqUrl, Key, new HttpClient(h), CancellationToken.None));
        Assert.Equal(BrainFailure.Unauthorized, ex.Failure);
    }
}
