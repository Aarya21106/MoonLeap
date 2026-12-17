using System.Security.Cryptography;
using System.Text;
using MoonLeap.Core.Settings;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>
/// API keys for the cloud brains, one file per provider, each encrypted with Windows DPAPI for this Windows account (useless on another
/// PC or account) and kept in %LOCALAPPDATA%\MoonLeap\keys, never in settings.json. Keys are never logged or shown again in full.
/// </summary>
public static class BrainKeyVault
{
    private static readonly byte[] Entropy = "MoonLeap.BrainKey.v1"u8.ToArray();

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "keys");

    private static string PathFor(BrainProvider provider) => Path.Combine(Folder, $"brain-{provider.ToString().ToLowerInvariant()}.bin");

    public static bool Exists(BrainProvider provider) => File.Exists(PathFor(provider));

    public static void Save(BrainProvider provider, string key)
    {
        key = key.Trim();
        if (key.Length == 0) { Delete(provider); return; }
        if (key.Length > 4096 || key.Any(char.IsControl)) throw new ArgumentException("That does not look like an API key.", nameof(key));
        Directory.CreateDirectory(Folder);
        var sealedKey = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser);
        var target = PathFor(provider);
        var temp = target + ".tmp";
        File.WriteAllBytes(temp, sealedKey);
        File.Move(temp, target, overwrite: true);
    }

    /// <summary>The key, or null if none is saved or it cannot be decrypted (another account, damaged file).</summary>
    public static string? Load(BrainProvider provider)
    {
        try
        {
            var path = PathFor(provider);
            return File.Exists(path) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser)) : null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>"sk-…abcd": enough to recognise a saved key without revealing it.</summary>
    public static string? Hint(BrainProvider provider) => Load(provider) is { Length: >= 8 } k ? $"{k[..3]}…{k[^4..]}" : Exists(provider) ? "saved" : null;

    public static void Delete(BrainProvider provider)
    {
        try { File.Delete(PathFor(provider)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
