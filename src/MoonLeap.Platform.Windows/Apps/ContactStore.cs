using System.Text;
using System.Text.Json;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Contacts;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Local contacts file: { "Mom": "+919812345678", "Rahul": "919876543210" }. Never uploaded anywhere.</summary>
public static class ContactStore
{
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap", "contacts.json");

    public static IReadOnlyList<AppEntry> Load()
    {
        if (!File.Exists(FilePath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, "{\n}\n");
            return [];
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var contacts = new List<AppEntry>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var digits = new string((prop.Value.GetString() ?? "").Where(char.IsDigit).ToArray());
            if (digits.Length >= 8) contacts.Add(new AppEntry(prop.Name, digits));
        }
        return contacts;
    }

    /// <summary>Adds the contacts in a .vcf file to contacts.json. Existing entries are kept (manual edits win). Returns (added, skipped).</summary>
    public static (int Added, int Skipped) ImportVcf(string vcfPath, string? defaultCountryCode = "91")
    {
        var imported = VcfParser.Parse(File.ReadAllText(vcfPath), defaultCountryCode);
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(FilePath))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var prop in doc.RootElement.EnumerateObject()) all[prop.Name] = prop.Value.GetString() ?? "";
        }

        int added = 0, skipped = 0;
        foreach (var c in imported)
        {
            var existing = all.Where(kv => new string(kv.Value.Where(char.IsDigit).ToArray()) == c.Number).Any();
            if (existing || all.ContainsKey(c.Name)) { skipped++; continue; } // same number or same name already saved
            all[c.Name] = "+" + c.Number;
            added++;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            foreach (var kv in all) w.WriteString(kv.Key, kv.Value);
            w.WriteEndObject();
        }
        File.WriteAllText(FilePath, Encoding.UTF8.GetString(stream.ToArray()) + "\n");
        return (added, skipped);
    }
}
