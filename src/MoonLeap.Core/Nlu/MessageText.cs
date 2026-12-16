using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>Tidies the words of a message: "tell him that his shoelace is untied" is sent as "his shoelace is untied".</summary>
public static partial class MessageText
{
    [GeneratedRegex(@"^(?:(?:and\s+)?(?:say|saying|says|that says)|tell\s+(?:him|her|them)(?:\s+(?:that|to))?|that)[,:]?\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadIn();

    public static string Clean(string body)
    {
        body = body.Trim();
        var stripped = LeadIn().Replace(body, "", 1).Trim();
        return stripped.Length == 0 ? body : stripped;
    }
}
