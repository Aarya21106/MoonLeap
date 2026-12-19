using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Speech;

/// <summary>Names the user's PC knows: installed apps (and folders or sites said like apps) and contacts. Built once per utterance or cached.</summary>
public sealed class TranscriptVocabulary
{
    public TranscriptVocabulary(IEnumerable<string> apps, IEnumerable<string> contacts)
    {
        Apps = Prepare(apps);
        Contacts = Prepare(contacts);
    }

    public static TranscriptVocabulary Empty { get; } = new([], []);

    /// <summary>(as written, normalised) pairs, longest first so a full name wins over a word inside it.</summary>
    internal IReadOnlyList<(string Written, string Heard)> Apps { get; }
    internal IReadOnlyList<(string Written, string Heard)> Contacts { get; }

    private static List<(string, string)> Prepare(IEnumerable<string> names) =>
        names.Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => (Written: n.Trim(), Heard: TextNormalizer.Normalize(n)))
            .Where(n => n.Heard.Length >= 3 && n.Heard.Split(' ').Length <= 4)
            .DistinctBy(n => n.Heard, StringComparer.Ordinal)
            .OrderByDescending(n => n.Heard.Length)
            .ToList<(string, string)>();
}

/// <summary>What <see cref="TranscriptRepair.Repair"/> did: the text to use, and why it changed (for the log).</summary>
public sealed record TranscriptRepairResult(string Text, bool Changed, string? Reason)
{
    public static TranscriptRepairResult Unchanged(string text) => new(text, false, null);
}

/// <summary>
/// Fixes words a recogniser got wrong in the places a command keeps its key words, by how they sound: the command verb
/// ("lunch notepad"), the app after it ("open no pad", "open spot if eye"), the app a request is for ("play believer on spot if
/// eye"), the contact after message or call, and the Tamil verb at the end of a Tanglish command ("notepad open pannoo").
/// <para>
/// The bar for a change is high, because a wrong command is worse than one that is not understood and can be said again:
/// a snap is kept only when the snapped text is a command and the original is not, or when both are commands but the original
/// named nothing the PC knows and the snapped one names a known app or contact exactly. A verb is never changed in a sentence that
/// already parses. Dictation and message bodies must not be passed here.
/// </para>
/// </summary>
public static class TranscriptRepair
{
    /// <summary>Sound similarity (see <see cref="SoundMatcher"/>) a word needs to be snapped to a command verb or a Tamil verb.</summary>
    public const double VerbSimilarity = 0.80;
    /// <summary>Sound similarity a span of words needs to be snapped to a known app or contact name.</summary>
    public const double NameSimilarity = 0.78;
    /// <summary>Lower than for English verbs: an English model writes "podu" as "paju" (0.76). Only used at the very end of a Tanglish command.</summary>
    public const double TamilVerbSimilarity = 0.75;

    /// <summary>English command verbs, as they start a command. Destructive verbs (force close, delete) are left out on purpose.</summary>
    private static readonly string[] Verbs =
    [
        "open", "close", "launch", "start", "play", "pause", "resume", "search", "scroll", "minimize", "maximize", "restore",
        "switch", "message", "call", "mute", "unmute", "show", "read", "take", "type", "volume", "next", "previous", "skip",
    ];

    /// <summary>Verbs whose object is an app ("open X", "switch to X").</summary>
    private static readonly HashSet<string> AppVerbs = new(StringComparer.Ordinal)
    {
        "open", "close", "launch", "start", "quit", "exit", "minimize", "maximize", "restore", "switch", "go", "show",
    };

    /// <summary>Verbs whose object is a person.</summary>
    private static readonly HashSet<string> ContactVerbs = new(StringComparer.Ordinal) { "message", "call", "text", "whatsapp", "ping" };

    /// <summary>Tamil verbs that end a Tanglish command; only snapped at the very end, after an English verb or an app.</summary>
    private static readonly string[] TamilVerbs = ["pannu", "podu", "moodu", "thora", "anuppu", "venum", "niruthu"];

    /// <summary>Words that end the name after a verb ("open notepad and type hello", "play believer on spotify").</summary>
    private static readonly HashSet<string> SpanStops = new(StringComparer.Ordinal)
    {
        "and", "then", "on", "in", "with", "to", "for", "la", "le", "ku", "ah", "aa", "please", "now",
    };

    private static readonly HashSet<string> LeadingFillers = new(StringComparer.Ordinal) { "please", "hey", "ok", "okay", "so", "now", "can", "you", "could" };

    private sealed record Edit(int Start, int Length, string Replacement, bool IsVerb, string Why);

    /// <summary>The repaired transcript, or the original when nothing safe could be fixed.</summary>
    /// <param name="understood">Whether a text is a command; the parser by default.</param>
    public static TranscriptRepairResult Repair(string transcript, TranscriptVocabulary vocabulary, Func<string, bool>? understood = null)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return TranscriptRepairResult.Unchanged(transcript);
        understood ??= static s => IntentParser.Parse(s) is not null;

        var tokens = transcript.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var heard = tokens.Select(t => TextNormalizer.Normalize(t)).ToArray();
        if (heard.Count(h => h.Length > 0) < 2 || tokens.Length > 14) return TranscriptRepairResult.Unchanged(transcript);

        var edits = new List<Edit>();
        int verbAt = FirstContentWord(heard);
        if (verbAt < 0) return TranscriptRepairResult.Unchanged(transcript);

        // 1. The command verb at the start, and its object.
        var verb = heard[verbAt];
        bool knownVerb = Verbs.Contains(verb) || AppVerbs.Contains(verb) || ContactVerbs.Contains(verb);
        if (!knownVerb && BestVerb(verb) is { } snappedVerb)
        {
            edits.Add(new Edit(verbAt, 1, snappedVerb, true, $"\"{tokens[verbAt]}\" → {snappedVerb}"));
            verb = snappedVerb;
        }
        int objectAt = verbAt + 1;
        if (verb is "switch" or "go" && objectAt < heard.Length && heard[objectAt] == "to") objectAt++;
        if (AppVerbs.Contains(verb)) AddNameEdit(edits, tokens, heard, objectAt, vocabulary.Apps, untilEnd: false);
        else if (ContactVerbs.Contains(verb))
        {
            if (objectAt < heard.Length && heard[objectAt] is "to" or "with") objectAt++;
            AddNameEdit(edits, tokens, heard, objectAt, vocabulary.Contacts, untilEnd: false);
        }

        // 2. "... on X" / "... in X" at the end: the app a request is for ("play believer on spot if eye").
        for (int i = heard.Length - 2; i > verbAt; i--)
            if (heard[i] is "on" or "in")
            {
                AddNameEdit(edits, tokens, heard, i + 1, vocabulary.Apps, untilEnd: true);
                break;
            }

        // 3. Tanglish: the Tamil verb at the end, and the app or contact before "la" / "ku" or before an English verb at the end.
        AddTanglishEdits(edits, tokens, heard, vocabulary);

        if (edits.Count == 0) return TranscriptRepairResult.Unchanged(transcript);
        var together = NonOverlapping(edits);

        bool originalUnderstood = understood(transcript);
        bool originalNamesKnown = NamesSomethingKnown(heard, vocabulary);
        // All edits together first, then each one alone; the first that passes the gate wins.
        foreach (var set in new[] { together }.Concat(edits.Count > 1 ? edits.Select(e => new List<Edit> { e }) : []))
        {
            var candidate = Apply(tokens, set);
            if (string.Equals(candidate, transcript, StringComparison.OrdinalIgnoreCase)) continue;
            if (!understood(candidate)) continue;
            bool accept = !originalUnderstood
                || (!set.Any(e => e.IsVerb) && !originalNamesKnown && NamesSomethingKnown(candidate.Split(' ').Select(t => TextNormalizer.Normalize(t)).ToArray(), vocabulary));
            if (accept) return new TranscriptRepairResult(candidate, true, string.Join("; ", set.Select(e => e.Why)));
        }
        return TranscriptRepairResult.Unchanged(transcript);
    }

    private static int FirstContentWord(string[] heard)
    {
        for (int i = 0; i < heard.Length && i < 3; i++)
            if (heard[i].Length > 0 && !LeadingFillers.Contains(heard[i])) return i;
        return -1;
    }

    private static string? BestVerb(string word)
    {
        if (word.Length < 3 || word.Contains(' ')) return null;
        string? best = null;
        double bestScore = VerbSimilarity;
        foreach (var v in Verbs)
        {
            var s = SoundMatcher.Compare(word, v);
            if (s >= bestScore && s > 0) { bestScore = s; best = v; }
        }
        return best;
    }

    /// <summary>
    /// The best known name for the words from <paramref name="start"/>: one to four words (up to a stop word unless
    /// <paramref name="untilEnd"/>, which only considers the whole rest). Nothing when the words already are a known name.
    /// </summary>
    private static void AddNameEdit(List<Edit> edits, string[] tokens, string[] heard, int start, IReadOnlyList<(string Written, string Heard)> names, bool untilEnd)
    {
        if (start >= heard.Length || names.Count == 0) return;
        int end = start;
        while (end < heard.Length && (end == start || !SpanStops.Contains(heard[end])) && end - start < 4) end++;
        if (untilEnd && end != heard.Length) return;

        Edit? best = null;
        double bestScore = NameSimilarity;
        for (int length = end - start; length >= 1; length--)
        {
            if (untilEnd && length != end - start) break;
            var span = string.Join(' ', heard.Skip(start).Take(length).Where(h => h.Length > 0));
            if (span.Length < 3) continue;
            var squashed = span.Replace(" ", "");
            if (names.Any(n => n.Heard.Replace(" ", "") == squashed)) return; // already a name the PC knows
            foreach (var (written, name) in names)
            {
                // A one-word span must not be snapped to a much longer name ("note" is not "Notepad++ Portable Edition").
                if (Math.Abs(name.Replace(" ", "").Length - squashed.Length) > Math.Max(3, squashed.Length / 2 + 1)) continue;
                var s = SoundMatcher.Compare(span, name);
                if (s > bestScore)
                {
                    bestScore = s;
                    best = new Edit(start, length, written, false, $"\"{string.Join(' ', tokens.Skip(start).Take(length))}\" → {written}");
                }
            }
        }
        if (best is not null) edits.Add(best);
    }

    private static void AddTanglishEdits(List<Edit> edits, string[] tokens, string[] heard, TranscriptVocabulary vocabulary)
    {
        int last = heard.Length - 1;
        // The Tamil verb at the end, only after an English verb ("notepad open pannoo") or a song word ("paatu bodu").
        if (last >= 2 && !TamilVerbs.Contains(heard[last]) && heard[last].Length >= 3)
        {
            var before = heard[last - 1];
            if (AppVerbs.Contains(before) || Verbs.Contains(before) || before is "song" or "paatu" or "pattu" or "music" or "message")
            {
                string? best = null;
                double bestScore = TamilVerbSimilarity;
                foreach (var v in TamilVerbs)
                {
                    var s = SoundMatcher.Compare(heard[last], v);
                    if (s >= bestScore) { bestScore = s; best = v; }
                }
                if (best is not null) edits.Add(new Edit(last, 1, best, true, $"\"{tokens[last]}\" → {best}"));
            }
        }
        // "spot if eye la believer podu": the app before "la"; "karthi ku call pannu": the contact before "ku".
        for (int i = 1; i <= Math.Min(4, last); i++)
        {
            if (heard[i] is "la" or "le") { AddNameEdit(edits, tokens, heard, 0, vocabulary.Apps, untilEnd: false); break; }
            if (heard[i] is "ku" or "kku") { AddNameEdit(edits, tokens, heard, 0, vocabulary.Contacts, untilEnd: false); break; }
        }
        // "no pad open pannu", "no pad open": the app before an English verb that ends the command or comes just before the Tamil verb.
        if ((last >= 1 && AppVerbs.Contains(heard[last])) || (last >= 2 && AppVerbs.Contains(heard[last - 1])))
            AddNameEdit(edits, tokens, heard, 0, vocabulary.Apps, untilEnd: false);
    }

    /// <summary>Keeps the first edit of any that overlap (verbs were added first, then names in the order found).</summary>
    private static List<Edit> NonOverlapping(List<Edit> edits)
    {
        var kept = new List<Edit>();
        foreach (var e in edits)
            if (!kept.Any(k => e.Start < k.Start + k.Length && k.Start < e.Start + e.Length)) kept.Add(e);
        return kept.OrderBy(e => e.Start).ToList();
    }

    private static string Apply(string[] tokens, List<Edit> edits)
    {
        var output = new List<string>();
        int i = 0;
        foreach (var e in edits.OrderBy(e => e.Start))
        {
            while (i < e.Start) output.Add(tokens[i++]);
            output.Add(e.Replacement);
            i = e.Start + e.Length;
        }
        while (i < tokens.Length) output.Add(tokens[i++]);
        return string.Join(' ', output);
    }

    /// <summary>True when some run of the words is exactly a known app or contact name.</summary>
    private static bool NamesSomethingKnown(string[] heard, TranscriptVocabulary vocabulary)
    {
        var squashedNames = vocabulary.Apps.Concat(vocabulary.Contacts).Select(n => n.Heard.Replace(" ", "")).ToHashSet(StringComparer.Ordinal);
        for (int start = 0; start < heard.Length; start++)
        {
            var run = "";
            for (int end = start; end < heard.Length && end - start < 4; end++)
            {
                run += heard[end].Replace(" ", "");
                if (run.Length > 0 && squashedNames.Contains(run)) return true;
            }
        }
        return false;
    }
}
