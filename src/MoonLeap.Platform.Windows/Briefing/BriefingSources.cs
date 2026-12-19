using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using MoonLeap.Core.Briefing;
using MoonLeap.Core.Settings;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.Platform.Windows.Briefing;

/// <summary>
/// Reads the calendar (an ICS feed over https) and the inbox (IMAP over TLS on port 993, read-only) for a briefing. Secrets come from
/// <see cref="BriefingSecrets"/>; neither the ICS address nor the password is ever printed. Errors come back as short sentences to say.
/// </summary>
public static class BriefingSources
{
    public const int MaxIcsBytes = 5 * 1024 * 1024;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    /// <summary>webcal:// becomes https://; anything that is not https is refused.</summary>
    public static Uri? NormalizeIcsUrl(string? url)
    {
        url = (url ?? "").Trim();
        if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url["webcal://".Length..];
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Length > 0 ? u : null;
    }

    public static async Task<string> FetchIcsAsync(string url, CancellationToken ct)
    {
        var uri = NormalizeIcsUrl(url) ?? throw new InvalidOperationException("The calendar address must start with https://.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        for (int hop = 0; hop < 4; hop++)
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                uri = new Uri(uri, next);
                if (uri.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("The calendar address redirected away from https.");
                continue;
            }
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException((int)response.StatusCode is 401 or 403 or 404
                    ? "The calendar address was refused. Copy the secret iCal address again." : $"The calendar server answered {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength > MaxIcsBytes) throw new InvalidOperationException("The calendar is too big.");
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int n;
            while ((n = await stream.ReadAsync(chunk, cts.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + n > MaxIcsBytes) throw new InvalidOperationException("The calendar is too big.");
                buffer.Write(chunk, 0, n);
            }
            var text = Encoding.UTF8.GetString(buffer.ToArray());
            if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("That address did not return a calendar.");
            return text;
        }
        throw new InvalidOperationException("The calendar address redirected too many times.");
    }

    /// <summary>The events in the request's window, or an error sentence.</summary>
    public static async Task<(List<CalendarOccurrence>? Events, string? Error, int Total)> ReadCalendarAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        if (BriefingSecrets.Load(BriefingSecret.CalendarUrl) is not { Length: > 0 } url)
            return (null, "Your calendar is not set up yet; add it in Settings, Calendar and email.", 0);
        try
        {
            var events = IcsCalendar.Parse(await FetchIcsAsync(url, ct).ConfigureAwait(false));
            return (IcsCalendar.Expand(events, from, to, TimeZoneInfo.Local), null, events.Count);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "The calendar did not answer in time.", 0); }
        catch (InvalidOperationException ex) { return (null, ex.Message, 0); }
        catch (HttpRequestException) { return (null, "I could not reach your calendar.", 0); }
    }

    /// <summary>Unread mail since <paramref name="days"/> days ago, or an error sentence.</summary>
    public static async Task<(InboxSummary? Inbox, string? Error)> ReadInboxAsync(BriefingSettings settings, CancellationToken ct)
    {
        var host = settings.ImapHost.Trim();
        var password = BriefingSecrets.Load(BriefingSecret.MailPassword);
        if (host.Length == 0 || settings.ImapUser.Length == 0 || string.IsNullOrEmpty(password))
            return (null, "Your email is not set up yet; add it in Settings, Calendar and email.");
        if (Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return (null, "The mail server name does not look right.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout + Timeout);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 993, cts.Token).ConfigureAwait(false);
            await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            // Default certificate validation: the server's certificate must be valid for this host name.
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token).ConfigureAwait(false);
            // Gmail shows app passwords in groups of four with spaces; the spaces are not part of it.
            var pass = host.EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase) ? password.Replace(" ", "", StringComparison.Ordinal) : password;
            var since = DateOnly.FromDateTime(DateTime.Now.AddDays(-settings.MailDays));
            return (await ImapSession.ReadInboxAsync(tls, settings.ImapUser, pass, since, ImapSession.MaxMessages, cts.Token).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "The mail server did not answer in time."); }
        catch (ImapException ex) { return (null, ex.Message); }
        catch (System.Security.Authentication.AuthenticationException) { return (null, "The mail server's certificate is not valid, so I did not sign in."); }
        catch (Exception ex) when (ex is SocketException or IOException) { return (null, "I could not reach the mail server."); }
    }
}
