using System.Text;
using MoonLeap.Core.Brain;

namespace MoonLeap.Brain;

/// <summary>One server-sent event: its "event:" name (if any) and its joined "data:" lines.</summary>
internal readonly record struct SseEvent(string? Name, string Data);

/// <summary>
/// An open streaming reply. Owns the response and the timeout source for the whole enumeration; every read maps failures
/// to <see cref="BrainException"/> (caller cancellation stays an <see cref="OperationCanceledException"/>).
/// The timeout is an idle timeout here: it restarts whenever a data line arrives (comments and keep-alives do not count), so a long answer that keeps coming is not cut.
/// </summary>
internal sealed class SseReader : IDisposable
{
    private readonly HttpResponseMessage _response;
    private readonly StreamReader _reader;
    private readonly CancellationTokenSource _cts;
    private readonly TimeSpan _timeout;
    private readonly string _who;
    private readonly CancellationToken _callerCt;

    private SseReader(HttpResponseMessage response, Stream stream, CancellationTokenSource cts, TimeSpan timeout, string who, CancellationToken callerCt)
    {
        _response = response;
        _reader = new StreamReader(new CappedStream(stream, BrainHttp.MaxStreamBytes, who), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        _cts = cts;
        _timeout = timeout;
        _who = who;
        _callerCt = callerCt;
    }

    public static async Task<SseReader> OpenAsync(HttpClient http, HttpRequestMessage request, string? key, TimeSpan timeout, string who, CancellationToken ct)
    {
        var cts = BrainHttp.Linked(timeout, ct);
        HttpResponseMessage? response = null;
        try
        {
            response = await BrainHttp.SendCheckedAsync(http, request, key, who, cts.Token).ConfigureAwait(false);
            var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            return new SseReader(response, stream, cts, timeout, who, ct);
        }
        catch (Exception ex)
        {
            response?.Dispose();
            cts.Dispose();
            if (BrainHttp.IsTransport(ex, ct)) throw BrainHttp.Translate(ex, who, ct);
            throw;
        }
    }

    /// <summary>The next event, or null at the end of the stream. Comments (":...") and keep-alive blank lines are skipped.</summary>
    public async Task<SseEvent?> ReadAsync()
    {
        try
        {
            string? name = null;
            StringBuilder? data = null;
            while (true)
            {
                var line = await _reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (line is null) return data is null ? null : new SseEvent(name, data.ToString());
                if (line.Length == 0)
                {
                    if (data is not null) return new SseEvent(name, data.ToString());
                    name = null;
                    continue;
                }
                if (line[0] == ':') continue;
                var colon = line.IndexOf(':');
                var field = colon < 0 ? line : line[..colon];
                var value = colon < 0 ? "" : line[(colon + 1)..];
                if (value.StartsWith(' ')) value = value[1..];
                if (field == "event") name = value;
                else if (field == "data")
                {
                    // Only real data restarts the idle timer: a server that sends nothing but keep-alives still times out.
                    if (_timeout != Timeout.InfiniteTimeSpan) _cts.CancelAfter(_timeout);
                    data ??= new StringBuilder();
                    if (data.Length > 0) data.Append('\n');
                    data.Append(value);
                }
                // "id" and "retry" are not needed.
            }
        }
        catch (Exception ex) when (BrainHttp.IsTransport(ex, _callerCt))
        {
            throw BrainHttp.Translate(ex, _who, _callerCt);
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        _response.Dispose();
        _cts.Dispose();
    }
}

/// <summary>A read-only pass-through that fails (BadResponse) once more than a set number of bytes has been read.</summary>
internal sealed class CappedStream(Stream inner, long max, string who) : Stream
{
    private long _total;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private int Count(int read)
    {
        _total += read;
        if (_total > max) throw BrainHttp.TooLarge(who);
        return read;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
