using System.Globalization;
using System.Text;

namespace MoonLeap.Core.Speech;

/// <summary>
/// Turns the wake phrase ("hey moon") into the keyword lines the sherpa-onnx keyword spotter reads, and cleans the wake phrase off the
/// front of a transcript. The spotter's model works in SentencePiece pieces ("▁HE Y ▁MO ON"); <see cref="Encode"/> reproduces
/// SentencePiece's segmentation from the model's own bpe.model, so any phrase can be used, not only ones spelled out by hand.
/// </summary>
public static class WakeKeywords
{
    public const char WordStart = '▁'; // "▁", SentencePiece's word-start mark

    /// <summary>The phrase and the ways people actually say it: "hi moon" for "hey moon", and the full name "hey moon leap".</summary>
    public static IReadOnlyList<string> Variants(string phrase)
    {
        var words = Words(phrase);
        if (words.Count == 0) return [];
        var list = new List<string> { string.Join(' ', words) };
        if (words[0] is "hey" or "hi" && words.Count > 1)
        {
            var rest = string.Join(' ', words.Skip(1));
            list.Add((words[0] == "hey" ? "hi " : "hey ") + rest);
        }
        if (words[^1] == "moon") foreach (var v in list.ToList()) list.Add(v + " leap");
        return list.Distinct().ToList();
    }

    /// <summary>
    /// SentencePiece unigram segmentation (what icefall trains, despite the file name bpe.model): of all ways to cut the text into known
    /// pieces, with "▁" before each word, the one whose pieces' log-probabilities add up highest. Null when some letter has no piece.
    /// </summary>
    public static IReadOnlyList<string>? Encode(string text, IReadOnlyDictionary<string, float> pieces)
    {
        var words = Words(text);
        if (words.Count == 0) return null;
        var s = string.Concat(words.Select(w => WordStart + w.ToUpperInvariant()));
        int longest = pieces.Keys.Max(k => k.Length);
        var best = new double[s.Length + 1];
        var from = new int[s.Length + 1];
        Array.Fill(best, double.NegativeInfinity);
        best[0] = 0;
        for (int end = 1; end <= s.Length; end++)
            for (int start = Math.Max(0, end - longest); start < end; start++)
            {
                if (double.IsNegativeInfinity(best[start])) continue;
                if (!pieces.TryGetValue(s[start..end], out var score)) continue;
                if (best[start] + score > best[end]) { best[end] = best[start] + score; from[end] = start; }
            }
        if (double.IsNegativeInfinity(best[s.Length])) return null;
        var result = new List<string>();
        for (int end = s.Length; end > 0; end = from[end]) result.Add(s[from[end]..end]);
        result.Reverse();
        return result;
    }

    /// <summary>
    /// The normal pieces of a SentencePiece model file and their log-probabilities. The file is a protobuf ModelProto: field 1 repeats
    /// SentencePiece { 1: piece, 2: score, 3: type }; only type NORMAL (1, the default) pieces are used to spell text.
    /// </summary>
    public static Dictionary<string, float> ReadSentencePieceModel(ReadOnlySpan<byte> model)
    {
        var pieces = new Dictionary<string, float>(StringComparer.Ordinal);
        int pos = 0;
        while (pos < model.Length)
        {
            var key = ReadVarint(model, ref pos);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            if (field == 1 && wire == 2)
            {
                int length = (int)ReadVarint(model, ref pos);
                var entry = model.Slice(pos, length);
                pos += length;
                string? piece = null; float score = 0; long type = 1;
                int p = 0;
                while (p < entry.Length)
                {
                    var k = ReadVarint(entry, ref p);
                    int f = (int)(k >> 3), w = (int)(k & 7);
                    if (f == 1 && w == 2) { int n = (int)ReadVarint(entry, ref p); piece = Encoding.UTF8.GetString(entry.Slice(p, n)); p += n; }
                    else if (f == 2 && w == 5) { score = BitConverter.ToSingle(entry.Slice(p, 4)); p += 4; }
                    else if (f == 3 && w == 0) type = (long)ReadVarint(entry, ref p);
                    else Skip(entry, ref p, w);
                }
                if (piece is not null && type == 1) pieces.TryAdd(piece, score);
            }
            else Skip(model, ref pos, wire);
        }
        return pieces;
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int pos)
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (pos >= data.Length) throw new InvalidDataException("Truncated SentencePiece model.");
            byte b = data[pos++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return value;
        }
        throw new InvalidDataException("Bad SentencePiece model.");
    }

    private static void Skip(ReadOnlySpan<byte> data, ref int pos, int wire)
    {
        switch (wire)
        {
            case 0: ReadVarint(data, ref pos); break;
            case 1: pos += 8; break;
            case 2: { int length = (int)ReadVarint(data, ref pos); pos += length; break; }
            case 5: pos += 4; break;
            default: throw new InvalidDataException("Bad SentencePiece model.");
        }
        if (pos > data.Length) throw new InvalidDataException("Truncated SentencePiece model.");
    }

    /// <summary>Reads a sherpa-onnx tokens.txt ("piece id" per line).</summary>
    public static HashSet<string> ReadTokens(IEnumerable<string> lines)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var cut = line.TrimEnd().LastIndexOf(' ');
            if (cut > 0 && int.TryParse(line.AsSpan(cut + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) tokens.Add(line[..cut]);
        }
        return tokens;
    }

    /// <summary>
    /// The spotter's keywords, one per line: "▁HE Y ▁MO ON :1.5 #0.25 @hey moon". Every variant reports itself under the main phrase, so the
    /// caller hears one name. Empty when nothing could be encoded (a phrase in letters the model does not have).
    /// </summary>
    /// <param name="tokens">The model's tokens: a line with any other piece would make sherpa-onnx end the whole process.</param>
    public static string BuildKeywords(string phrase, IReadOnlyDictionary<string, float> pieces, IReadOnlySet<string> tokens, double sensitivity)
    {
        var main = string.Join(' ', Words(phrase));
        var threshold = Threshold(sensitivity).ToString("0.###", CultureInfo.InvariantCulture);
        var boost = BoostScore(sensitivity).ToString("0.###", CultureInfo.InvariantCulture);
        var lines = new StringBuilder();
        foreach (var variant in Variants(phrase))
        {
            if (Encode(variant, pieces) is not { } spelled || !spelled.All(tokens.Contains)) continue;
            if (lines.Length > 0) lines.Append('\n');
            lines.Append(string.Join(' ', spelled)).Append(" :").Append(boost).Append(" #").Append(threshold).Append(" @").Append(main.Replace(' ', '_'));
        }
        // Decoys: near-misses that real speech often contains ("hey Mona"). Given their own keyword, the spotter's best path for them ends
        // on the decoy instead of creeping over the wake threshold; the caller drops detections named <see cref="DecoyTag"/>.
        var decoyBoost = (BoostScore(sensitivity) + DecoyExtraBoost).ToString("0.###", CultureInfo.InvariantCulture);
        foreach (var decoy in Decoys(phrase))
        {
            if (Encode(decoy, pieces) is not { } spelled || !spelled.All(tokens.Contains)) continue;
            if (lines.Length > 0) lines.Append('\n');
            lines.Append(string.Join(' ', spelled)).Append(" :").Append(decoyBoost).Append(" #").Append(threshold).Append(" @").Append(DecoyTag);
        }
        return lines.ToString();
    }

    /// <summary>The keyword name decoys report under; a detection with this name is not the wake phrase.</summary>
    public const string DecoyTag = "not_wake";

    /// <summary>Decoys are favoured a little more than the wake phrase, so a near-miss settles on the decoy.</summary>
    public static double DecoyExtraBoost { get; set; } = 1.5;

    /// <summary>Whether a detection is a decoy (see <see cref="BuildKeywords"/>).</summary>
    public static bool IsDecoy(string keyword) => keyword.Replace(' ', '_') == DecoyTag;

    /// <summary>Phrases that sound like "hey moon" but are not: only for the default phrase family.</summary>
    public static IReadOnlyList<string> Decoys(string phrase)
    {
        var words = Words(phrase);
        if (words.Count == 0 || words[^1] != "moon") return [];
        return ["hey mona", "hi mona", "hey monday", "hey money", "hey mom", "hey noon"];
    }

    /// <summary>
    /// The setting runs 0.1 (wakes easily) to 0.9 (strict). The spotter's trigger threshold is the probability the keyword path must reach.
    /// The default 0.5 gives 0.20, a little below sherpa-onnx's 0.25: on the SAPI test set 0.25 missed "Hi Moon" while 0.20 woke on every
    /// positive and on no more negatives (only "Hey Mona", which every setting accepts).
    /// </summary>
    public static double Threshold(double sensitivity) => 0.4 * Math.Clamp(sensitivity, 0.1, 0.9);

    /// <summary>How much the keyword's own tokens are favoured while decoding; a little more when the user wants it to wake easily.</summary>
    public static double BoostScore(double sensitivity) => 2.0 - Math.Clamp(sensitivity, 0.1, 0.9);

    /// <summary>
    /// The command audio starts a little before the moment of detection (so "open" said in the same breath is whole), which means the
    /// transcript often still begins with the wake phrase or its tail: "hey moon open notepad", "moon open notepad", "leap, open notepad".
    /// This removes that, and leaves anything else untouched.
    /// </summary>
    public static string StripWakePhrase(string transcript, string phrase)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return "";
        var tokens = transcript.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var words = Words(phrase);
        if (words.Count == 0) return transcript.Trim();
        var core = words[^1];
        var lead = words.Take(words.Count - 1).ToHashSet();
        lead.UnionWith(["hey", "hi", "hay", "a", "ok", "okay"]);
        // The wake word itself, as the recogniser may hear its tail: "moon", "moonleap", "leap", or one letter off ("boon", "noon").
        bool IsCore(string t) => t == core || t == core + "s" || t == core + "'s" || t == core + "leap" || t is "moonlip" or "moonlit" or "moonleaf" or "moonlap" or "haymoon" or "heymoon" or "himoon" || (core == "moon" && t == "leap")
            || (core.Length >= 4 && Math.Abs(t.Length - core.Length) <= 1 && Distance(t, core) <= 1);
        int drop = 0;
        bool sawCore = false;
        while (drop < tokens.Count && drop < 4)
        {
            var t = Plain(tokens[drop]);
            if (IsCore(t)) sawCore = true;
            else if (!lead.Contains(t)) break;
            drop++;
        }
        // "a" and "hi" alone are real words: only strip them when the wake word itself was among what was dropped.
        if (!sawCore) drop = 0;
        var rest = tokens.Skip(drop).ToList();
        if (rest.Count == 0) return "";
        rest[0] = rest[0].TrimStart(',', '.', '!', '?', ';', ':', '-');
        var text = string.Join(' ', rest).Trim();
        return text.Length > 0 && drop > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>Levenshtein distance, for short words.</summary>
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }

    private static string Plain(string token) => token.Trim(',', '.', '!', '?', ';', ':', '-', '"').ToLowerInvariant();

    private static List<string> Words(string text) =>
        text.ToLowerInvariant().Split([' ', '\t', '\n', '\r', ',', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries).ToList();
}
