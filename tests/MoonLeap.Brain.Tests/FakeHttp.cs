using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace MoonLeap.Brain.Tests;

/// <summary>A request as the fake server saw it.</summary>
public sealed record SeenRequest(HttpMethod Method, Uri Uri, HttpRequestHeaders Headers, string Body);

/// <summary>An HttpMessageHandler that records every request and answers with a canned reply. No network.</summary>
public sealed class FakeHandler(Func<SeenRequest, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    public List<SeenRequest> Requests { get; } = [];
    public SeenRequest Last => Requests[^1];

    public FakeHandler(Func<HttpResponseMessage> reply) : this((_, _) => Task.FromResult(reply())) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : Encoding.UTF8.GetString(await request.Content.ReadAsByteArrayAsync(ct));
        var seen = new SeenRequest(request.Method, request.RequestUri!, request.Headers, body);
        Requests.Add(seen);
        var response = await reply(seen, ct);
        response.RequestMessage = request;
        return response;
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Sse(string text) =>
        new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/event-stream") };

    public static HttpResponseMessage Text(string text, HttpStatusCode code) =>
        new(code) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };

    public static FakeHandler Delayed(TimeSpan delay) => new(async (_, ct) =>
    {
        await Task.Delay(delay, ct);
        return Json("{}");
    });

    public static FakeHandler Refusing() => new((_, _) =>
        throw new HttpRequestException(HttpRequestError.ConnectionError, "No connection could be made", new SocketException((int)SocketError.ConnectionRefused)));
}

/// <summary>An endless SSE body that only ever sends keep-alive comments, slowly.</summary>
public sealed class KeepAliveOnlyStream : Stream
{
    private static readonly byte[] Ping = ": keep-alive\n\n"u8.ToArray();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(20, cancellationToken);
        var n = Math.Min(buffer.Length, Ping.Length);
        Ping.AsMemory(0, n).CopyTo(buffer);
        return n;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
