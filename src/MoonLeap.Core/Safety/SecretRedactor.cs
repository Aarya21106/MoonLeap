using System.Text.RegularExpressions;

namespace MoonLeap.Core.Safety;

/// <summary>
/// Hides what looks like a secret before screen text reaches a brain: the value of a field named password, PIN, CVV, OTP, secret,
/// token or API key; a card number (13-19 digits that pass the Luhn check); a long random token (24+ characters of base64 or hex);
/// and a 4-8 digit code in a field named code, OTP, PIN or verification. Hidden text becomes <see cref="Hidden"/>.
/// </summary>
public static partial class SecretRedactor
{
    public const string Hidden = "[hidden]";

    /// <summary>The value to show for a field labelled <paramref name="fieldName"/> (its name and automation id).</summary>
    public static string? Value(string? fieldName, string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var label = (fieldName ?? "").ToLowerInvariant();
        if (SecretField().IsMatch(label)) return Hidden;
        if (CodeField().IsMatch(label) && OtpLike().IsMatch(value.Trim())) return Hidden;
        return LooksSecret(value) ? Hidden : value;
    }

    /// <summary>Free text (an element's name): hidden whole when it is itself a card number or a token, otherwise unchanged.</summary>
    public static string Text(string? text) => string.IsNullOrEmpty(text) ? text ?? "" : LooksSecret(text) ? Hidden : text;

    /// <summary>A card number or a long random token, possibly inside a sentence ("Your key: sk-…").</summary>
    public static bool LooksSecret(string text)
    {
        foreach (Match m in CardLike().Matches(text))
        {
            var digits = new string(m.Value.Where(char.IsAsciiDigit).ToArray());
            if (digits.Length is >= 13 and <= 19 && Luhn(digits)) return true;
        }
        foreach (Match m in TokenLike().Matches(text))
        {
            var t = m.Value;
            if (t.Length >= 32 && t.All(char.IsAsciiHexDigit) && t.Any(char.IsAsciiDigit) && t.Any(char.IsAsciiLetter)) return true;
            int digits = t.Count(char.IsAsciiDigit);
            if (digits >= 3 && t.Any(char.IsAsciiLetterUpper) && t.Any(char.IsAsciiLetterLower)) return true;
        }
        return false;
    }

    private static bool Luhn(string digits)
    {
        int sum = 0;
        bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (dbl) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
            dbl = !dbl;
        }
        return sum % 10 == 0;
    }

    [GeneratedRegex(@"password|passwd|passcode|\bpin\b|cvv|cvc|security code|\botp\b|one.time|secret|token|api.?key|private key")]
    private static partial Regex SecretField();

    [GeneratedRegex(@"\bcode\b|\botp\b|\bpin\b|verification|verify|2fa|two.factor")]
    private static partial Regex CodeField();

    [GeneratedRegex(@"^\d{4,8}$")]
    private static partial Regex OtpLike();

    [GeneratedRegex(@"\d[\d \-]{11,22}\d")]
    private static partial Regex CardLike();

    [GeneratedRegex(@"[A-Za-z0-9+/=_\-]{24,}")]
    private static partial Regex TokenLike();
}
