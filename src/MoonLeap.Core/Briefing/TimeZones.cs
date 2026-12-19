using System.Collections.Frozen;

namespace MoonLeap.Core.Briefing;

/// <summary>
/// Finds a time zone from a calendar's TZID: a Windows id ("India Standard Time", Outlook) or an IANA id ("Asia/Kolkata", Google).
/// The tray host runs with invariant globalization, where .NET cannot map IANA ids to Windows ones, so the common zones are mapped here.
/// </summary>
public static class TimeZones
{
    public static TimeZoneInfo? Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase) || id.Equals("Etc/UTC", StringComparison.OrdinalIgnoreCase)
            || id.Equals("GMT", StringComparison.OrdinalIgnoreCase) || id.Equals("Etc/GMT", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Utc;
        if (Find(id) is { } direct) return direct;
        if (IanaToWindows.TryGetValue(id, out var windowsId) && Find(windowsId) is { } mapped) return mapped;
        try
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var converted) && Find(converted) is { } viaIcu) return viaIcu;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        return null;
    }

    private static TimeZoneInfo? Find(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException or System.Security.SecurityException) { return null; }
    }

    private static readonly FrozenDictionary<string, string> IanaToWindows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Kolkata"] = "India Standard Time", ["Asia/Calcutta"] = "India Standard Time", ["Asia/Colombo"] = "Sri Lanka Standard Time",
        ["Asia/Dubai"] = "Arabian Standard Time", ["Asia/Muscat"] = "Arabian Standard Time", ["Asia/Riyadh"] = "Arab Standard Time",
        ["Asia/Qatar"] = "Arab Standard Time", ["Asia/Kuwait"] = "Arab Standard Time", ["Asia/Karachi"] = "Pakistan Standard Time",
        ["Asia/Dhaka"] = "Bangladesh Standard Time", ["Asia/Kathmandu"] = "Nepal Standard Time", ["Asia/Singapore"] = "Singapore Standard Time",
        ["Asia/Kuala_Lumpur"] = "Singapore Standard Time", ["Asia/Bangkok"] = "SE Asia Standard Time", ["Asia/Jakarta"] = "SE Asia Standard Time",
        ["Asia/Ho_Chi_Minh"] = "SE Asia Standard Time", ["Asia/Shanghai"] = "China Standard Time", ["Asia/Hong_Kong"] = "China Standard Time",
        ["Asia/Taipei"] = "Taipei Standard Time", ["Asia/Manila"] = "Singapore Standard Time", ["Asia/Tokyo"] = "Tokyo Standard Time",
        ["Asia/Seoul"] = "Korea Standard Time", ["Asia/Jerusalem"] = "Israel Standard Time", ["Asia/Tehran"] = "Iran Standard Time",
        ["Europe/London"] = "GMT Standard Time", ["Europe/Dublin"] = "GMT Standard Time", ["Europe/Lisbon"] = "GMT Standard Time",
        ["Europe/Paris"] = "Romance Standard Time", ["Europe/Brussels"] = "Romance Standard Time", ["Europe/Madrid"] = "Romance Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time", ["Europe/Amsterdam"] = "W. Europe Standard Time", ["Europe/Rome"] = "W. Europe Standard Time",
        ["Europe/Zurich"] = "W. Europe Standard Time", ["Europe/Vienna"] = "W. Europe Standard Time", ["Europe/Stockholm"] = "W. Europe Standard Time",
        ["Europe/Oslo"] = "W. Europe Standard Time", ["Europe/Copenhagen"] = "Romance Standard Time", ["Europe/Prague"] = "Central Europe Standard Time",
        ["Europe/Warsaw"] = "Central European Standard Time", ["Europe/Budapest"] = "Central Europe Standard Time", ["Europe/Athens"] = "GTB Standard Time",
        ["Europe/Bucharest"] = "GTB Standard Time", ["Europe/Helsinki"] = "FLE Standard Time", ["Europe/Kiev"] = "FLE Standard Time",
        ["Europe/Kyiv"] = "FLE Standard Time", ["Europe/Istanbul"] = "Turkey Standard Time", ["Europe/Moscow"] = "Russian Standard Time",
        ["Africa/Cairo"] = "Egypt Standard Time", ["Africa/Johannesburg"] = "South Africa Standard Time", ["Africa/Lagos"] = "W. Central Africa Standard Time",
        ["Africa/Nairobi"] = "E. Africa Standard Time", ["America/New_York"] = "Eastern Standard Time", ["America/Toronto"] = "Eastern Standard Time",
        ["America/Detroit"] = "Eastern Standard Time", ["America/Chicago"] = "Central Standard Time", ["America/Mexico_City"] = "Central Standard Time (Mexico)",
        ["America/Denver"] = "Mountain Standard Time", ["America/Phoenix"] = "US Mountain Standard Time", ["America/Los_Angeles"] = "Pacific Standard Time",
        ["America/Vancouver"] = "Pacific Standard Time", ["America/Anchorage"] = "Alaskan Standard Time", ["Pacific/Honolulu"] = "Hawaiian Standard Time",
        ["America/Halifax"] = "Atlantic Standard Time", ["America/Sao_Paulo"] = "E. South America Standard Time", ["America/Bogota"] = "SA Pacific Standard Time",
        ["America/Lima"] = "SA Pacific Standard Time", ["America/Argentina/Buenos_Aires"] = "Argentina Standard Time", ["America/Santiago"] = "Pacific SA Standard Time",
        ["Australia/Sydney"] = "AUS Eastern Standard Time", ["Australia/Melbourne"] = "AUS Eastern Standard Time", ["Australia/Brisbane"] = "E. Australia Standard Time",
        ["Australia/Adelaide"] = "Cen. Australia Standard Time", ["Australia/Perth"] = "W. Australia Standard Time", ["Pacific/Auckland"] = "New Zealand Standard Time",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
