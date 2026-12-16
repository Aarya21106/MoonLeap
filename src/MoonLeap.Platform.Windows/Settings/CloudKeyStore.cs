using System.Security.Cryptography;
using System.Text;

namespace MoonLeap.Platform.Windows.Settings;

/// <summary>
/// The user's cloud speech API key, encrypted with Windows DPAPI for this Windows account (so the file is useless on another PC or
/// account) and kept in %LOCALAPPDATA%\MoonLeap, never in settings.json, which is meant to be readable and shareable.
/// </summary>
public static class CloudKeyStore
{
    private static readonly byte[] Entropy = "MoonLeap.CloudKey.v1"u8.ToArray();

    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "cloud-key.bin");

    public static bool Exists => File.Exists(FilePath);

    public static void Save(string key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var sealedKey = ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Entropy, DataProtectionScope.CurrentUser);
        var temp = FilePath + ".tmp";
        File.WriteAllBytes(temp, sealedKey);
        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>The key, or null if none is saved or it cannot be decrypted (another account, damaged file).</summary>
    public static string? Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser))
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Delete()
    {
        try { File.Delete(FilePath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
