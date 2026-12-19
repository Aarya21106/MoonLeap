using System.Net;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Brain.Tests;

public class EgressTests
{
    [Fact]
    public async Task ARedirectFromTheProviderIsAFailureNotFollowed()
    {
        var h = new FakeHandler(() =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Redirect);
            r.Headers.Location = new Uri("https://evil.example/steal");
            return r;
        });
        var brain = new OpenAiCompatBrain(BrainProvider.Groq, BrainTier.Cloud, "https://api.groq.com/openai/v1", "m", OpenAiCompatBrainTests.Key,
            new HttpClient(h), TimeSpan.FromSeconds(5));
        var ex = await Assert.ThrowsAsync<BrainException>(() => brain.CompleteAsync(new BrainRequest([new BrainMessage("user", "hi")]), CancellationToken.None));
        Assert.Single(h.Requests);
        Assert.DoesNotContain(OpenAiCompatBrainTests.Key, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BrainExceptionMessagesAreScrubbed()
    {
        var ex = new BrainException(BrainFailure.Unauthorized, "401 for https://x.example/v1?key=AIzaSyA1234567890abcdefghijk with Bearer sk-abcdefghijklmnop1234");
        Assert.DoesNotContain("AIzaSy", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-abcdef", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://api.groq.com/openai/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://evil.example/v1", false)]
    [InlineData("https://user:pw@evil.example/v1", false)]
    public void OnlyHttpsOrLoopbackProvidersAreUsed(string url, bool ok) => Assert.Equal(ok, BrainCatalog.IsSafeBaseUrl(url));
}
