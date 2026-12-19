using System.Globalization;
using System.Text;

namespace MoonLeap.Core.Briefing;

/// <summary>One meeting or appointment as it happens on a given day, in the viewer's time zone.</summary>
/// <param name="Start">Local wall-clock start (midnight for an all-day event).</param>
/// <param name="End">Local wall-clock end (the next midnight for a one-day all-day event).</param>
public sealed record CalendarOccurrence(string Summary, string Location, DateTime Start, DateTime End, bool AllDay);

/// <summary>A VEVENT as written in the file, before recurrence is expanded.</summary>
public sealed class IcsEvent
{
    public string Uid { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Location { get; set; } = "";
    public bool Cancelled { get; set; }
    internal IcsTime? Start { get; set; }
    internal IcsTime? End { get; set; }
    internal TimeSpan? Duration { get; set; }
    public string? RRule { get; set; }
    internal List<IcsTime> ExDates { get; } = [];
    internal IcsTime? RecurrenceId { get; set; }
}

/// <summary>A DATE or DATE-TIME value: a wall-clock time in a zone (null zone = floating, i.e. the viewer's), in UTC, or a whole day.</summary>
internal readonly record struct IcsTime(DateTime Wall, TimeZoneInfo? Zone, bool Utc, bool AllDay)
{
    /// <summary>The same instant in <paramref name="viewer"/>'s wall clock. An all-day date stays the same date.</summary>
    public DateTime ToViewer(TimeZoneInfo viewer)
    {
        if (AllDay) return Wall.Date;
        if (Utc) return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(Wall, DateTimeKind.Utc), viewer);
        if (Zone is null) return Wall;
        var unspecified = DateTime.SpecifyKind(Wall, DateTimeKind.Unspecified);
        // A wall time that does not exist (the hour skipped at a DST change) is moved past the gap instead of throwing.
        if (Zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
        return TimeZoneInfo.ConvertTime(unspecified, Zone, viewer);
    }

    public IcsTime With(DateTime wall) => this with { Wall = wall };
}

/// <summary>
/// A small RFC 5545 reader for the calendar feeds people can publish without an app registration (Google's "secret address in iCal
/// format", Outlook's published ICS): VEVENT with DTSTART/DTEND/DURATION (TZID, UTC, floating, all-day), SUMMARY, LOCATION, STATUS,
/// EXDATE, RECURRENCE-ID and RRULE (DAILY, WEEKLY with BYDAY, MONTHLY and YEARLY on the same date; INTERVAL, COUNT, UNTIL).
/// Anything else is ignored rather than failing the whole feed.
/// </summary>
public static class IcsCalendar
{
    /// <summary>The most events read from one feed, and the most occurrences one rule may produce while walking towards the window.</summary>
    public const int MaxEvents = 20_000;
    private const int MaxSteps = 20_000;

    public static List<IcsEvent> Parse(string ics, Func<string, TimeZoneInfo?>? zoneResolver = null)
    {
        var lines = Unfold(ics ?? "");
        var vtimezones = ReadVTimeZones(lines);
        TimeZoneInfo? Resolve(string? tzid)
        {
            if (string.IsNullOrWhiteSpace(tzid)) return null;
            var id = tzid.Trim().Trim('"');
            return (zoneResolver ?? TimeZones.Resolve)(id) ?? (vtimezones.TryGetValue(id, out var z) ? z : null);
        }

        var events = new List<IcsEvent>();
        IcsEvent? current = null;
        int depth = 0; // nesting inside the VEVENT (VALARM blocks have their own SUMMARY)
        foreach (var raw in lines)
        {
            if (!TrySplit(raw, out var name, out var parameters, out var value)) continue;
            if (name == "BEGIN")
            {
                if (current is null && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) { current = new IcsEvent(); depth = 0; }
                else if (current is not null) depth++;
                continue;
            }
            if (name == "END")
            {
                if (current is null) continue;
                if (depth > 0) { depth--; continue; }
                if (current.Start is not null && events.Count < MaxEvents) events.Add(current);
                current = null;
                continue;
            }
            if (current is null || depth > 0) continue;
            switch (name)
            {
                case "UID": current.Uid = value.Trim(); break;
                case "SUMMARY": current.Summary = Unescape(value).Trim(); break;
                case "LOCATION": current.Location = Unescape(value).Trim(); break;
                case "STATUS": current.Cancelled = value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART": current.Start = ParseTime(value, parameters, Resolve); break;
                case "DTEND": current.End = ParseTime(value, parameters, Resolve); break;
                case "DURATION": current.Duration = ParseDuration(value); break;
                case "RRULE": current.RRule = value.Trim(); break;
                case "RECURRENCE-ID": current.RecurrenceId = ParseTime(value, parameters, Resolve); break;
                case "EXDATE":
                    foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (ParseTime(part, parameters, Resolve) is { } ex) current.ExDates.Add(ex);
                    break;
            }
        }
        return events;
    }

    /// <summary>
    /// Every occurrence that overlaps [<paramref name="from"/>, <paramref name="to"/>) in <paramref name="viewer"/>'s wall clock, sorted by
    /// start. Cancelled events are left out; a moved instance (RECURRENCE-ID) replaces the one it moves.
    /// </summary>
    public static List<CalendarOccurrence> Expand(IEnumerable<IcsEvent> events, DateTime from, DateTime to, TimeZoneInfo viewer)
    {
        var list = events.ToList();
        // Instances that were moved or cancelled one by one: their original start, per UID.
        var overridden = list.Where(e => e.RecurrenceId is not null && e.Uid.Length > 0)
            .GroupBy(e => e.Uid)
            .ToDictionary(g => g.Key, g => g.Select(e => e.RecurrenceId!.Value.ToViewer(viewer)).ToHashSet());

        var result = new List<CalendarOccurrence>();
        foreach (var e in list)
        {
            if (e.Start is not { } start) continue;
            var length = Length(e, start);
            if (e.RecurrenceId is not null || e.RRule is null)
            {
                if (!e.Cancelled) AddIfOverlaps(result, e, start, length, from, to, viewer);
                continue;
            }
            if (e.Cancelled) continue;
            var excluded = e.ExDates.Select(x => x.ToViewer(viewer)).ToHashSet();
            if (overridden.TryGetValue(e.Uid, out var moved)) excluded.UnionWith(moved);
            foreach (var occurrence in Recur(start, RecurrenceRule.Parse(e.RRule), to, viewer))
            {
                if (excluded.Contains(occurrence.ToViewer(viewer))) continue;
                AddIfOverlaps(result, e, occurrence, length, from, to, viewer);
            }
        }
        return result.OrderBy(o => o.Start).ThenBy(o => o.Summary, StringComparer.Ordinal).ToList();
    }

    private static void AddIfOverlaps(List<CalendarOccurrence> result, IcsEvent e, IcsTime start, TimeSpan length, DateTime from, DateTime to, TimeZoneInfo viewer)
    {
        var s = start.ToViewer(viewer);
        var end = start.AllDay ? s + length : start.With(start.Wall + length).ToViewer(viewer);
        if (end <= s) end = start.AllDay ? s.AddDays(1) : s;
        bool overlaps = s < to && (end > from || (end == s && s >= from));
        if (overlaps) result.Add(new CalendarOccurrence(e.Summary.Length > 0 ? e.Summary : "Busy", e.Location, s, end, start.AllDay));
    }

    private static TimeSpan Length(IcsEvent e, IcsTime start)
    {
        if (e.End is { } end)
        {
            var span = end.AllDay || start.AllDay ? end.Wall.Date - start.Wall.Date
                : end.Utc == start.Utc && Equals(end.Zone, start.Zone) ? end.Wall - start.Wall
                : end.ToViewer(TimeZoneInfo.Utc) - start.ToViewer(TimeZoneInfo.Utc);
            return span > TimeSpan.Zero ? span : start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        }
        if (e.Duration is { } d && d > TimeSpan.Zero) return d;
        return start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
    }

    /// <summary>The starts a rule produces, in the event's own wall clock (so a weekly 9:00 stays 9:00 across a DST change), until <paramref name="to"/>.</summary>
    private static IEnumerable<IcsTime> Recur(IcsTime start, RecurrenceRule rule, DateTime to, TimeZoneInfo viewer)
    {
        if (rule.Freq is null) { yield return start; yield break; }
        int produced = 0;
        bool Done(IcsTime t) => (rule.Count is { } c && produced >= c) || (rule.Until is { } u && After(t, u, viewer));

        if (rule.Freq == "WEEKLY" && rule.ByDay.Count > 0)
        {
            var days = rule.ByDay.OrderBy(d => ((int)d + 6) % 7).ToList(); // Monday first
            var weekStart = start.Wall.Date.AddDays(-(((int)start.Wall.DayOfWeek + 6) % 7));
            for (int step = 0; step < MaxSteps; step++)
            {
                var week = weekStart.AddDays(7L * rule.Interval * step);
                foreach (var day in days)
                {
                    var wall = week.AddDays(((int)day + 6) % 7) + start.Wall.TimeOfDay;
                    if (wall < start.Wall) continue;
                    var t = start.With(wall);
                    if (Done(t) || t.ToViewer(viewer) >= to) yield break;
                    produced++;
                    yield return t;
                }
            }
            yield break;
        }

        for (int step = 0; step < MaxSteps; step++)
        {
            DateTime wall;
            try
            {
                wall = rule.Freq switch
                {
                    "DAILY" => start.Wall.AddDays((double)step * rule.Interval),
                    "WEEKLY" => start.Wall.AddDays(7.0 * step * rule.Interval),
                    "MONTHLY" => start.Wall.AddMonths(step * rule.Interval),
                    "YEARLY" => start.Wall.AddYears(step * rule.Interval),
                    _ => step == 0 ? start.Wall : DateTime.MaxValue,
                };
            }
            catch (ArgumentOutOfRangeException) { yield break; }
            if (wall == DateTime.MaxValue) yield break;
            // MONTHLY on the 31st skips the months without one (RFC 5545), instead of AddMonths' clamp to the 30th.
            if (rule.Freq is "MONTHLY" or "YEARLY" && wall.Day != start.Wall.Day) continue;
            var t = start.With(wall);
            if (Done(t) || t.ToViewer(viewer) >= to) yield break;
            produced++;
            yield return t;
        }
    }

    private static bool After(IcsTime t, IcsTime until, TimeZoneInfo viewer) => until.AllDay
        ? t.Wall.Date > until.Wall.Date
        : t.ToViewer(viewer) > until.ToViewer(viewer);

    // ---- lines and values ----

    /// <summary>Joins folded lines (a line that starts with a space or tab continues the one before).</summary>
    internal static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        var sb = new StringBuilder();
        foreach (var piece in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            if (piece.Length > 0 && (piece[0] == ' ' || piece[0] == '\t')) { sb.Append(piece, 1, piece.Length - 1); continue; }
            if (sb.Length > 0) lines.Add(sb.ToString());
            sb.Clear().Append(piece);
        }
        if (sb.Length > 0) lines.Add(sb.ToString());
        return lines;
    }

    /// <summary>"DTSTART;TZID=Asia/Kolkata:20261219T093000" into the name, its parameters and the value. Colons inside quoted parameters are kept.</summary>
    internal static bool TrySplit(string line, out string name, out Dictionary<string, string> parameters, out string value)
    {
        parameters = new(StringComparer.OrdinalIgnoreCase);
        name = ""; value = "";
        bool quoted = false;
        int colon = -1;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) { colon = i; break; }
        }
        if (colon <= 0) return false;
        var head = line[..colon].Split(';');
        name = head[0].Trim().ToUpperInvariant();
        for (int i = 1; i < head.Length; i++)
        {
            var eq = head[i].IndexOf('=', StringComparison.Ordinal);
            if (eq > 0) parameters[head[i][..eq].Trim()] = head[i][(eq + 1)..].Trim().Trim('"');
        }
        value = line[(colon + 1)..];
        return name.Length > 0;
    }

    internal static string Unescape(string value)
    {
        if (!value.Contains('\\', StringComparison.Ordinal)) return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 >= value.Length) { sb.Append(value[i]); continue; }
            var next = value[++i];
            sb.Append(next is 'n' or 'N' ? '\n' : next);
        }
        return sb.ToString();
    }

    internal static IcsTime? ParseTime(string value, IReadOnlyDictionary<string, string> parameters, Func<string?, TimeZoneInfo?> resolve)
    {
        value = value.Trim();
        bool dateOnly = (parameters.TryGetValue("VALUE", out var kind) && kind.Equals("DATE", StringComparison.OrdinalIgnoreCase)) || value.Length == 8;
        if (dateOnly)
            return DateTime.TryParseExact(value[..Math.Min(8, value.Length)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? new IcsTime(d, null, false, true) : null;
        bool utc = value.EndsWith('Z');
        var body = utc ? value[..^1] : value;
        if (!DateTime.TryParseExact(body, ["yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall)) return null;
        if (utc) return new IcsTime(wall, null, true, false);
        parameters.TryGetValue("TZID", out var tzid);
        return new IcsTime(wall, resolve(tzid), false, false);
    }

    /// <summary>"PT1H30M", "P1D", "-PT15M" (negative durations are treated as none).</summary>
    internal static TimeSpan? ParseDuration(string value)
    {
        value = value.Trim().ToUpperInvariant();
        if (value.StartsWith('+')) value = value[1..];
        if (value.Length < 2 || value[0] != 'P') return null;
        var total = TimeSpan.Zero;
        int number = 0;
        bool any = false;
        foreach (var ch in value.AsSpan(1))
        {
            if (char.IsAsciiDigit(ch)) { number = Math.Min(number * 10 + (ch - '0'), 1_000_000); any = true; continue; }
            switch (ch)
            {
                case 'W': total += TimeSpan.FromDays(7 * number); break;
                case 'D': total += TimeSpan.FromDays(number); break;
                case 'H': total += TimeSpan.FromHours(number); break;
                case 'M': total += TimeSpan.FromMinutes(number); break;
                case 'S': total += TimeSpan.FromSeconds(number); break;
                case 'T': break;
                default: return null;
            }
            number = 0;
        }
        return any ? total : null;
    }

    /// <summary>
    /// VTIMEZONE blocks, read only well enough to fall back on when a TZID is not a zone Windows knows: the STANDARD offset (and DAYLIGHT,
    /// when present, with its RRULE's month and week). Most feeds name a real zone, so this is the last resort.
    /// </summary>
    private static Dictionary<string, TimeZoneInfo> ReadVTimeZones(List<string> lines)
    {
        var zones = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);
        string? tzid = null, section = null;
        TimeSpan? standard = null;
        foreach (var raw in lines)
        {
            if (!TrySplit(raw, out var name, out _, out var value)) continue;
            var v = value.Trim().ToUpperInvariant();
            if (name == "BEGIN" && v == "VTIMEZONE") { tzid = null; standard = null; section = null; }
            else if (name == "BEGIN" && v is "STANDARD" or "DAYLIGHT") section = v;
            else if (name == "END" && v is "STANDARD" or "DAYLIGHT") section = null;
            else if (name == "TZID" && section is null) tzid = value.Trim();
            else if (name == "TZOFFSETTO" && section == "STANDARD") standard = ParseOffset(v);
            else if (name == "END" && v == "VTIMEZONE" && tzid is not null && standard is { } offset && !zones.ContainsKey(tzid))
            {
                try { zones[tzid] = TimeZoneInfo.CreateCustomTimeZone("ics:" + tzid, offset, tzid, tzid); }
                catch (ArgumentException) { }
            }
        }
        return zones;
    }

    private static TimeSpan? ParseOffset(string v)
    {
        if (v.Length < 5 || (v[0] != '+' && v[0] != '-')) return null;
        if (!int.TryParse(v.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            || !int.TryParse(v.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) || h > 14 || m > 59) return null;
        var span = new TimeSpan(h, m, 0);
        return v[0] == '-' ? -span : span;
    }
}

/// <summary>The parts of an RRULE this reader follows.</summary>
internal sealed record RecurrenceRule(string? Freq, int Interval, int? Count, IcsTime? Until, IReadOnlyList<DayOfWeek> ByDay)
{
    public static RecurrenceRule Parse(string rrule)
    {
        string? freq = null;
        int interval = 1;
        int? count = null;
        IcsTime? until = null;
        var byDay = new List<DayOfWeek>();
        bool unsupported = false;
        foreach (var part in rrule.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            var key = part[..eq].ToUpperInvariant();
            var value = part[(eq + 1)..].Trim();
            switch (key)
            {
                case "FREQ": freq = value.ToUpperInvariant(); break;
                case "INTERVAL" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i is > 0 and <= 1000: interval = i; break;
                case "COUNT" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var c) && c > 0: count = c; break;
                case "UNTIL": until = IcsCalendar.ParseTime(value, new Dictionary<string, string>(), _ => null); break;
                case "BYDAY":
                    foreach (var d in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var code = d.Length >= 2 ? d[^2..].ToUpperInvariant() : "";
                        if (d.Length > 2) unsupported = true; // "1MO", "-1FR": a position inside a month or year
                        DayOfWeek? day = code switch
                        {
                            "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
                            "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null,
                        };
                        if (day is { } x && !byDay.Contains(x)) byDay.Add(x);
                    }
                    break;
                case "BYMONTHDAY" or "BYSETPOS" or "BYYEARDAY" or "BYWEEKNO" or "BYHOUR" or "BYMINUTE" or "BYMONTH": unsupported = true; break;
            }
        }
        // DAILY with BYDAY ("every weekday") is the same as WEEKLY with those days.
        if (freq == "DAILY" && byDay.Count > 0 && interval == 1) freq = "WEEKLY";
        // Rules this reader cannot follow (the 2nd Tuesday, BYMONTHDAY lists): only the first occurrence is shown, not wrong ones.
        if (unsupported && !(freq == "WEEKLY" && byDay.Count > 0 && !rrule.Contains("BYSETPOS", StringComparison.OrdinalIgnoreCase)
            && !rrule.Contains("BYMONTH", StringComparison.OrdinalIgnoreCase))) return new(null, 1, null, null, []);
        if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) return new(null, 1, null, null, []);
        if (freq != "WEEKLY") byDay.Clear();
        return new(freq, interval, count, until, byDay);
    }
}
