using System.Net;
using System.Text;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Speech;
using MoonLeap.Speech;

namespace MoonLeap.Core.Tests;

public class CloudSpeechTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, string, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string Body = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? "" : Encoding.UTF8.GetString(await request.Content.ReadAsByteArrayAsync(ct));
            return reply(request, Body);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static readonly float[] Audio = new float[16000];

    private static GroqRecognizer Make(FakeHandler h, string? key = "gsk_test", string model = CloudModels.Turbo, params string[] names) =>
        new(() => key, () => model, names.Length > 0 ? () => names : null, new HttpClient(h));

    [Fact]
    public async Task SendsTheKeyModelAndAudioAndReturnsTheText()
    {
        var h = new FakeHandler((_, _) => Json("""{"text":" Open Chrome. "}"""));
        var text = await Make(h).TranscribeAsync(Audio);
        Assert.Equal("Open Chrome.", text);
        Assert.Equal("Bearer gsk_test", h.Request!.Headers.Authorization!.ToString());
        Assert.Equal(GroqApi.TranscriptionUrl, h.Request.RequestUri!.ToString());
        Assert.Contains("whisper-large-v3-turbo", h.Body);
        Assert.Contains("RIFF", h.Body);
        Assert.DoesNotContain("name=prompt", h.Body); // no names configured: no hint sent
    }

    [Fact]
    public async Task PreparingOpensTheConnectionOnceWithoutAKeyOrAudio()
    {
        int heads = 0; string? auth = null;
        var h = new FakeHandler((r, _) => { if (r.Method == HttpMethod.Head) { heads++; auth = r.Headers.Authorization?.ToString(); } return Json("{}"); });
        var g = Make(h);
        await g.Prepare(); await g.Prepare();
        await Task.Delay(300);
        Assert.Equal(1, heads);   // a second hotkey press soon after does not warm it again
        Assert.Null(auth);        // and the warm-up carries no key
    }

    [Fact]
    public async Task NamesAreSentAsAHintWithoutCommandLikeOnes()
    {
        var h = new FakeHandler((_, _) => Json("""{"text":"open whatsapp"}"""));
        await Make(h, names: ["WhatsApp", "Claude", "Visual Studio Code"]).TranscribeAsync(Audio);
        Assert.Contains("name=prompt", h.Body);
        Assert.Contains("MoonLeap, WhatsApp, Visual Studio Code.", h.Body);
        Assert.DoesNotContain("Claude", h.Body); // "Claude" sounds like "close" and would steal it
    }

    [Fact]
    public async Task AnEchoedHintIsNotACommand()
    {
        var h = new FakeHandler((_, _) => Json("""{"text":"WhatsApp, Visual Studio Code."}"""));
        Assert.Equal("", await Make(h, names: ["WhatsApp", "Visual Studio Code"]).TranscribeAsync(Audio));
    }

    [Fact]
    public async Task AWordFromTheHintStillCountsInACommand()
    {
        var h = new FakeHandler((_, _) => Json("""{"text":"Open WhatsApp"}"""));
        Assert.Equal("Open WhatsApp", await Make(h, names: ["WhatsApp", "Spotify"]).TranscribeAsync(Audio));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "rejected")]
    [InlineData(HttpStatusCode.TooManyRequests, "limit")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    public async Task FailuresSayWhatToDo(HttpStatusCode code, string expected)
    {
        var h = new FakeHandler((_, _) => Json("{}", code));
        var ex = await Assert.ThrowsAsync<CloudSpeechException>(() => Make(h).TranscribeAsync(Audio));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task NoKeyMeansNoRequest()
    {
        var h = new FakeHandler((_, _) => Json("""{"text":"x"}"""));
        await Assert.ThrowsAsync<CloudSpeechException>(() => Make(h, key: "  ").TranscribeAsync(Audio));
        Assert.Null(h.Request);
    }

    [Fact]
    public async Task OfflineIsReportedNotThrownRaw()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("no route"));
        var ex = await Assert.ThrowsAsync<CloudSpeechException>(() => Make(h).TranscribeAsync(Audio));
        Assert.Equal(GroqApi.Unreachable, ex.Message);
    }

    [Fact]
    public async Task AKeyCheckSendsNoAudio()
    {
        var h = new FakeHandler((_, _) => Json("""{"data":[]}"""));
        Assert.Null(await GroqApi.CheckKeyAsync("gsk_test", new HttpClient(h)));
        Assert.Equal(GroqApi.ModelsUrl, h.Request!.RequestUri!.ToString());
        Assert.Equal("", h.Body);
        Assert.Contains("rejected", await GroqApi.CheckKeyAsync("bad", new HttpClient(new FakeHandler((_, _) => Json("{}", HttpStatusCode.Unauthorized)))));
    }

    [Fact]
    public void TheWavUploadIsAValid16BitMonoFile()
    {
        var wav = WavEncoder.Encode([0f, 1f, -1f, 0.5f], 16000);
        Assert.Equal(44 + 8, wav.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(wav, 46));
        Assert.Equal(-short.MaxValue, BitConverter.ToInt16(wav, 48));
    }

    private sealed class Stub(Func<Task<string>> run) : ISpeechRecognizer
    {
        public int Calls;
        public Task Prepare() => Task.CompletedTask;
        public string? TryPreview(float[] samples) => "preview";
        public Task<string> TranscribeAsync(float[] samples) { Calls++; return run(); }
    }

    [Fact]
    public async Task TheEngineSettingPicksTheRecogniserForEachUtterance()
    {
        var local = new Stub(() => Task.FromResult("local")); var cloud = new Stub(() => Task.FromResult("cloud"));
        bool useCloud = false;
        var engine = new EngineRecognizer(local, cloud, () => useCloud, () => true);
        Assert.Equal("local", await engine.TranscribeAsync(Audio));
        useCloud = true;
        Assert.Equal("cloud", await engine.TranscribeAsync(Audio));
        Assert.Equal("preview", new EngineRecognizer(local, cloud, () => false, () => true).TryPreview(Audio));
    }

    [Fact]
    public async Task ACloudFailureFallsBackToAnInstalledLocalModel()
    {
        string? told = null;
        var local = new Stub(() => Task.FromResult("local")); var cloud = new Stub(() => throw new CloudSpeechException("offline"));
        var engine = new EngineRecognizer(local, cloud, () => true, () => true, m => told = m);
        Assert.Equal("local", await engine.TranscribeAsync(Audio));
        Assert.Equal("offline", told);
    }

    [Fact]
    public async Task WithoutALocalModelTheCloudFailureIsReported()
    {
        var local = new Stub(() => Task.FromResult("local")); var cloud = new Stub(() => throw new CloudSpeechException("offline"));
        var engine = new EngineRecognizer(local, cloud, () => true, () => false);
        await Assert.ThrowsAsync<CloudSpeechException>(() => engine.TranscribeAsync(Audio));
        Assert.Equal(0, local.Calls);
    }

    [Fact]
    public void CloudSettingsDefaultToLocalAndSurviveTheFile()
    {
        Assert.Equal(SpeechEngine.Local, new MoonLeapSettings().Speech.Engine);
        var parsed = MoonLeapSettings.Parse("""{"Speech":{"Engine":"Cloud","CloudModel":"whisper-large-v3"}}""");
        Assert.Equal(SpeechEngine.Cloud, parsed.Speech.Engine);
        Assert.Equal(CloudModels.Large, parsed.Speech.CloudModel);
        Assert.Equal(CloudModels.Turbo, MoonLeapSettings.Parse("""{"Speech":{"CloudModel":"something-else"}}""").Speech.CloudModel);
        Assert.Equal(SpeechEngine.Cloud, MoonLeapSettings.Parse(parsed.ToJson()).Speech.Engine);
    }
}
