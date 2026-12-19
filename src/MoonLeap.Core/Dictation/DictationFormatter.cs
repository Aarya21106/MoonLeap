using System.Text;
using System.Text.RegularExpressions;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Dictation;

/// <summary>
/// Turns what the speech model heard into what is typed. In order: whole-utterance actions ("send it", "scratch that"), snippets,
/// the custom dictionary, filler removal, spoken punctuation and line breaks, then the style. Snippet and dictionary text is kept
/// exactly as written: no later step (including the Chill style's lowercasing) changes it.
/// </summary>
/// <remarks>
/// "period" and "full stop" are read as a full stop only at the end of the utterance or of a sentence (followed by ".", "?", "!",
/// or a spoken new line), so "the trial period ended" is left alone. After a word that makes it a noun ("trial", "grace", "notice",
/// "the", "my", ...), "period" is always the word, so "my trial period." keeps it.
/// </remarks>
public static partial class DictationFormatter
{
    /// <summary>Most characters typed for one utterance.</summary>
    public const int MaxLength = 5000;

    private const int MaxInput = 20_000;
    private const int TimeoutMs = 100;
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Private-use characters stand in for structure while the text is being worked on; they are removed from the transcript first.
    private const char NewLineMark = '\uE001', ParagraphMark = '\uE002', CapMark = '\uE003';
    private const char FirstProtected = '\uE100', LastProtected = '\uF7FF';

    private static readonly DictationResult Empty = new([], DictationAction.None);
    private static readonly HashSet<string> PressEnterPhrases = ["send it", "send", "enter", "press enter", "hit enter", "submit"];
    private static readonly HashSet<string> ScratchPhrases = ["scratch that", "delete that", "undo that"];

    private sealed record CachedRegex(string Key, Regex? Rx);
    private static CachedRegex? _snippetRx, _wordRx;

    // Case-sensitive on purpose: the model writes fillers as "um"/"Um", so "ER" (the hospital) is left alone. "mm" after a number is millimetres.
    [GeneratedRegex(@"(?<!\w)(?:[Uu]m+|[Uu]h+|[Ee]r+m*|[Hh]m+|(?<!\d\s?)[Mm]m+)(?!\w)(?:,|(?<dot>[.?!]))?", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Fillers();

    [GeneratedRegex(@"[ ]*(?<!\w)(?:(?<np>new[\s-]+paragraph)|new[\s-]?line|next[\s-]+line)(?!\w)[,.;:]?[ ]*", Opt, TimeoutMs)]
    private static partial Regex SpokenBreaks();

    [GeneratedRegex(@"[\s,.;:!?]*(?<!\w)(?:(?<c>comma)|(?<q>question[\s-]+mark)|(?<x>exclamation[\s-]+(?:mark|point))|(?<s>semi[\s-]?colon)|(?<o>colon)|(?<p>(?:(?<!\b(?:trial|grace|time|waiting|notice|cooling|probation|free|school|class|lunch|holiday|billing|the|a|this|that|my|your|our|their|each|per|same|given|short|long|sample|rest|study|menstrual|reporting|test)\s+)period|full[\s-]+stop)(?=[,.;:!?]*\s*$|\s*[.!?]|[\s,.;:!?]*[\uE001\uE002])))(?!\w)[,.;:!?]*", Opt, TimeoutMs)]
    private static partial Regex SpokenMarks();

    [GeneratedRegex(@"[ ]{2,}", RegexOptions.None, TimeoutMs)] private static partial Regex DoubleSpaces();
    [GeneratedRegex(@" +(?=[,.;:!?])", RegexOptions.None, TimeoutMs)] private static partial Regex SpaceBeforeMark();
    [GeneratedRegex(@"[,;:](?=\s*[,;:.!?])", RegexOptions.None, TimeoutMs)] private static partial Regex CommaBeforeMark();
    [GeneratedRegex(@"[,;]+ *(?=[\uE001\uE002])", RegexOptions.None, TimeoutMs)] private static partial Regex CommaBeforeBreak();
    [GeneratedRegex(@" *([\uE001\uE002]) *", RegexOptions.None, TimeoutMs)] private static partial Regex SpacesAroundBreak();
    [GeneratedRegex(@"(?<!\.)\.(?= *(?:[\uE001\uE002]|$))", RegexOptions.None, TimeoutMs)] private static partial Regex ChillFullStop();

    public static DictationOptions OptionsFor(DictationSettings settings, string? appProcessName, bool continuesPrevious)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new DictationOptions(
            DictationStyles.For(settings, appProcessName), settings.RemoveFillers, settings.SpokenPunctuation,
            settings.Snippets?.ToArray() ?? [], settings.Words?.ToArray() ?? [], continuesPrevious, settings.FixCorrections);
    }

    public static DictationResult Format(string transcript, DictationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var text = CleanTranscript(transcript);
        if (text.Length == 0) return Empty;
        bool upper = options.Style == DictationStyle.Default;

        // a) and b): the whole utterance is an action or a snippet.
        var key = Normalize(text);
        if (key.Length > 0)
        {
            if (PressEnterPhrases.Contains(key)) return new DictationResult([], DictationAction.PressEnter);
            if (ScratchPhrases.Contains(key)) return new DictationResult([], DictationAction.ScratchThat);
            foreach (var s in options.Snippets ?? [])
                if (s is { Text: not null } && Normalize(s.Trigger ?? "") == key)
                    return Finish(Expand(s.Text), options);
        }

        // Changes of mind ("at 5, no, 6 pm", "Hi Sam. Scratch that. Hello Sam."), before snippets and the dictionary, so their text is never touched.
        if (options.FixCorrections)
        {
            text = MoonLeap.Core.Nlu.SelfCorrection.ApplyToDictation(text);
            if (text.Length == 0) return Empty;
        }

        var kept = new List<string>();

        // b) Snippets of two or more words inside the utterance.
        var snippets = (options.Snippets ?? [])
            .Where(s => s is { Text: not null } && Normalize(s.Trigger ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            .OrderByDescending(s => Normalize(s.Trigger).Length).ToList();
        text = ReplacePhrases(text, snippets.Select(s => PhrasePattern(s.Trigger, splitOnPunctuation: true)).ToList(), ref _snippetRx,
            i => snippets[i].Text, kept);

        // c) The custom dictionary.
        var words = (options.Words ?? [])
            .Where(w => w is { Write: not null } && !string.IsNullOrWhiteSpace(w.Heard))
            .OrderByDescending(w => w.Heard.Trim().Length).ToList();
        text = ReplacePhrases(text, words.Select(w => PhrasePattern(w.Heard, splitOnPunctuation: false)).ToList(), ref _wordRx,
            i => words[i].Write, kept);

        // d) Fillers.
        if (options.RemoveFillers)
        {
            var before = text;
            text = SafeReplace(Fillers(), text, m =>
            {
                int prev = m.Index - 1;
                while (prev >= 0 && before[prev] == ' ') prev--;
                if (prev < 0) return ""; // the first word: the style decides its capital
                bool sentenceStart = before[prev] is '.' or '?' or '!' or NewLineMark or ParagraphMark;
                if (sentenceStart) return upper ? CapMark.ToString() : "";
                return m.Groups["dot"].Value; // "so, um." keeps its full stop
            });
            text = Cleanup(ApplyCaps(text, upper));
        }

        // e) Spoken punctuation and line breaks.
        if (options.SpokenPunctuation)
        {
            text = SafeReplace(SpokenBreaks(), text, m => (m.Groups["np"].Success ? ParagraphMark : NewLineMark) + (upper ? CapMark.ToString() : ""));
            text = SafeReplace(SpokenMarks(), text, m =>
            {
                char mark = m.Groups["c"].Success ? ',' : m.Groups["q"].Success ? '?' : m.Groups["x"].Success ? '!'
                    : m.Groups["s"].Success ? ';' : m.Groups["o"].Success ? ':' : '.';
                return mark is '.' or '?' or '!' && upper ? mark + CapMark.ToString() : mark.ToString();
            });
            text = ApplyCaps(text, upper);
        }
        text = Cleanup(text);

        // f) Style.
        if (options.Style == DictationStyle.Chill)
        {
            text = text.ToLowerInvariant();
            text = SafeReplace(ChillFullStop(), text, _ => "");
        }
        else if (!options.ContinuesPrevious)
        {
            text = CapitaliseFirst(text);
        }

        return Finish(Split(text, kept), options);
    }

    /// <summary>Lowercase letters and digits separated by single spaces; apostrophes are dropped ("What's" is "whats").</summary>
    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (ch is not ('\'' or '\u2019')) space = true;
        }
        return sb.ToString();
    }

    private static string CleanTranscript(string? transcript)
    {
        var s = transcript ?? "";
        if (s.Length > MaxInput) s = s[..MaxInput];
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is >= '\uE000' and <= '\uF8FF') continue;
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
            }
            else sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    /// <summary>A regex for a phrase the user wrote: words matched case-insensitively, with any spacing (or a comma) between them.</summary>
    private static string? PhrasePattern(string phrase, bool splitOnPunctuation)
    {
        var tokens = (splitOnPunctuation ? Regex.Split(phrase, @"[^\p{L}\p{N}'\u2019]+", RegexOptions.None, TimeSpan.FromMilliseconds(TimeoutMs)) : phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(t => splitOnPunctuation ? t.Trim('\'', '\u2019') : t)
            .Where(t => t.Length > 0)
            .Select(t => Regex.Escape(t).Replace("'", "['\u2019]").Replace("\u2019", "['\u2019]"))
            .ToList();
        return tokens.Count == 0 ? null : string.Join(@"(?:[,;:]?\s+|-)", tokens);
    }

    /// <summary>Replaces every phrase (earlier entries win where two could match at the same place) with a protected placeholder.</summary>
    private static string ReplacePhrases(string text, List<string?> patterns, ref CachedRegex? cache, Func<int, string> replacement, List<string> kept)
    {
        if (patterns.Count == 0) return text;
        var rx = Combined(patterns, ref cache);
        if (rx is null) return text;
        return SafeReplace(rx, text, m =>
        {
            for (int g = 1; g < m.Groups.Count; g++)
                if (m.Groups[g].Success) return Protect(replacement(Index(g)), kept) ?? m.Value;
            return m.Value;
        });

        // Group numbers skip entries without a pattern.
        int Index(int group)
        {
            int seen = 0;
            for (int i = 0; i < patterns.Count; i++)
                if (patterns[i] is not null && ++seen == group) return i;
            return 0;
        }
    }

    private static Regex? Combined(List<string?> patterns, ref CachedRegex? cache)
    {
        var parts = patterns.Where(p => p is not null).Select(p => "(" + p + ")").ToList();
        var key = string.Join("|", parts);
        if (cache is { } c && c.Key == key) return c.Rx;
        Regex? rx = parts.Count == 0 ? null : new Regex(@"(?<!\w)(?:" + key + @")(?!\w)", Opt, TimeSpan.FromMilliseconds(TimeoutMs));
        cache = new CachedRegex(key, rx);
        return rx;
    }

    private static string? Protect(string value, List<string> kept)
    {
        if (kept.Count > LastProtected - FirstProtected) return null;
        kept.Add(value);
        return ((char)(FirstProtected + kept.Count - 1)).ToString();
    }

    private static string SafeReplace(Regex rx, string text, MatchEvaluator evaluator)
    {
        try { return rx.Replace(text, evaluator); }
        catch (RegexMatchTimeoutException) { return text; }
    }

    private static string Cleanup(string text)
    {
        text = SafeReplace(DoubleSpaces(), text, _ => " ");
        text = SafeReplace(SpaceBeforeMark(), text, _ => "");
        text = SafeReplace(CommaBeforeMark(), text, _ => "");
        text = SafeReplace(CommaBeforeBreak(), text, _ => "");
        text = SafeReplace(SpacesAroundBreak(), text, m => m.Groups[1].Value);
        return text.Trim();
    }

    /// <summary>Removes capital markers; with <paramref name="upper"/>, the next letter after each one becomes a capital.</summary>
    private static string ApplyCaps(string text, bool upper)
    {
        if (text.IndexOf(CapMark) < 0) return text;
        var sb = new StringBuilder(text.Length);
        bool pending = false;
        foreach (var ch in text)
        {
            if (ch == CapMark) { pending = upper; continue; }
            if (pending && !(ch == ' ' || IsOpeningQuote(ch)))
            {
                pending = false;
                if (char.IsLetter(ch)) { sb.Append(char.ToUpperInvariant(ch)); continue; }
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string CapitaliseFirst(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == ' ' || IsOpeningQuote(ch)) continue;
            if (char.IsLetter(ch) && char.IsLower(ch)) return string.Concat(text.AsSpan(0, i), char.ToUpperInvariant(ch).ToString(), text.AsSpan(i + 1));
            return text;
        }
        return text;
    }

    private static bool IsOpeningQuote(char ch) => ch is '"' or '\'' or '(' or '\u201C' or '\u2018' or '\u00BF' or '\u00A1';

    /// <summary>Breaks the worked text into pieces at the line-break markers and puts the protected snippet and dictionary text back.</summary>
    private static List<DictationPiece> Split(string text, List<string> kept)
    {
        var pieces = new List<DictationPiece>();
        var sb = new StringBuilder();
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not (NewLineMark or ParagraphMark)) continue;
            foreach (var ch in text.AsSpan(start, i - start).Trim(' '))
            {
                if (ch is >= FirstProtected and <= LastProtected && ch - FirstProtected < kept.Count) AppendUserText(kept[ch - FirstProtected], sb, pieces);
                else sb.Append(ch);
            }
            if (i < text.Length)
            {
                Flush(sb, pieces);
                pieces.Add(new DictationPiece(text[i] == ParagraphMark ? DictationPieceKind.NewParagraph : DictationPieceKind.NewLine));
            }
            start = i + 1;
        }
        Flush(sb, pieces);
        return pieces;
    }

    /// <summary>Snippet text as written: its line breaks become NewLine pieces.</summary>
    private static List<DictationPiece> Expand(string value)
    {
        var pieces = new List<DictationPiece>();
        var sb = new StringBuilder();
        AppendUserText(value, sb, pieces);
        Flush(sb, pieces);
        return pieces;
    }

    private static void AppendUserText(string value, StringBuilder sb, List<DictationPiece> pieces)
    {
        var lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int l = 0; l < lines.Length; l++)
        {
            if (l > 0)
            {
                Flush(sb, pieces);
                pieces.Add(new DictationPiece(DictationPieceKind.NewLine));
            }
            sb.Append(lines[l]);
        }
    }

    private static void Flush(StringBuilder sb, List<DictationPiece> pieces)
    {
        if (sb.Length == 0) return;
        var chars = new char[sb.Length];
        for (int i = 0; i < sb.Length; i++)
            chars[i] = char.IsControl(sb[i]) || sb[i] is '\u2028' or '\u2029' ? ' ' : sb[i];
        pieces.Add(new DictationPiece(DictationPieceKind.Text, new string(chars)));
        sb.Clear();
    }

    /// <summary>g) and h): the joining space for a continued utterance, and the length cap.</summary>
    private static DictationResult Finish(List<DictationPiece> pieces, DictationOptions options)
    {
        if (options.ContinuesPrevious && pieces is [{ Kind: DictationPieceKind.Text } first, ..]
            && first.Text.Length > 0 && first.Text[0] is not (',' or '.' or '?' or '!' or ':' or ';' or ' '))
            pieces[0] = first with { Text = " " + first.Text };

        int left = MaxLength;
        var capped = new List<DictationPiece>(pieces.Count);
        foreach (var p in pieces)
        {
            int cost = p.Kind switch { DictationPieceKind.NewLine => 1, DictationPieceKind.NewParagraph => 2, _ => p.Text.Length };
            if (cost <= left) { capped.Add(p); left -= cost; continue; }
            if (p.Kind == DictationPieceKind.Text && left > 0)
            {
                int cut = left;
                if (char.IsHighSurrogate(p.Text[cut - 1])) cut--;
                if (cut > 0) capped.Add(p with { Text = p.Text[..cut] });
            }
            break;
        }
        return capped.Count == 0 ? Empty : new DictationResult(capped, DictationAction.None);
    }
}
