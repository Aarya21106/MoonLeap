using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Briefing;

/// <summary>One unread message, as much as a briefing needs: who, what, when, a short snippet and the signs of bulk mail.</summary>
public sealed record MailItem(uint Uid, string FromName, string FromAddress, string Subject, DateTimeOffset? Date, string Snippet,
    bool ListUnsubscribe, string Precedence, bool AutoSubmitted, bool HighPriority)
{
    /// <summary>The name to say: the display name, else the part of the address before the @.</summary>
    public string Sender => FromName.Length > 0 ? FromName : FromAddress.Split('@')[0];
}

/// <summary>RFC 5322 headers, RFC 2047 encoded words and just enough MIME to pull a plain-text snippet out of the first bytes of a body.</summary>
public static partial class MailParse
{
    /// <summary>The longest snippet kept per message.</summary>
    public const int SnippetLength = 240;

    public static MailItem FromParts(uint uid, byte[] headerBytes, byte[]? bodyBytes)
    {
        var headers = Headers(Encoding.UTF8.GetString(headerBytes));
        string H(string name) => headers.TryGetValue(name, out var v) ? v : "";
        var (name, address) = ParseFrom(DecodeWords(H("from")));
        var precedence = H("precedence").Trim().ToLowerInvariant();
        var auto = H("auto-submitted").Trim();
        var priority = H("x-priority").Trim();
        var importance = H("importance").Trim();
        var snippet = bodyBytes is null ? "" : Snippet(H("content-type"), H("content-transfer-encoding"), bodyBytes);
        return new MailItem(uid, name, address, Clean(DecodeWords(H("subject")), 200), ParseDate(H("date")), snippet,
            H("list-unsubscribe").Length > 0, precedence, auto.Length > 0 && !auto.Equals("no", StringComparison.OrdinalIgnoreCase),
            priority.StartsWith('1') || priority.StartsWith('2') || importance.Equals("high", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Header names (lower case) to their unfolded values; the first of a repeated header wins.</summary>
    public static Dictionary<string, string> Headers(string block)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? name = null;
        var value = new StringBuilder();
        void Flush()
        {
            if (name is not null && !result.ContainsKey(name)) result[name] = value.ToString().Trim();
            name = null; value.Clear();
        }
        foreach (var line in block.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.Length == 0) { Flush(); if (result.Count > 0) break; continue; }
            if (line[0] is ' ' or '\t') { if (name is not null) value.Append(' ').Append(line.Trim()); continue; }
            Flush();
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;
            name = line[..colon].Trim().ToLowerInvariant();
            value.Append(line[(colon + 1)..].Trim());
        }
        Flush();
        return result;
    }

    /// <summary>"=?UTF-8?B?…?=" and "=?iso-8859-1?Q?…?=" into text; whitespace between two encoded words is dropped, as RFC 2047 says.</summary>
    public static string DecodeWords(string value)
    {
        if (!value.Contains("=?", StringComparison.Ordinal)) return value;
        var joined = BetweenWords().Replace(value, "?==?");
        return EncodedWord().Replace(joined, m =>
        {
            var encoding = Charset(m.Groups[1].Value);
            var text = m.Groups[3].Value;
            try
            {
                byte[] bytes = m.Groups[2].Value.Equals("B", StringComparison.OrdinalIgnoreCase)
                    ? Convert.FromBase64String(PadBase64(text))
                    : QuotedPrintable(text.Replace('_', ' '), header: true);
                return encoding.GetString(bytes);
            }
            catch (FormatException) { return m.Value; }
        });
    }

    /// <summary>"Priya Raman &lt;priya@example.com&gt;", "\"Raman, Priya\" &lt;…&gt;" or a bare address into the name and the address.</summary>
    public static (string Name, string Address) ParseFrom(string from)
    {
        from = from.Trim();
        var lt = from.LastIndexOf('<');
        var gt = from.LastIndexOf('>');
        if (lt >= 0 && gt > lt)
        {
            var address = from[(lt + 1)..gt].Trim();
            var name = from[..lt].Trim().Trim('"').Replace("\\\"", "\"", StringComparison.Ordinal).Trim();
            return (Clean(name, 80), address.ToLowerInvariant());
        }
        var paren = from.IndexOf('(', StringComparison.Ordinal); // "priya@example.com (Priya Raman)"
        if (paren > 0 && from.EndsWith(')')) return (Clean(from[(paren + 1)..^1], 80), from[..paren].Trim().ToLowerInvariant());
        return ("", from.ToLowerInvariant());
    }

    /// <summary>An RFC 5322 date ("Fri, 18 Dec 2026 10:00:00 +0530 (IST)"), or null.</summary>
    public static DateTimeOffset? ParseDate(string value)
    {
        var v = Comment().Replace(value, "").Trim();
        var comma = v.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0) v = v[(comma + 1)..].Trim();
        v = Spaces().Replace(v, " ");
        v = v.Replace(" GMT", " +0000", StringComparison.OrdinalIgnoreCase).Replace(" UT", " +0000", StringComparison.Ordinal)
            .Replace(" UTC", " +0000", StringComparison.OrdinalIgnoreCase);
        string[] formats = ["d MMM yyyy H:mm:ss zzz", "d MMM yyyy H:mm zzz", "d MMM yy H:mm:ss zzz"];
        // "zzz" wants "+05:30"; mail writes "+0530".
        var m = OffsetAtEnd().Match(v);
        if (m.Success) v = v[..m.Index] + m.Groups[1].Value + m.Groups[2].Value + ":" + m.Groups[3].Value;
        return DateTimeOffset.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;
    }

    /// <summary>A short plain-text snippet from the first bytes of a body: the first text/plain part (else text/html, tags removed), decoded.</summary>
    public static string Snippet(string contentType, string transferEncoding, byte[] body, int depth = 0)
    {
        var type = MediaType(contentType);
        if (type.StartsWith("multipart/", StringComparison.Ordinal) && depth < 3 && Parameter(contentType, "boundary") is { Length: > 0 } boundary)
        {
            var raw = Encoding.Latin1.GetString(body); // byte-exact, so each part's bytes can be decoded with its own charset
            string? html = null;
            foreach (var part in raw.Split("--" + boundary, StringSplitOptions.None).Skip(1))
            {
                if (part.StartsWith("--", StringComparison.Ordinal)) break;
                var split = part.IndexOf("\r\n\r\n", StringComparison.Ordinal) is var a and >= 0 ? (a, 4)
                    : part.IndexOf("\n\n", StringComparison.Ordinal) is var b and >= 0 ? (b, 2) : (-1, 0);
                if (split.Item1 < 0) continue;
                var partHeaders = Headers(part[..split.Item1].TrimStart('\r', '\n'));
                var partType = partHeaders.TryGetValue("content-type", out var ct) ? ct : "text/plain";
                var partEncoding = partHeaders.TryGetValue("content-transfer-encoding", out var te) ? te : "";
                var partBody = Encoding.Latin1.GetBytes(part[(split.Item1 + split.Item2)..]);
                var media = MediaType(partType);
                if (media.StartsWith("multipart/", StringComparison.Ordinal))
                {
                    if (Snippet(partType, partEncoding, partBody, depth + 1) is { Length: > 0 } nested) return nested;
                }
                else if (media == "text/plain")
                {
                    if (Decode(partType, partEncoding, partBody, isHtml: false) is { Length: > 0 } plain) return plain;
                }
                else if (media == "text/html" && html is null) html = Decode(partType, partEncoding, partBody, isHtml: true);
            }
            return html ?? "";
        }
        if (type.Length > 0 && !type.StartsWith("text/", StringComparison.Ordinal)) return "";
        return Decode(contentType, transferEncoding, body, isHtml: type == "text/html");
    }

    private static string Decode(string contentType, string transferEncoding, byte[] body, bool isHtml)
    {
        var encoding = Charset(Parameter(contentType, "charset") ?? "utf-8");
        byte[] bytes = body;
        var te = transferEncoding.Trim().ToLowerInvariant();
        if (te == "base64")
        {
            var b64 = new string(Encoding.ASCII.GetString(body).Where(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=').ToArray());
            b64 = b64.TrimEnd('=');
            b64 = b64[..(b64.Length - b64.Length % 4)]; // the fetch may stop in the middle of a group
            try { bytes = Convert.FromBase64String(b64); } catch (FormatException) { return ""; }
        }
        else if (te == "quoted-printable") bytes = QuotedPrintable(Encoding.Latin1.GetString(body), header: false);
        var text = encoding.GetString(bytes);
        if (isHtml || LooksLikeHtml(text)) text = StripHtml(text);
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n')
            .Where(l => !l.TrimStart().StartsWith('>')) // quoted replies
            .Select(l => l.Trim());
        return Clean(string.Join(' ', lines), SnippetLength);
    }

    private static bool LooksLikeHtml(string text) => text.Contains("<html", StringComparison.OrdinalIgnoreCase) || text.Contains("<div", StringComparison.OrdinalIgnoreCase)
        || text.Contains("<p>", StringComparison.OrdinalIgnoreCase) || text.Contains("<table", StringComparison.OrdinalIgnoreCase);

    internal static string StripHtml(string html)
    {
        var text = ScriptOrStyle().Replace(html, " ");
        text = Tags().Replace(text, " ");
        return WebUtility.HtmlDecode(text);
    }

    /// <summary>Collapses whitespace, drops control characters and cuts at a word boundary.</summary>
    internal static string Clean(string text, int max)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max + 16));
        bool space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c is '​' or '‌' or '͏' or '­') { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
            if (sb.Length >= max + 16) break;
        }
        var s = sb.ToString();
        if (s.Length <= max) return s;
        var cut = s.LastIndexOf(' ', max);
        return (cut > max / 2 ? s[..cut] : s[..max]).TrimEnd(',', '.', ';', ':', '-') + "…";
    }

    private static byte[] QuotedPrintable(string text, bool header)
    {
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '=')
            {
                if (!header && i + 1 < text.Length && text[i + 1] == '\n') { i += 1; continue; } // soft line break
                if (!header && i + 2 < text.Length && text[i + 1] == '\r' && text[i + 2] == '\n') { i += 2; continue; }
                if (i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2]))
                {
                    bytes.Add((byte)Convert.ToInt32(text.Substring(i + 1, 2), 16));
                    i += 2;
                    continue;
                }
                if (i >= text.Length - 2) break; // cut off by the partial fetch
            }
            bytes.Add(c <= 0xFF ? (byte)c : (byte)'?');
        }
        return bytes.ToArray();
    }

    private static string PadBase64(string s) => s.Length % 4 == 0 ? s : s + new string('=', 4 - s.Length % 4);

    /// <summary>The encodings .NET has without code pages (invariant globalization); anything else is read as Latin-1, which never fails.</summary>
    private static Encoding Charset(string name) => name.Trim().Trim('"').ToLowerInvariant() switch
    {
        "utf-8" or "utf8" => Encoding.UTF8,
        "us-ascii" or "ascii" => Encoding.ASCII,
        "utf-16" => Encoding.Unicode,
        _ => Encoding.Latin1,
    };

    private static string MediaType(string contentType) => contentType.Split(';')[0].Trim().ToLowerInvariant();

    private static string? Parameter(string header, string name)
    {
        foreach (var part in header.Split(';').Skip(1))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && part[..eq].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return part[(eq + 1)..].Trim().Trim('"');
        }
        return null;
    }

    [GeneratedRegex(@"=\?([^?\s]+)\?([BbQq])\?([^?\s]*)\?=", RegexOptions.CultureInvariant)]
    private static partial Regex EncodedWord();

    [GeneratedRegex(@"\?=\s+=\?", RegexOptions.CultureInvariant)]
    private static partial Regex BetweenWords();

    [GeneratedRegex(@"\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"([+-])(\d{2})(\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetAtEnd();

    [GeneratedRegex(@"<(script|style|head)\b[^>]*>.*?(</\1>|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"<[^>]*>?", RegexOptions.CultureInvariant)]
    private static partial Regex Tags();
}
