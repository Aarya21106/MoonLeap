using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>"no no no", "message Mom... no wait", "never mind": the user took the command back, so nothing is done (and no brain is asked).</summary>
public sealed record CancelIntent : Intent;

/// <summary>
/// Changes of mind said in one breath, the way people talk: "open chrome no no open notepad" is "open notepad", "open spotify, actually,
/// open youtube" is "open youtube", "play believer, sorry, play thunder" is "play thunder", "open chrome no no notepad" is "open notepad",
/// "open not chrome, edge" is "open edge", "message Mom... no wait" and "no no no" are nothing at all.
/// </summary>
/// <remarks>
/// Conservative on purpose: only the explicit markers count (no / no no / no wait / wait / sorry / actually / I mean / rather / scratch
/// that). The single words ("no", "sorry", "actually", "wait", "rather") are everyday words ("play Sorry", "open No Man's Sky", "wait for
/// it"), so they count only when set off by a comma or full stop, or when a whole new command follows them. Words that are sent or typed
/// (a message, a search, typing) are never edited in place: they change only when the same kind of command is said again after the marker
/// ("message Mom hi, sorry, message Dad hi"), so "message Mom sorry I'm late" and "tell him I mean it" keep every word.
/// </remarks>
public static partial class SelfCorrection
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // A marker with the punctuation around it. Longest forms first, so "no no" is one marker, not two.
    [GeneratedRegex(@"(?<pre>[\s,.;:!?…-]*)(?<![\w'’])(?<m>no(?:[\s,.!]+no)+|no[\s,.!]+wait|wait[\s,.!]+no|wait[\s,.!]+wait|scratch\s+that|i\s+mean|or\s+rather|no|sorry|actually|wait|rather)(?![\w'’])(?<post>[\s,.;:!?…-]*)", Opt)]
    private static partial Regex Marker();

    [GeneratedRegex(@"^(?:no(?:[\s,.!]+no)+|no[\s,.!]+wait|wait[\s,.!]+no|wait[\s,.!]+wait|scratch\s+that|i\s+mean|or\s+rather)$", Opt)]
    private static partial Regex Strong();

    // The whole utterance takes back what was being said.
    [GeneratedRegex(@"^(?:(?:no|nope|wait|sorry|oops)[\s,.!]*)*(?:never\s*mind|forget\s+(?:it|that|about\s+it)|cancel\s+(?:that|it)|scratch\s+that|ignore\s+(?:that|it))?(?:[\s,.!]*(?:no|nope))*[\s,.!]*$", Opt)]
    private static partial Regex WholeCancel();

    // A command said afresh after the marker ("..., actually, open youtube"). Free-text kinds are told apart below.
    private const string Verbs =
        @"open|launch|start|run|fire\s+up|bring\s+up|pull\s+up|close|quit|exit|shut|minimi[sz]e|maximi[sz]e|restore|hide|play|put\s+on|queue|pause|resume|stop|skip|next|previous|mute|unmute|volume|turn"
        + @"|message|msg|text|send|tell|call|video\s+call|search|google|look\s+up|type|dictate|write|go|switch|show|move|scroll|new\s+tab|zoom|refresh|reload|select|copy|paste|undo|redo|save|press|swipe|make|set|increase|decrease|lower|raise|force\s+(?:close|quit)|whats\s?app";

    [GeneratedRegex(@"^(?:" + Verbs + @")\b", Opt)] private static partial Regex StartsWithVerb();

    // The kinds whose words are sent, searched for or typed. Each is changed only by the same kind said again.
    [GeneratedRegex(@"^(?:message|msg|text|send|tell|whats\s?app|ask|let\s+\S+\s+know|write\s+(?:a|an)\s)", Opt)] private static partial Regex MessageKind();
    [GeneratedRegex(@"^(?:type|dictate|write)\b", Opt)] private static partial Regex TypeKind();
    [GeneratedRegex(@"^(?:search|google|look\s+up|find)\b", Opt)] private static partial Regex SearchKind();
    [GeneratedRegex(@"^(?:play|put\s+on|queue)\b", Opt)] private static partial Regex PlayKind();

    // The verb an app, window or music command starts with, kept when only the thing is corrected ("open chrome no no notepad").
    [GeneratedRegex(@"^(?<head>(?:open|launch|start|run|fire\s+up|bring\s+up|pull\s+up|close|quit|exit|shut(?:\s+down)?|switch\s+to|go\s+to|minimi[sz]e|maximi[sz]e|restore|hide|play|put\s+on|queue\s+up|queue)(?:\s+up)?)\s+(?<rest>\S.*)$", Opt)]
    private static partial Regex Head();

    // "open not chrome, edge", "open not chrome but edge"
    [GeneratedRegex(@"^(?<head>(?:open|launch|start|run|close|quit|exit|switch\s+to|go\s+to|minimi[sz]e|maximi[sz]e|play))\s+not\s+(?:the\s+)?(?<x>[^,]+?)\s*(?:,\s*(?:but\s+)?|\s+but\s+)(?:(?:the\s+)?(?<y>\S.*?))[\s.!]*$", Opt)]
    private static partial Regex NotXButY();

    // "open edge, not chrome": the "not ..." only says what was not meant.
    [GeneratedRegex(@"^(?<keep>(?:open|launch|start|run|close|quit|exit|switch\s+to|go\s+to|minimi[sz]e|maximi[sz]e)\s+[^,]+?)\s*,\s*not\s+(?:the\s+)?[^,\s]+(?:\s+[^,\s]+)?[\s.!]*$", Opt)]
    private static partial Regex YNotX();

    [GeneratedRegex(@"^(?:\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b", Opt)] private static partial Regex StartsWithNumber();
    [GeneratedRegex(@"(?<![\w:])(?:\d+(?::\d\d)?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)(?!\w)", Opt)] private static partial Regex Number();
    [GeneratedRegex(@"^(?<p>on|in|to|at|for|with|from|into)\s+\S", Opt)] private static partial Regex StartsWithPreposition();
    [GeneratedRegex(@"^[\s,.;:!?…-]+|[\s,.;:!?…-]+$")] private static partial Regex EdgePunctuation();
    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay|so|um+|uh+|please|just)[\s,]+)+", Opt)] private static partial Regex Lead();

    /// <summary>Whether the words only take back what was said ("no no no", "never mind", "message Mom... no wait").</summary>
    public static bool Cancels(string transcript) => Apply(transcript).Length == 0 && transcript.Any(char.IsLetter);

    /// <summary>
    /// The command the user ended up asking for. The transcript itself when there is no correction in it, and the empty string when the
    /// last thing said takes it all back ("open chrome, no wait", "no no no").
    /// </summary>
    public static string Apply(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length > 500) return transcript ?? "";
        var text = transcript.Trim();
        if (text.Any(char.IsLetter) && WholeCancel().IsMatch(text)) return "";
        if (NotXButY().Match(text) is { Success: true } nb) return $"{nb.Groups["head"].Value} {nb.Groups["y"].Value}";
        if (YNotX().Match(text) is { Success: true } yn) return yn.Groups["keep"].Value;

        var markers = Marker().Matches(text);
        if (markers.Count == 0) return transcript;

        // Left to right: each correction is applied to what was meant so far ("desktop 2, no, 3, no no, 4" is desktop 4).
        string meant = Tidy(text[..markers[0].Index]);
        bool changed = false;
        for (int i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            int end = i + 1 < markers.Count ? markers[i + 1].Index : text.Length;
            var after = Tidy(text[(m.Index + m.Length)..end]);
            var next = Correct(meant, m, after, last: i == markers.Count - 1);
            if (next is null)
            {
                // Not a correction: the marker is an ordinary word of the sentence.
                meant = Tidy(meant + text[m.Index..end]);
                continue;
            }
            meant = next;
            changed = true;
        }
        return changed ? meant : transcript;
    }

    /// <summary>What was meant after one marker, or null when the marker is just a word here.</summary>
    private static string? Correct(string before, Match marker, string after, bool last)
    {
        var word = marker.Groups["m"].Value;
        bool strong = Strong().IsMatch(word);
        bool commaBefore = marker.Groups["pre"].Value.Any(c => c is not ' ') || before.Length == 0;
        bool setOff = commaBefore || marker.Groups["post"].Value.Any(c => c is not ' ');
        var plain = PoliteWrappers.Strip(after);
        bool restart = StartsWithVerb().IsMatch(plain);
        var kind = Kind(before);

        if (after.Length == 0)
        {
            // "open chrome, no wait", "message Mom... no wait", "no no no": taken back. A lone "sorry" or "actually" at the end must follow a
            // pause ("play believer, sorry"), so the song "Sorry" is still played. Words to send or type may end in "no no" ("message Tarun
            // on WhatsApp no no no"): there only a pause or "wait" takes them back.
            if (kind is FreeText.Message or FreeText.Type && !commaBefore && !word.Contains("wait", StringComparison.OrdinalIgnoreCase)
                && !word.Contains("scratch", StringComparison.OrdinalIgnoreCase)) return null;
            return last && (strong || commaBefore) ? "" : null;
        }

        if (before.Length == 0)
            // "No, open notepad", "actually open notepad": a fresh command. Anything else ("No Man's Sky") is left alone.
            return restart ? after : null;

        if (restart)
        {
            if (!strong && !setOff && kind is not FreeText.None) return null; // "tell him I'm sorry play it cool" is one message
            // "close chrome, wait no, minimize it": "it" is the thing named before.
            if (kind is FreeText.None && Head().Match(plain) is { Success: true } again && PointsBack().IsMatch(again.Groups["rest"].Value)
                && Head().Match(before) is { Success: true } first && !PointsBack().IsMatch(first.Groups["rest"].Value))
                return $"{again.Groups["head"].Value} {Tidy(first.Groups["rest"].Value)}";
            if (kind is FreeText.None || SameKind(kind, plain)) return after;
            return null;
        }

        // Only the thing was corrected: "open chrome no no notepad", "go to desktop 2, no, 3", "play believer on spotify, no, on youtube".
        if (!strong && !commaBefore) return null;
        if (kind is FreeText.Message or FreeText.Type or FreeText.Search) return null; // those words are the user's own
        if (kind is FreeText.Play && !strong) return null;
        if (Head().Match(before) is not { Success: true } head) return null;
        if (StartsWithNumber().IsMatch(after) && Number().Matches(before) is { Count: > 0 } numbers && numbers[^1].Index >= head.Groups["rest"].Index)
            return Tidy(before[..numbers[^1].Index] + after);
        if (StartsWithPreposition().Match(after) is { Success: true } prep)
        {
            int at = before.LastIndexOf(" " + prep.Groups["p"].Value + " ", StringComparison.OrdinalIgnoreCase);
            if (at > head.Groups["rest"].Index - 1) return Tidy(before[..at] + " " + after);
        }
        return $"{head.Groups["head"].Value} {after}";
    }

    [GeneratedRegex(@"^(?:it|that|this|them|that\s+one|it\s+instead|that\s+instead)[\s.!]*$", Opt)] private static partial Regex PointsBack();

    private enum FreeText { None, Message, Type, Search, Play }

    private static FreeText Kind(string text)
    {
        var s = PoliteWrappers.Strip(Lead().Replace(text, ""));
        return MessageKind().IsMatch(s) ? FreeText.Message
            : TypeKind().IsMatch(s) ? FreeText.Type
            : SearchKind().IsMatch(s) ? FreeText.Search
            : PlayKind().IsMatch(s) ? FreeText.Play
            : FreeText.None;
    }

    private static bool SameKind(FreeText kind, string restart) => Kind(restart) == kind;

    private static string Tidy(string s) => EdgePunctuation().Replace(s.Trim(), "");

    // ---- dictation ----

    [GeneratedRegex(@"(?<pre>[,;…-]\s*|\.\s+)(?<m>no(?:[\s,]+no)+|i\s+mean|or\s+rather|no|sorry|actually|wait)(?<post>[,.;…-]?)\s+(?=\S)", Opt)]
    private static partial Regex DictationMarker();

    // Only as its own phrase: after a pause, or followed by one. "I want to scratch that itch" is left alone.
    [GeneratedRegex(@"(?<=^|[.!?,;]\s*)scratch\s+that\b[,.!;]?\s*|\bscratch\s+that(?:[,.!;]+\s*|\s*$)", Opt)]
    private static partial Regex ScratchThat();

    [GeneratedRegex(@"^(?:\d{1,2}(?::\d\d)?(?:\s*(?:am|pm|a\.m\.|p\.m\.|o'?clock))?|\d+(?:[.,]\d+)?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|noon|midnight)\b", Opt)]
    private static partial Regex NumberLike();

    [GeneratedRegex(@"\b(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|january|february|march|april|may|june|july|august|september|october|november|december|today|tomorrow|tonight|yesterday|morning|afternoon|evening|noon|midnight)\b", Opt)]
    private static partial Regex DayWord();

    private static readonly HashSet<string> FunctionWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "i", "me", "my", "you", "your", "he", "him", "his", "she", "her", "it", "its", "it's", "we", "us", "our", "they", "them", "their", "this", "that",
        "these", "those", "the", "a", "an", "and", "or", "but", "so", "to", "of", "in", "on", "at", "for", "with", "is", "are", "was", "were", "be", "not",
        "no", "yes", "do", "don't", "did", "can", "can't", "will", "would", "should", "could", "just", "really", "very", "well", "okay", "ok", "fine",
        "thanks", "please", "too", "also", "then", "there", "here", "what", "why", "how", "when", "where", "who", "i'm", "i'll", "i've", "i'd",
    };

    /// <summary>
    /// Changes of mind in dictated text, done only when they are clear: "let's meet at 5, no, 6 pm" is "let's meet at 6 pm", "the report is
    /// due Monday, I mean Tuesday" is "the report is due Tuesday", "Hi Sam. Scratch that. Hello Sam." is "Hello Sam.". The marker must follow
    /// a comma or full stop, and the words after it must replace words of the same kind (a time for a time, a day for a day); "I mean" and
    /// "or rather" may also replace one to three ordinary words at the very end. "No, I don't think so", "I'm sorry, I can't" and
    /// "I mean, it's fine" are left exactly as said.
    /// </summary>
    public static string ApplyToDictation(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 5000) return text ?? "";
        var s = ScratchThatInText(text);
        for (int guard = 0; guard < 4; guard++)
        {
            var next = OneDictationCorrection(s);
            if (next is null) break;
            s = next;
        }
        return s;
    }

    private static string ScratchThatInText(string text)
    {
        var m = ScratchThat().Match(text);
        while (m.Success)
        {
            var before = text[..m.Index].TrimEnd();
            int sentence = Math.Max(before.TrimEnd('.', '!', '?', ',', ';', ' ').LastIndexOfAny(['.', '!', '?']), -1);
            var kept = sentence >= 0 ? before[..(sentence + 1)] + " " : "";
            text = (kept + text[(m.Index + m.Length)..]).Trim();
            m = ScratchThat().Match(text);
        }
        return text;
    }

    private static string? OneDictationCorrection(string text)
    {
        foreach (Match m in DictationMarker().Matches(text))
        {
            var before = text[..m.Index].TrimEnd();
            var rest = text[(m.Index + m.Length)..];
            // The correction runs to the end of its sentence.
            int stop = rest.IndexOfAny(['.', '!', '?', ',', ';']);
            var after = (stop >= 0 ? rest[..stop] : rest).Trim();
            var tail = stop >= 0 ? rest[stop..] : "";
            if (after.Length == 0 || before.Length == 0) continue;
            var word = m.Groups["m"].Value.ToLowerInvariant();
            bool generic = word.StartsWith("i ", StringComparison.Ordinal) || word.StartsWith("or ", StringComparison.Ordinal) || word.Contains(' ') || word.Contains(',');
            if (Replace(before, after, generic, stop < 0 || tail.TrimStart().Length <= 1) is { } fixedText)
                return fixedText + tail;
        }
        return null;
    }

    private static string? Replace(string before, string after, bool generic, bool atEnd)
    {
        var afterWords = after.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // A time or a number for the last one said: "at 5, no, 6 pm".
        if (NumberLike().IsMatch(after))
        {
            var numbers = Number().Matches(before);
            if (numbers.Count > 0)
            {
                var n = numbers[^1];
                int sentenceStart = before.LastIndexOfAny(['.', '!', '?']);
                if (n.Index > sentenceStart) return before[..n.Index] + after;
            }
            return null;
        }
        // A day or month for the last one said: "due Monday, I mean Tuesday".
        if (DayWord().Match(after) is { Success: true, Index: 0 })
        {
            var days = DayWord().Matches(before);
            if (days.Count > 0 && days[^1].Index > before.LastIndexOfAny(['.', '!', '?']))
                return before[..days[^1].Index] + after;
            return null;
        }
        // "It's red, I mean blue": only "I mean" or "or rather", at the end, ordinary words for ordinary words.
        if (!generic || !atEnd || afterWords.Length is 0 or > 3 || afterWords.Any(w => FunctionWords.Contains(w.Trim('\'', '"')))) return null;
        var beforeWords = before.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (beforeWords.Length <= afterWords.Length) return null;
        var replaced = beforeWords[^afterWords.Length..];
        if (replaced.Any(w => FunctionWords.Contains(w.Trim('\'', '"', ',')) || w.EndsWith('.') || w.EndsWith('!') || w.EndsWith('?'))) return null;
        return string.Join(' ', beforeWords[..^afterWords.Length]) + " " + after;
    }
}

/// <summary>The words a command is read from: changes of mind applied (<see cref="SelfCorrection"/>), then polite wrappers off (<see cref="PoliteWrappers"/>).</summary>
public static class SpokenCommand
{
    /// <summary>The words to read, or null when they take themselves back ("no no no", "open chrome, no wait").</summary>
    public static string? Clean(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return transcript ?? "";
        var corrected = SelfCorrection.Apply(transcript);
        if (corrected.Length == 0) return null;
        return PoliteWrappers.Strip(corrected);
    }

    /// <summary>The words with only the changes of mind applied (no wrappers taken off), or null when they take themselves back.</summary>
    public static string? Corrected(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return transcript ?? "";
        var corrected = SelfCorrection.Apply(transcript);
        return corrected.Length == 0 ? null : corrected;
    }
}
