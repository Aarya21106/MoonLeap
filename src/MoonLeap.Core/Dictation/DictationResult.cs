using System.Text;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Dictation;

public enum DictationPieceKind { Text, NewLine, NewParagraph }

/// <summary>One part of what is typed: a run of text, or a line break the host presses as a key.</summary>
public readonly record struct DictationPiece(DictationPieceKind Kind, string Text = "");

/// <summary>A whole utterance that is a command to the text box instead of words: press Enter, or take back the last dictation.</summary>
public enum DictationAction { None, PressEnter, ScratchThat }

/// <summary>What to type for one dictated utterance, or the action it asked for.</summary>
public sealed record DictationResult(IReadOnlyList<DictationPiece> Pieces, DictationAction Action)
{
    /// <summary>Text as it will appear: NewLine is "\n" and NewParagraph is "\n\n".</summary>
    public string PlainText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var p in Pieces)
                sb.Append(p.Kind switch { DictationPieceKind.NewLine => "\n", DictationPieceKind.NewParagraph => "\n\n", _ => p.Text });
            return sb.ToString();
        }
    }

    /// <summary>Nothing to type and no action.</summary>
    public bool IsEmpty => Pieces.Count == 0 && Action == DictationAction.None;
}

/// <summary>Everything the formatter needs for one utterance; build it with <see cref="DictationFormatter.OptionsFor"/>.</summary>
/// <param name="FixCorrections">Changes of mind are fixed ("at 5, no, 6 pm" is "at 6 pm"); see <see cref="MoonLeap.Core.Nlu.SelfCorrection.ApplyToDictation"/>.</param>
/// <param name="ContinuesPrevious">True when this utterance follows one just dictated into the same box, so it is joined with a space and its first letter is left alone.</param>
public sealed record DictationOptions(
    DictationStyle Style, bool RemoveFillers, bool SpokenPunctuation,
    IReadOnlyList<DictationSnippet> Snippets, IReadOnlyList<DictationWord> Words,
    bool ContinuesPrevious, bool FixCorrections = true);
