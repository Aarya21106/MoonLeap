namespace MoonLeap.Core.Nlu;

/// <summary>
/// Speaking in an open WhatsApp chat: words that are not a command are typed into the message box (never sent), and "send" then sends them.
/// This decides only what counts as plain speech; typing and the foreground check are the host's.
/// </summary>
public static class ChatDictation
{
    /// <summary>
    /// True when the utterance is something said, not a command: it has no command shape at all (<paramref name="result"/> is null), the
    /// first word is not a verb, or it starts like a command but names nothing MoonLeap can find and is long enough to be a sentence.
    /// A short "open chrmoe" that finds nothing is a failed command, not speech, so it is not typed into the chat.
    /// </summary>
    public static bool IsPlainSpeech(string transcript, Interpretation? result)
    {
        int words = TextNormalizer.Normalize(transcript).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words == 0) return false;
        if (IsSendCommand(transcript)) return false;
        return result is null
            || result.Kind == InterpretationKind.NotUnderstood
            || (result.Kind == InterpretationKind.NotFound && words >= MinWordsForSentence);
    }

    public const int MinWordsForSentence = 4;

    /// <summary>"send", "send it", "send message": sends the words that were just typed into the chat.</summary>
    public static bool IsSendCommand(string transcript) =>
        TextNormalizer.Normalize(transcript) is "send" or "send it" or "send that" or "send this" or "send message" or "send the message" or "send it now";
}
