using System.Globalization;
using System.Text;

namespace MoonLeap.Core.Briefing;

/// <summary>A mail server reply MoonLeap cannot go on from (refused sign-in, broken reply, too much data). The message never holds the password.</summary>
public sealed class ImapException(string message) : Exception(message);

/// <summary>What an inbox check found.</summary>
/// <param name="Unseen">How many unread messages since the date (all of them, even past the ones fetched).</param>
public sealed record InboxSummary(int Unseen, IReadOnlyList<MailItem> Messages);

/// <summary>
/// A minimal, read-only IMAP4rev1 client over a stream that is already TLS (the caller connects to port 993 and checks the certificate).
/// It signs in with LOGIN, opens the inbox with EXAMINE (read-only, so nothing is marked read), searches unread mail since a date and
/// fetches only headers and the first bytes of the text with BODY.PEEK. Every reply is size-capped. Nothing it sends is logged.
/// </summary>
public sealed class ImapSession(Stream stream)
{
    /// <summary>The most messages fetched per check (the newest ones).</summary>
    public const int MaxMessages = 30;
    /// <summary>The bytes of each message's text read for the snippet.</summary>
    public const int TextBytes = 2048;
    private const int MaxLiteral = 256 * 1024;
    private const long MaxTotalBytes = 4 * 1024 * 1024;
    private const string HeaderFields = "FROM SUBJECT DATE LIST-UNSUBSCRIBE PRECEDENCE AUTO-SUBMITTED X-PRIORITY IMPORTANCE CONTENT-TYPE CONTENT-TRANSFER-ENCODING";

    private readonly ImapReader reader = new(stream, MaxLiteral, MaxTotalBytes);
    private int tag;

    /// <summary>Signs in, reads the inbox read-only and signs out.</summary>
    public static async Task<InboxSummary> ReadInboxAsync(Stream stream, string user, string password, DateOnly since, int max, CancellationToken ct)
    {
        var session = new ImapSession(stream);
        await session.GreetingAsync(ct).ConfigureAwait(false);
        await session.LoginAsync(user, password, ct).ConfigureAwait(false);
        await session.ExamineInboxAsync(ct).ConfigureAwait(false);
        var uids = await session.SearchUnseenSinceAsync(since, ct).ConfigureAwait(false);
        var newest = uids.OrderByDescending(u => u).Take(Math.Clamp(max, 0, MaxMessages)).ToList();
        var messages = newest.Count == 0 ? [] : await session.FetchAsync(newest, ct).ConfigureAwait(false);
        try { await session.LogoutAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is ImapException or IOException) { } // the answer is already in hand
        return new InboxSummary(uids.Count, messages.OrderByDescending(m => m.Date ?? DateTimeOffset.MinValue).ToList());
    }

    public async Task GreetingAsync(CancellationToken ct)
    {
        var line = await reader.ReadAsync(ct).ConfigureAwait(false);
        if (line.Text.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase)) throw new ImapException("The mail server closed the connection.");
        if (!line.Text.StartsWith("* OK", StringComparison.OrdinalIgnoreCase) && !line.Text.StartsWith("* PREAUTH", StringComparison.OrdinalIgnoreCase))
            throw new ImapException("That does not look like an IMAP server.");
    }

    public async Task LoginAsync(string user, string password, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password)) throw new ImapException("Enter the email address and the app password.");
        var status = await CommandAsync(ct, null, "LOGIN ", Arg(user), " ", Arg(password)).ConfigureAwait(false);
        if (!status.Ok)
            throw new ImapException(status.Text.Contains("AUTHENTICATIONFAILED", StringComparison.OrdinalIgnoreCase) || status.Kind == "NO"
                ? "The mail server refused the sign-in. Check the address and the app password (Gmail needs an app password, not your normal one)."
                : "The mail server would not take the sign-in.");
    }

    public async Task<int> ExamineInboxAsync(CancellationToken ct)
    {
        int exists = 0;
        var status = await CommandAsync(ct, line =>
        {
            var parts = line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[0] == "*" && parts[2].Equals("EXISTS", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) exists = n;
        }, "EXAMINE INBOX").ConfigureAwait(false);
        if (!status.Ok) throw new ImapException("The inbox could not be opened.");
        return exists;
    }

    public async Task<List<uint>> SearchUnseenSinceAsync(DateOnly since, CancellationToken ct)
    {
        var uids = new List<uint>();
        var date = since.ToString("d-MMM-yyyy", CultureInfo.InvariantCulture);
        var status = await CommandAsync(ct, line => uids.AddRange(ImapParse.SearchResults(line.Text)), "UID SEARCH UNSEEN SINCE " + date).ConfigureAwait(false);
        if (!status.Ok) throw new ImapException("The mail server would not search the inbox.");
        return uids.Distinct().ToList();
    }

    public async Task<List<MailItem>> FetchAsync(IReadOnlyCollection<uint> uids, CancellationToken ct)
    {
        var items = new List<MailItem>();
        var set = string.Join(',', uids.Select(u => u.ToString(CultureInfo.InvariantCulture)));
        var status = await CommandAsync(ct, line =>
        {
            if (ImapParse.FetchItem(line) is { } item) items.Add(item);
        }, $"UID FETCH {set} (UID BODY.PEEK[HEADER.FIELDS ({HeaderFields})] BODY.PEEK[TEXT]<0.{TextBytes}>)").ConfigureAwait(false);
        if (!status.Ok) throw new ImapException("The mail server would not send the messages.");
        return items;
    }

    public async Task LogoutAsync(CancellationToken ct) => await CommandAsync(ct, null, "LOGOUT").ConfigureAwait(false);

    // ---- commands ----

    private readonly record struct Status(bool Ok, string Kind, string Text);

    /// <summary>An argument: a quoted string, or a literal for text a quoted string cannot carry (non-ASCII).</summary>
    private static object Arg(string value)
    {
        if (value.Contains('\r') || value.Contains('\n') || value.Contains('\0')) throw new ImapException("The address or password has a line break in it.");
        if (value.All(c => c is >= ' ' and <= '~')) return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        return Encoding.UTF8.GetBytes(value);
    }

    /// <summary>Sends one tagged command (strings as they are; byte arrays as literals after the server's "+"), passes each untagged line to <paramref name="untagged"/>.</summary>
    private async Task<Status> CommandAsync(CancellationToken ct, Action<ImapLine>? untagged, params object[] pieces)
    {
        var t = "A" + (++tag).ToString(CultureInfo.InvariantCulture);
        var pending = new StringBuilder(t).Append(' ');
        foreach (var piece in pieces)
        {
            if (piece is string s) { pending.Append(s); continue; }
            var bytes = (byte[])piece;
            pending.Append('{').Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append("}\r\n");
            await WriteAsync(pending.ToString(), ct).ConfigureAwait(false);
            pending.Clear();
            var go = await reader.ReadAsync(ct).ConfigureAwait(false);
            if (!go.Text.StartsWith('+')) throw new ImapException("The mail server would not take the sign-in.");
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        }
        pending.Append("\r\n");
        await WriteAsync(pending.ToString(), ct).ConfigureAwait(false);
        while (true)
        {
            var line = await reader.ReadAsync(ct).ConfigureAwait(false);
            if (line.Text.StartsWith(t + " ", StringComparison.Ordinal))
            {
                var rest = line.Text[(t.Length + 1)..];
                var kind = rest.Split(' ', 2)[0].ToUpperInvariant();
                return new Status(kind == "OK", kind, rest);
            }
            if (line.Text.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase) && !pieces.Contains("LOGOUT"))
                throw new ImapException("The mail server closed the connection.");
            if (line.Text.StartsWith('*')) untagged?.Invoke(line);
        }
    }

    private async Task WriteAsync(string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(text), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>One server response: its text, with each literal replaced by <see cref="ImapReader.LiteralMark"/> + index + <see cref="ImapReader.LiteralEnd"/>.</summary>
public sealed record ImapLine(string Text, IReadOnlyList<byte[]> Literals);

/// <summary>Reads IMAP responses byte by byte as the protocol counts them: a line ending in {n} is followed by exactly n octets.</summary>
public sealed class ImapReader(Stream stream, int maxLiteral, long maxTotal)
{
    public const char LiteralMark = '\u0001';
    public const char LiteralEnd = '\u0002';
    private const int MaxLine = 64 * 1024;
    private readonly byte[] buffer = new byte[8192];
    private int start, end;
    private long total;

    public async Task<ImapLine> ReadAsync(CancellationToken ct)
    {
        var text = new StringBuilder();
        var literals = new List<byte[]>();
        while (true)
        {
            var line = await ReadLineAsync(ct).ConfigureAwait(false);
            // "{123}" at the end of the line announces a literal of 123 octets ("{123+}" is the non-synchronising form).
            int open = line.LastIndexOf('{');
            if (open >= 0 && line.EndsWith('}') && int.TryParse(line.AsSpan(open + 1, line.Length - open - 2).TrimEnd('+'), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            {
                if (size > maxLiteral) throw new ImapException("The mail server sent more than expected.");
                text.Append(line, 0, open).Append(LiteralMark).Append(literals.Count.ToString(CultureInfo.InvariantCulture)).Append(LiteralEnd);
                literals.Add(await ReadExactAsync(size, ct).ConfigureAwait(false));
                continue;
            }
            text.Append(line);
            return new ImapLine(text.ToString(), literals);
        }
    }

    private async Task<string> ReadLineAsync(CancellationToken ct)
    {
        var bytes = new List<byte>(128);
        while (true)
        {
            if (start == end) await FillAsync(ct).ConfigureAwait(false);
            var b = buffer[start++];
            if (b == '\n')
            {
                if (bytes.Count > 0 && bytes[^1] == '\r') bytes.RemoveAt(bytes.Count - 1);
                return Encoding.UTF8.GetString(bytes.ToArray());
            }
            bytes.Add(b);
            if (bytes.Count > MaxLine) throw new ImapException("The mail server sent a line that is too long.");
        }
    }

    private async Task<byte[]> ReadExactAsync(int size, CancellationToken ct)
    {
        var result = new byte[size];
        int got = 0;
        while (got < size)
        {
            if (start == end) await FillAsync(ct).ConfigureAwait(false);
            int n = Math.Min(size - got, end - start);
            Array.Copy(buffer, start, result, got, n);
            start += n; got += n;
        }
        return result;
    }

    private async Task FillAsync(CancellationToken ct)
    {
        start = 0;
        end = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
        if (end <= 0) { end = 0; throw new ImapException("The mail server closed the connection."); }
        total += end;
        if (total > maxTotal) throw new ImapException("The mail server sent more than expected.");
    }
}

/// <summary>Parsing of the SEARCH and FETCH responses (pure, tested with recorded transcripts).</summary>
public static class ImapParse
{
    /// <summary>"* SEARCH 4 9 12" into its numbers; any other line gives none.</summary>
    public static IEnumerable<uint> SearchResults(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "*" || !parts[1].Equals("SEARCH", StringComparison.OrdinalIgnoreCase)) yield break;
        for (int i = 2; i < parts.Length; i++)
            if (uint.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) yield return n;
    }

    /// <summary>A "* n FETCH (...)" response into a message, or null if it is not one (or carries no headers).</summary>
    public static MailItem? FetchItem(ImapLine line)
    {
        var text = line.Text;
        var parts = text.Split(' ', 4);
        if (parts.Length < 4 || parts[0] != "*" || !parts[2].Equals("FETCH", StringComparison.OrdinalIgnoreCase)) return null;
        var nodes = Tokenize(parts[3], line.Literals);
        if (nodes.Count == 0 || nodes[0] is not List<object> items) return null;
        byte[]? header = null, body = null;
        uint uid = 0;
        for (int i = 0; i + 1 < items.Count; i += 2)
        {
            if (items[i] is not string key) continue;
            var value = items[i + 1];
            var upper = key.ToUpperInvariant();
            if (upper == "UID" && value is string u) uint.TryParse(u, NumberStyles.None, CultureInfo.InvariantCulture, out uid);
            else if (upper.StartsWith("BODY[HEADER", StringComparison.Ordinal)) header = AsBytes(value);
            else if (upper.StartsWith("BODY[TEXT]", StringComparison.Ordinal)) body = AsBytes(value);
        }
        return header is null ? null : MailParse.FromParts(uid, header, body);
    }

    private static byte[]? AsBytes(object value) => value switch
    {
        byte[] b => b,
        Quoted q => Encoding.UTF8.GetBytes(q.Text),
        _ => null, // NIL
    };

    private sealed record Quoted(string Text);

    /// <summary>Splits a response into atoms (strings, keeping "BODY[...]&lt;0&gt;" whole), quoted strings, literals (byte arrays) and lists.</summary>
    internal static List<object> Tokenize(string text, IReadOnlyList<byte[]> literals)
    {
        int i = 0;
        var root = new List<object>();
        var stack = new Stack<List<object>>();
        var current = root;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == ' ') { i++; continue; }
            if (c == '(') { stack.Push(current); var list = new List<object>(); current.Add(list); current = list; i++; continue; }
            if (c == ')') { current = stack.Count > 0 ? stack.Pop() : root; i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder();
                for (i++; i < text.Length && text[i] != '"'; i++)
                {
                    if (text[i] == '\\' && i + 1 < text.Length) i++;
                    sb.Append(text[i]);
                }
                i++;
                current.Add(new Quoted(sb.ToString()));
                continue;
            }
            if (c == ImapReader.LiteralMark)
            {
                int close = text.IndexOf(ImapReader.LiteralEnd, i);
                if (close < 0) break;
                if (int.TryParse(text.AsSpan(i + 1, close - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < literals.Count)
                    current.Add(literals[index]);
                i = close + 1;
                continue;
            }
            var atom = new StringBuilder();
            int brackets = 0;
            while (i < text.Length)
            {
                char a = text[i];
                if (a == '[') brackets++;
                else if (a == ']') brackets--;
                else if (brackets <= 0 && (a == ' ' || a == '(' || a == ')' || a == ImapReader.LiteralMark)) break;
                atom.Append(a);
                i++;
            }
            var word = atom.ToString();
            if (word.Equals("NIL", StringComparison.OrdinalIgnoreCase)) current.Add(NilMarker);
            else current.Add(word);
        }
        return root;
    }

    private static readonly object NilMarker = new();
}
