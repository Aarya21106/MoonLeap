using System.Security.Cryptography;
using System.Text;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>The briefing's secrets: the calendar's secret ICS address and the mail app password.</summary>
public enum BriefingSecret { CalendarUrl, MailPassword }

/// <summary>
/// The same storage as <see cref="BrainKeyVault"/>: one DPAPI-encrypted file per secret (this Windows account only) in
/// %LOCALAPPDATA%\MoonLeap\keys, never in settings.json, never logged or shown again in full.
/// </summary>
public static class BriefingSecrets
{
    private static readonly byte[] Entropy = "MoonLeap.Briefing.v1"u8.ToArray();

    private static string PathFor(BriefingSecret s) => Path.Combine(BrainKeyVault.Folder, s == BriefingSecret.CalendarUrl ? "calendar-ics.bin" : "mail-password.bin");

    public static bool Exists(BriefingSecret s) => File.Exists(PathFor(s));

    public static void Save(BriefingSecret s, string value)
    {
        value = value.Trim();
        if (value.Length == 0) { Delete(s); return; }
        if (value.Length > 4096 || value.Any(char.IsControl)) throw new ArgumentException("That does not look right.", nameof(value));
        Directory.CreateDirectory(BrainKeyVault.Folder);
        var sealedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser);
        var target = PathFor(s);
        File.WriteAllBytes(target + ".tmp", sealedValue);
        File.Move(target + ".tmp", target, overwrite: true);
    }

    public static string? Load(BriefingSecret s)
    {
        try
        {
            var path = PathFor(s);
            return File.Exists(path) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser)) : null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Delete(BriefingSecret s)
    {
        try { File.Delete(PathFor(s)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
