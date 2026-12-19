using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Safety;

/// <summary>
/// Removes secrets from log lines and error messages before they are written or shown: Bearer / Basic / Token authorization values,
/// key=… / token=… / signature=… query values (signed URLs included), API keys by shape (sk-…, gsk_…, AIza…, AQ.…, xai-…, hf_…,
/// ghp_…), and user:password@ in URLs. Only the first <see cref="MaxScan"/> characters are scanned; the rest is cut off.
/// </summary>
public static class LogScrubber
{
    public const int MaxScan = 64 * 1024;
    public const string Mask = "[redacted]";
    private const RegexOptions Opt = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex AuthHeader = new(@"\b(bearer|basic|token|digest|negotiate|apikey|api-key|x-api-key|x-goog-api-key|authorization)(\s*[:=]?\s+|\s*[:=]\s*)([a-z0-9._~+/=\-]{8,})", Opt);
    private static readonly Regex QueryValue = new(@"([?&;](?:key|api_key|apikey|access_token|token|auth|sig|signature|x-amz-signature|x-amz-credential|x-goog-signature|x-goog-credential|se|sv|code|secret|password|client_secret)=)[^&\s#""']+", Opt);
    private static readonly Regex KeyShape = new(@"\b(?:sk-(?:ant-|proj-)?[a-z0-9_\-]{16,}|gsk_[a-z0-9]{16,}|aiza[a-z0-9_\-]{20,}|aq\.[a-z0-9_\-.]{20,}|xai-[a-z0-9]{16,}|hf_[a-z0-9]{16,}|gh[pousr]_[a-z0-9]{20,}|glpat-[a-z0-9_\-]{16,})", Opt);
    private static readonly Regex UrlUser = new(@"([a-z][a-z0-9+.\-]*://)[^/\s:@]+:[^/\s@]+@", Opt);

    /// <summary>The text with secrets masked; text past <see cref="MaxScan"/> characters is dropped.</summary>
    public static string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var t = text.Length > MaxScan ? text[..MaxScan] + " [truncated]" : text;
        // Cheap pre-check: most log lines carry none of the markers.
        if (!MayHoldSecret(t)) return t;
        t = UrlUser.Replace(t, "$1" + Mask + "@");
        // Only a value that looks like a credential (a digit or symbol in it, or long): "basic settings" stays.
        t = AuthHeader.Replace(t, m => m.Groups[3].Value is var v && (v.Length >= 20 || v.Any(c => !char.IsAsciiLetter(c)))
            ? m.Groups[1].Value + " " + Mask : m.Value);
        t = QueryValue.Replace(t, "$1" + Mask);
        t = KeyShape.Replace(t, Mask);
        return t;
    }

    private static bool MayHoldSecret(string t) =>
        t.Contains('=') || t.Contains('@') || t.Contains(':') || t.Contains('_') || t.Contains('-') || t.Contains('.')
        || t.Contains("bearer", StringComparison.OrdinalIgnoreCase) || t.Contains("basic", StringComparison.OrdinalIgnoreCase);

    /// <summary>A writer that scrubs every line before passing it on (install over Console.Out so every log line is cleaned).</summary>
    public sealed class Writer(TextWriter inner) : TextWriter
    {
        private readonly StringBuilder pending = new();
        public override Encoding Encoding => inner.Encoding;

        public override void Write(char value)
        {
            lock (pending)
            {
                if (value == '\n') { inner.WriteLine(Scrub(pending.ToString().TrimEnd('\r'))); pending.Clear(); inner.Flush(); }
                else pending.Append(value);
            }
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            lock (pending)
            {
                int start = 0;
                for (int nl; (nl = value.IndexOf('\n', start)) >= 0; start = nl + 1)
                {
                    pending.Append(value, start, nl - start);
                    inner.WriteLine(Scrub(pending.ToString().TrimEnd('\r')));
                    pending.Clear();
                }
                pending.Append(value, start, value.Length - start);
                // A prompt without a line break ("? Delete it? [y/n] ") is shown now, scrubbed on its own.
                if (pending.Length > 0 && start < value.Length && !value.EndsWith('\n'))
                {
                    inner.Write(Scrub(pending.ToString()));
                    pending.Clear();
                }
            }
            inner.Flush();
        }

        public override void WriteLine(string? value) => Write((value ?? "") + "\n");
        public override void WriteLine() => Write("\n");
        public override void Flush() { lock (pending) { if (pending.Length > 0) { inner.Write(Scrub(pending.ToString())); pending.Clear(); } } inner.Flush(); }
    }
}
