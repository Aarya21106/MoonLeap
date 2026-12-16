using System.Text.Json;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using Xunit.Abstractions;

namespace MoonLeap.Core.Tests;

/// <summary>
/// Scores the whole text-to-command pipeline on real recogniser output (Data/utterances.tsv), so changes to matching are measured,
/// not guessed. Add rows whenever MoonLeap mishears something; the expected column says what the user meant.
/// </summary>
public class UtteranceAccuracyTests(ITestOutputHelper output)
{
    // Apps that are running during the evaluation (what "close ..." can pick from).
    internal static readonly string[] RunningNames = ["Discord", "Gemini", "Google Chrome", "Opera GX Browser", "File Explorer", "Visual Studio Code", "Terminal", "WhatsApp", "Claude", "Microsoft Store", "Spotify", "Notepad"];

    internal enum Outcome { Exact, Asked, Wrong, Miss, Nuisance }

    internal static IReadOnlyList<AppEntry> LoadCatalog()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "catalog.json")));
        return doc.RootElement.GetProperty("apps").EnumerateArray().Select(e => new AppEntry(
            e.GetProperty("name").GetString()!, e.GetProperty("id").GetString()!,
            e.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!).ToList(),
            e.TryGetProperty("publisher", out var p) ? p.GetString() : null)).ToList();
    }

    private static IEnumerable<(string Heard, string Expected)> LoadRows() =>
        File.ReadLines(Environment.GetEnvironmentVariable("MOONLEAP_UTTERANCES") ?? Path.Combine(AppContext.BaseDirectory, "Data", "utterances.tsv"))
            .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')).Select(c => (c[0], c[1]));

    /// <summary>What MoonLeap would do, in the same notation as the expected column; ask* = a "Did you mean" question listing these.</summary>
    internal static (string Action, string[] Asked) Run(string heard, IReadOnlyList<AppEntry> installed, IReadOnlyList<AppEntry> running)
    {
        switch (IntentParser.Parse(heard))
        {
            case null: return ("none", []);
            case WebSearchIntent: return ("search|web", []);
            case DesktopIntent d: return ($"desktop|{d.Action.ToString().ToLowerInvariant()}:{d.Target.Where.ToString().ToLowerInvariant()}{(d.Target.Number > 0 ? d.Target.Number : "")}", []);
            case ShowDesktopIntent: return ("desktop|show", []);
            case SystemSettingsIntent s: return ($"{(s.Close ? "close" : "open")}|settings:{s.Target.Name}", []);
            case AppIntent:
                var r = CommandInterpreter.Interpret(heard, installed, () => running, null, SystemSettings.Entries);
                string verb = r.Verb.ToString().ToLowerInvariant();
                if (r.Apps.Count > 0 && SystemSettings.FromEntry(r.Apps[0]) is not null && verb == "quit") verb = "close";
                string Label(AppEntry a) => SystemSettings.FromEntry(a) is not null ? $"{verb}|settings:{a.DisplayName}" : $"{verb}|app:{a.DisplayName}";
                return r.Kind switch
                {
                    InterpretationKind.Execute => (Label(r.Apps[0]), []),
                    InterpretationKind.Confirm => ("ask", r.Apps.Select(Label).ToArray()),
                    _ => ("none", []),
                };
            default: return (ParseLabel.Of(heard).Intent, []); // WhatsApp and the rest: judged by kind
        }
    }

    internal static Outcome Judge(string expected, (string Action, string[] Asked) got)
    {
        if (expected == "none") return got.Action == "none" ? Outcome.Exact : got.Action == "ask" ? Outcome.Nuisance : Outcome.Wrong;
        if (got.Action == expected) return Outcome.Exact;
        if (got.Action == "ask") return got.Asked.Contains(expected) ? Outcome.Asked : Outcome.Miss;
        return got.Action == "none" ? Outcome.Miss : Outcome.Wrong;
    }

    [Fact]
    public void ReportAccuracy()
    {
        var installed = LoadCatalog();
        var running = RunningNames.Select(n => installed.FirstOrDefault(a => a.DisplayName == n) ?? new AppEntry(n, n)).ToList();
        var counts = new Dictionary<Outcome, int>();
        var lines = new List<string>();
        foreach (var (heard, expected) in LoadRows())
        {
            var got = Run(heard, installed, running);
            var outcome = Judge(expected, got);
            counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
            if (outcome != Outcome.Exact)
                lines.Add($"{outcome,-6} \"{heard}\"  expected {expected}  got {got.Action}{(got.Asked.Length > 0 ? " [" + string.Join(" / ", got.Asked) + "]" : "")}");
        }
        int total = counts.Values.Sum();
        output.WriteLine($"exact {counts.GetValueOrDefault(Outcome.Exact)}/{total}  asked-right {counts.GetValueOrDefault(Outcome.Asked)}  wrong {counts.GetValueOrDefault(Outcome.Wrong)}  miss {counts.GetValueOrDefault(Outcome.Miss)}  needless-question {counts.GetValueOrDefault(Outcome.Nuisance)}");
        foreach (var l in lines) output.WriteLine(l);

        if (Environment.GetEnvironmentVariable("MOONLEAP_UTTERANCES") is not null) return; // comparing other transcript sets: report only

        // Ratchet: raise these as matching improves; they must never go back.
        Assert.True(counts.GetValueOrDefault(Outcome.Exact) + counts.GetValueOrDefault(Outcome.Asked) >= MinimumCorrect,
            $"only {counts.GetValueOrDefault(Outcome.Exact) + counts.GetValueOrDefault(Outcome.Asked)} of {total} resolved; see test output");
        Assert.True(counts.GetValueOrDefault(Outcome.Wrong) <= MaximumWrong, $"{counts.GetValueOrDefault(Outcome.Wrong)} wrong actions; see test output");
    }

    private const int MinimumCorrect = 175;
    private const int MaximumWrong = 0;
}
