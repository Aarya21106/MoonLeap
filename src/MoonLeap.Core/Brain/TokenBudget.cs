using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonLeap.Core.Brain;

/// <summary>
/// Cloud tokens used per day, for the daily budget. Keeps only the last <see cref="DaysKept"/> days, counted back from the newest day
/// (adds older than that are ignored). Adding to a day drops any day more than a week after it (the clock went back, or a damaged
/// file had a future date), so a bad date can never freeze today's count at zero. Thread-safe.
/// </summary>
public sealed class TokenLedger
{
    public const int DaysKept = 7;
    private const string DayFormat = "yyyy-MM-dd";

    private readonly Dictionary<DateOnly, int> _days = [];
    private readonly Lock _lock = new();

    public int UsedOn(DateOnly day)
    {
        lock (_lock) return _days.TryGetValue(day, out var n) ? n : 0;
    }

    /// <summary>Adds tokens to a day (zero or negative is ignored; the count stops at int.MaxValue) and drops days outside the window.</summary>
    public void Add(DateOnly day, int tokens)
    {
        lock (_lock)
        {
            // More than a week after the day being added: the clock went back, or a damaged file had a future date.
            foreach (var d in _days.Keys.Where(d => d > day.AddDays(DaysKept)).ToList()) _days.Remove(d);
            var newest = _days.Count > 0 && _days.Keys.Max() > day ? _days.Keys.Max() : day;
            var oldest = newest.AddDays(-(DaysKept - 1));
            foreach (var d in _days.Keys.Where(d => d < oldest).ToList()) _days.Remove(d);
            if (tokens <= 0 || day < oldest) return;
            _days[day] = SaturatingAdd(_days.GetValueOrDefault(day), tokens);
        }
    }

    public string ToJson()
    {
        List<TokenDay> rows;
        lock (_lock) rows = _days.OrderBy(kv => kv.Key).Select(kv => new TokenDay { Day = kv.Key.ToString(DayFormat, CultureInfo.InvariantCulture), Tokens = kv.Value }).ToList();
        return JsonSerializer.Serialize(rows, TokenLedgerJson.Default.ListTokenDay);
    }

    /// <summary>
    /// Reads a ledger saved by <see cref="ToJson"/>. Missing or damaged JSON gives an empty ledger; a bad row (bad date, negative count)
    /// is skipped on its own. A day listed twice is summed. Only the most recent <see cref="DaysKept"/> days are kept.
    /// </summary>
    public static TokenLedger FromJson(string? json)
    {
        var ledger = new TokenLedger();
        if (string.IsNullOrWhiteSpace(json)) return ledger;
        List<TokenDay>? rows;
        try { rows = JsonSerializer.Deserialize(json, TokenLedgerJson.Default.ListTokenDay); }
        catch (JsonException) { return ledger; }
        catch (NotSupportedException) { return ledger; }
        if (rows is null) return ledger;

        foreach (var row in rows)
        {
            if (row is null || row.Tokens < 0) continue;
            if (!DateOnly.TryParseExact(row.Day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            ledger._days[day] = SaturatingAdd(ledger._days.GetValueOrDefault(day), row.Tokens);
        }
        if (ledger._days.Count > 0)
        {
            var oldest = ledger._days.Keys.Max().AddDays(-(DaysKept - 1));
            foreach (var d in ledger._days.Keys.Where(d => d < oldest).ToList()) ledger._days.Remove(d);
        }
        return ledger;
    }

    private static int SaturatingAdd(int a, int b) => (int)Math.Min(int.MaxValue, (long)a + b);
}

/// <summary>One saved day of the ledger.</summary>
internal sealed class TokenDay
{
    public string? Day { get; set; }
    public int Tokens { get; set; }
}

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(List<TokenDay>))]
internal sealed partial class TokenLedgerJson : JsonSerializerContext;
