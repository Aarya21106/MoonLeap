using System.Text.Json;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using Xunit.Abstractions;

namespace MoonLeap.Core.Tests;

/// <summary>
/// Report-only: scores the regex parser on data/commands/utterances.jsonl (set MOONLEAP_JSONL to its path), so any learned model is compared with a number.
/// Intent must match; for the commands that carry slots, the slots must match too.
/// </summary>
public class JsonlBaselineTests(ITestOutputHelper output)
{
    private static string Intent(Intent? i) => i switch
    {
        null => "none",
        DesktopIntent => "desktop",
        ShowDesktopIntent => "show_desktop",
        SystemSettingsIntent => "settings",
        WebSearchIntent => "web_search",
        WhatsAppMessageIntent => "whatsapp_message",
        WhatsAppCallIntent => "whatsapp_call",
        WhatsAppGroupIntent => "whatsapp_group",
        WhatsAppComposeIntent => "whatsapp_compose",
        WhatsAppSearchIntent => "whatsapp_search",
        WhatsAppChatIntent => "whatsapp_chat",
        WhatsAppLooseIntent => "whatsapp_loose",
        AppIntent a => ParsedCommand.IsWindowVerb(a.Command.Verb) ? "window" : "app",
        _ => "none",
    };

    private static string? S(JsonElement slots, string name) =>
        slots.ValueKind == JsonValueKind.Object && slots.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

    /// <summary>The slots worth comparing, in one string, or null when the intent has none to compare.</summary>
    private static string? Slots(Intent? i) => i switch
    {
        DesktopIntent d => $"{d.Action}|{d.Target.Where}|{d.Target.Number}|{d.App}".ToLowerInvariant(),
        AppIntent a => $"{a.Command.Verb}|{(CommandParser.IsForegroundReference(a.Command.Target) ? "" : a.Command.Target)}".ToLowerInvariant(),
        SystemSettingsIntent s => $"{s.Target.Name}|{s.Close}".ToLowerInvariant(),
        _ => null,
    };

    /// <summary>The dataset says "launch" and "force quit"; the parser has one verb for each.</summary>
    private static string? Verb(string? v) => v switch
    {
        "launch" or "start" or "run" or "fire up" or "bring up" or "switch to" => "open",
        "force close" => "forceclose",
        _ => v?.Replace(" ", ""),
    };

    private static string? Expected(string intent, JsonElement s) => intent switch
    {
        "desktop" => $"{S(s, "action")}|{S(s, "where")}|{S(s, "number") ?? "0"}|{S(s, "app")}".ToLowerInvariant(),
        "app" or "window" => $"{Verb(S(s, "verb"))}|{S(s, "target")}".ToLowerInvariant(),
        "settings" => $"{S(s, "name")}|{S(s, "close")}".ToLowerInvariant(),
        _ => null,
    };

    [Fact]
    public void ReportRegexBaseline()
    {
        var path = Environment.GetEnvironmentVariable("MOONLEAP_JSONL");
        if (path is null || !File.Exists(path)) return;
        var stats = new Dictionary<string, (int Total, int IntentOk, int SlotsOk)>();
        var misses = new List<string>();
        foreach (var line in File.ReadLines(path).Where(l => l.Trim().Length > 0))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("split").GetString() != "test") continue;
            var text = root.GetProperty("text").GetString()!;
            var intent = root.GetProperty("intent").GetString()!;
            if (intent == "multi") continue; // several commands in one take: not a single-intent row
            if (intent == "confirm")
            {
                // A spoken yes or no is read by ConfirmationParser, not the intent parser.
                var answer = Enum.Parse<Answer>(S(root.GetProperty("slots"), "answer")!, ignoreCase: true);
                var (ct, ci, cs) = stats.GetValueOrDefault("confirm");
                bool ok = ConfirmationParser.Parse(text) == answer;
                stats["confirm"] = (ct + 1, ci + (ok ? 1 : 0), cs + (ok ? 1 : 0));
                if (!ok) misses.Add($"\"{text}\"  expected confirm {answer}  got {ConfirmationParser.Parse(text)}");
                continue;
            }
            var got = IntentParser.Parse(text);
            bool intentOk = Intent(got) == intent;
            var want = Expected(intent, root.GetProperty("slots"));
            bool slotsOk = intentOk && (want is null || want == Slots(got));
            var (t, i, s) = stats.GetValueOrDefault(intent);
            stats[intent] = (t + 1, i + (intentOk ? 1 : 0), s + (slotsOk ? 1 : 0));
            if (!slotsOk) misses.Add($"\"{text}\"  expected {intent} {want}  got {Intent(got)} {Slots(got)}");
        }
        foreach (var (k, v) in stats.OrderByDescending(x => x.Value.Total))
            output.WriteLine($"{k,-18} n={v.Total,-4} intent {v.IntentOk * 100.0 / v.Total,5:F1}%  intent+slots {v.SlotsOk * 100.0 / v.Total,5:F1}%");
        output.WriteLine($"ALL n={stats.Values.Sum(v => v.Total)} intent {stats.Values.Sum(v => v.IntentOk) * 100.0 / stats.Values.Sum(v => v.Total):F1}%  intent+slots {stats.Values.Sum(v => v.SlotsOk) * 100.0 / stats.Values.Sum(v => v.Total):F1}%");
        foreach (var m in misses) output.WriteLine(m);
    }

    /// <summary>
    /// The whole pipeline the app runs: intent parser, then the interpreter against the app catalog and the Windows settings list.
    /// An app label is the app that was MEANT; rows whose app is not in the eval catalog (a game, MoonLeap itself) cannot be resolved and are left out.
    /// </summary>
    [Fact]
    public void ReportEndToEnd()
    {
        var path = Environment.GetEnvironmentVariable("MOONLEAP_JSONL");
        if (path is null || !File.Exists(path)) return;
        var installed = UtteranceAccuracyTests.LoadCatalog();
        var running = UtteranceAccuracyTests.RunningNames.Select(n => installed.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();
        var pool = installed.Concat(running).ToList();
        var counts = new Dictionary<UtteranceAccuracyTests.Outcome, int>();
        var perIntent = new Dictionary<string, (int Total, int Right)>();
        var lines = new List<string>();
        int skipped = 0;
        foreach (var line in File.ReadLines(path).Where(l => l.Trim().Length > 0))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var intent = root.GetProperty("intent").GetString()!;
            if (intent is "multi" or "confirm") continue;
            var heard = root.GetProperty("text").GetString()!;
            var slots = root.GetProperty("slots");
            string? expected = intent switch
            {
                "none" => "none",
                "web_search" => "search|web",
                "desktop" => $"desktop|{S(slots, "action")}:{S(slots, "where")}{(int.TryParse(S(slots, "number"), out var n) && n > 0 ? n : "")}".ToLowerInvariant(),
                "settings" => $"{(S(slots, "close") == "True" ? "close" : "open")}|settings:{S(slots, "name")}",
                "app" or "window" => AppLabel(Verb(S(slots, "verb")), S(slots, "target"), pool),
                _ => intent,
            };
            if (expected is null) { skipped++; continue; }
            // Closing, quitting or resizing an app means it was running when it was said.
            var rowRunning = running;
            if (intent is "app" or "window" && Verb(S(slots, "verb")) != "open" && AppMatcher.Rank(S(slots, "target") ?? "", pool).FirstOrDefault() is { } meant && !running.Any(a => a.DisplayName == meant.App.DisplayName))
                rowRunning = running.Append(meant.App).ToList();
            var got = UtteranceAccuracyTests.Run(heard, installed, rowRunning);
            var outcome = UtteranceAccuracyTests.Judge(expected, got);
            counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
            var (t, r) = perIntent.GetValueOrDefault(intent);
            perIntent[intent] = (t + 1, r + (outcome is UtteranceAccuracyTests.Outcome.Exact or UtteranceAccuracyTests.Outcome.Asked ? 1 : 0));
            if (outcome != UtteranceAccuracyTests.Outcome.Exact)
                lines.Add($"{outcome,-7} \"{heard}\"  expected {expected}  got {got.Action}{(got.Asked.Length > 0 ? " [" + string.Join(" / ", got.Asked) + "]" : "")}");
        }
        int total = counts.Values.Sum();
        output.WriteLine($"END-TO-END n={total} (+{skipped} left out: app not in the eval catalog)  exact {counts.GetValueOrDefault(UtteranceAccuracyTests.Outcome.Exact)}  asked-right {counts.GetValueOrDefault(UtteranceAccuracyTests.Outcome.Asked)}  wrong {counts.GetValueOrDefault(UtteranceAccuracyTests.Outcome.Wrong)}  miss {counts.GetValueOrDefault(UtteranceAccuracyTests.Outcome.Miss)}  needless-question {counts.GetValueOrDefault(UtteranceAccuracyTests.Outcome.Nuisance)}");
        foreach (var (k, v) in perIntent.OrderByDescending(x => x.Value.Total)) output.WriteLine($"E2E {k,-18} n={v.Total,-4} right {v.Right * 100.0 / v.Total,5:F1}%");
        foreach (var l in lines) output.WriteLine("E2E> " + l);
    }

    private static string? AppLabel(string? verb, string? target, IReadOnlyList<AppEntry> pool)
    {
        var best = target is null ? null : AppMatcher.Rank(target, pool).FirstOrDefault();
        if (best is null || best.Score < 0.9 || verb is null) return null;
        return $"{verb}|app:{best.App.DisplayName}";
    }
}

