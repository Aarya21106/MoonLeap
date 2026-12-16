using System.Text;

namespace MoonLeap.Core.Contacts;

/// <summary>A contact read from a vCard: a display name and one WhatsApp-ready phone number (digits, with country code).</summary>
public sealed record VcfContact(string Name, string Number);

/// <summary>Reads .vcf (vCard 2.1 / 3.0 / 4.0) exports from Android, iPhone, Google Contacts and Outlook.</summary>
public static class VcfParser
{
    /// <param name="defaultCountryCode">Prepended to local numbers that have no "+" or "00" prefix (for example "91" for India). Null leaves them as they are.</param>
    public static IReadOnlyList<VcfContact> Parse(string vcf, string? defaultCountryCode = null)
    {
        var result = new List<VcfContact>();
        string? fn = null, structured = null;
        var numbers = new List<(string Digits, bool Mobile)>();
        var inCard = false;

        foreach (var line in Unfold(vcf))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var head = line[..colon].Split(';');
            var name = head[0];
            var dot = name.IndexOf('.'); // group prefix, e.g. item1.TEL
            if (dot >= 0) name = name[(dot + 1)..];
            name = name.ToUpperInvariant();
            var value = line[(colon + 1)..];
            var parameters = head.Skip(1).Select(p => p.ToUpperInvariant()).ToArray();

            if (name == "BEGIN" && value.Equals("VCARD", StringComparison.OrdinalIgnoreCase))
            {
                inCard = true; fn = null; structured = null; numbers.Clear();
            }
            else if (name == "END" && value.Equals("VCARD", StringComparison.OrdinalIgnoreCase))
            {
                if (inCard && numbers.Count > 0)
                {
                    var display = !string.IsNullOrWhiteSpace(fn) ? fn!.Trim() : structured?.Trim();
                    if (!string.IsNullOrWhiteSpace(display))
                        result.Add(new VcfContact(display, (numbers.FirstOrDefault(n => n.Mobile).Digits ?? numbers[0].Digits)));
                }
                inCard = false;
            }
            else if (!inCard) { }
            else if (name == "FN") fn = Decode(value, parameters);
            else if (name == "N")
            {
                // N:Family;Given;Additional;Prefix;Suffix. Only used when FN is missing.
                var parts = Decode(value, parameters).Split(';');
                structured = string.Join(' ', new[] { Get(parts, 1), Get(parts, 2), Get(parts, 0) }.Where(p => p.Length > 0));
            }
            else if (name == "TEL")
            {
                var digits = Normalize(value, defaultCountryCode);
                if (digits is not null)
                    numbers.Add((digits, parameters.Any(p => p.Contains("CELL") || p.Contains("MOBILE"))));
            }
        }
        return result;

        static string Get(string[] a, int i) => i < a.Length ? a[i].Trim() : "";
    }

    /// <summary>"+91 98123-45678" to "919812345678"; null when it cannot be a dialable number.</summary>
    public static string? Normalize(string raw, string? defaultCountryCode)
    {
        raw = raw.Trim();
        if (raw.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) raw = raw[4..];
        var ext = raw.IndexOfAny([';', 'x', 'X', ',']); // extensions: not part of the number
        if (ext > 0) raw = raw[..ext];
        var international = raw.StartsWith('+') || raw.StartsWith("00");
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        if (raw.StartsWith("00")) digits = digits[2..];
        if (!international)
        {
            digits = digits.TrimStart('0'); // national trunk prefix
            if (!string.IsNullOrEmpty(defaultCountryCode) && digits.Length is >= 7 and <= 11) digits = defaultCountryCode + digits;
        }
        return digits.Length is >= 8 and <= 15 ? digits : null;
    }

    private static IEnumerable<string> Unfold(string text)
    {
        var sb = new StringBuilder();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var raw in lines)
        {
            if (sb.Length > 0 && (raw.StartsWith(' ') || raw.StartsWith('\t'))) { sb.Append(raw.AsSpan(1)); continue; } // RFC folding
            if (sb.Length > 0 && sb[^1] == '=' && IsQuotedPrintable(sb)) { sb.Length--; sb.Append(raw); continue; } // QP soft break
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(raw);
        }
        if (sb.Length > 0) yield return sb.ToString();

        static bool IsQuotedPrintable(StringBuilder b)
        {
            var s = b.ToString();
            var colon = s.IndexOf(':');
            return colon > 0 && s[..colon].Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string Decode(string value, string[] parameters)
    {
        if (!parameters.Any(p => p.Contains("QUOTED-PRINTABLE"))) return Unescape(value);
        var bytes = new List<byte>();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '=' && i + 2 < value.Length && Uri.IsHexDigit(value[i + 1]) && Uri.IsHexDigit(value[i + 2]))
            {
                bytes.Add(Convert.ToByte(value.Substring(i + 1, 2), 16));
                i += 2;
            }
            else bytes.AddRange(Encoding.UTF8.GetBytes(value[i].ToString()));
        }
        return Unescape(Encoding.UTF8.GetString(bytes.ToArray()));
    }

    private static string Unescape(string v) => v.Replace("\\,", ",").Replace("\\n", " ").Replace("\\N", " ").Replace("\\\\", "\\");
}
