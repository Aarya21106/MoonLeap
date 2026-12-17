using MoonLeap.Core.Dictation;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class DictationFormatterTests
{
    private static DictationOptions Opts(
        DictationStyle style = DictationStyle.Default, bool fillers = true, bool punctuation = true,
        DictationSnippet[]? snippets = null, DictationWord[]? words = null, bool continues = false) =>
        new(style, fillers, punctuation, snippets ?? [], words ?? [], continues);

    private static string Fmt(string said, DictationOptions? options = null) => DictationFormatter.Format(said, options ?? Opts()).PlainText;

    private static DictationSnippet Snippet(string trigger, string text) => new() { Trigger = trigger, Text = text };
    private static DictationWord Word(string heard, string write) => new() { Heard = heard, Write = write };

    // a) Actions

    [Theory]
    [InlineData("send it")]
    [InlineData("Send it.")]
    [InlineData("SEND")]
    [InlineData("enter")]
    [InlineData("Press enter.")]
    [InlineData("hit   enter")]
    [InlineData("Submit!")]
    public void PressEnterPhrases(string said)
    {
        var r = DictationFormatter.Format(said, Opts());
        Assert.Equal(DictationAction.PressEnter, r.Action);
        Assert.Empty(r.Pieces);
        Assert.False(r.IsEmpty);
    }

    [Theory]
    [InlineData("Scratch that.")]
    [InlineData("delete that")]
    [InlineData("Undo that!")]
    public void ScratchThatPhrases(string said)
    {
        var r = DictationFormatter.Format(said, Opts());
        Assert.Equal(DictationAction.ScratchThat, r.Action);
        Assert.Empty(r.Pieces);
    }

    [Theory]
    [InlineData("send it now", "Send it now")]
    [InlineData("Enter the room.", "Enter the room.")]
    [InlineData("Please delete that file.", "Please delete that file.")]
    public void ActionsOnlyMatchTheWholeUtterance(string said, string expected)
    {
        var r = DictationFormatter.Format(said, Opts());
        Assert.Equal(DictationAction.None, r.Action);
        Assert.Equal(expected, r.PlainText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" \t\r\n ")]
    public void EmptyInputGivesAnEmptyResult(string said) => Assert.True(DictationFormatter.Format(said, Opts()).IsEmpty);

    // Plain text

    [Fact]
    public void ModelPunctuationIsKept() =>
        Assert.Equal("Hello, how are you? I'll be there at 5.", Fmt("Hello, how are you? I'll be there at 5."));

    [Fact]
    public void LowercaseTranscriptGetsAFirstCapital()
    {
        var r = DictationFormatter.Format("hello how are you", Opts());
        Assert.Equal([new DictationPiece(DictationPieceKind.Text, "Hello how are you")], r.Pieces);
        Assert.False(r.IsEmpty);
    }

    // b) Snippets

    [Fact]
    public void WholeUtteranceSnippetIsTypedAsWrittenWithLineBreaks()
    {
        var r = DictationFormatter.Format("My address.", Opts(snippets: [Snippet("my address", "221B Baker Street\nLondon")]));
        Assert.Equal(
            [new(DictationPieceKind.Text, "221B Baker Street"), new(DictationPieceKind.NewLine), new(DictationPieceKind.Text, "London")],
            r.Pieces);
        Assert.Equal("221B Baker Street\nLondon", r.PlainText);
    }

    [Fact]
    public void WholeUtteranceSnippetIgnoresTheStyle() =>
        Assert.Equal("Best Regards, Aarya.", Fmt("Signature.", Opts(DictationStyle.Chill, snippets: [Snippet("signature", "Best Regards, Aarya.")])));

    [Fact]
    public void SnippetTriggerIsNormalised() =>
        Assert.Equal("Cheers", Fmt("sign off", Opts(snippets: [Snippet("Sign-Off!", "Cheers")])));

    [Fact]
    public void SingleWordTriggerIsNotReplacedInsideASentence() =>
        Assert.Equal("Here is my signature for you.", Fmt("Here is my signature for you.", Opts(snippets: [Snippet("signature", "Best, A")])));

    [Theory]
    [InlineData("Send it to my email, please.", "Send it to a@b.com, please.")]
    [InlineData("This is MY EMAIL.", "This is a@b.com.")]
    [InlineData("my email is down", "a@b.com is down")]
    public void MultiWordTriggerIsReplacedInsideASentenceKeepingPunctuation(string said, string expected) =>
        Assert.Equal(expected, Fmt(said, Opts(snippets: [Snippet("my email", "a@b.com")])));

    [Fact]
    public void LongestTriggerWins() =>
        Assert.Equal("Use full@b.com now", Fmt("Use my email address now",
            Opts(snippets: [Snippet("my email", "a@b.com"), Snippet("my email address", "full@b.com")])));

    [Fact]
    public void InlineSnippetIsNotLowercasedByChill() =>
        Assert.Equal("here is https://Example.com/X", Fmt("Here is my link.", Opts(DictationStyle.Chill, snippets: [Snippet("my link", "https://Example.com/X")])));

    [Fact]
    public void SnippetControlCharactersBecomeSpacesAndCrLfIsOneLineBreak()
    {
        var r = DictationFormatter.Format("my sig", Opts(snippets: [Snippet("my sig", "a\tb\r\nc")]));
        Assert.Equal([new(DictationPieceKind.Text, "a b"), new(DictationPieceKind.NewLine), new(DictationPieceKind.Text, "c")], r.Pieces);
    }

    // c) Dictionary

    [Theory]
    [InlineData("I love moon leap.", "I love MoonLeap.")]
    [InlineData("I love Moon Leap, really.", "I love MoonLeap, really.")]
    [InlineData("I love moon   leap", "I love MoonLeap")]
    public void MultiWordDictionaryEntry(string said, string expected) =>
        Assert.Equal(expected, Fmt(said, Opts(words: [Word("moon leap", "MoonLeap")])));

    [Fact]
    public void DictionaryLongestFirst() =>
        Assert.Equal("I asked ChatGPT and GPT.", Fmt("I asked chat gpt and gpt.", Opts(words: [Word("gpt", "GPT"), Word("chat gpt", "ChatGPT")])));

    [Fact]
    public void DictionaryMatchesWholeWordsOnly() =>
        Assert.Equal("Moonlight and Moon.", Fmt("Moonlight and moon.", Opts(words: [Word("moon", "Moon")])));

    [Fact]
    public void ChillKeepsDictionaryCasing() =>
        Assert.Equal("i love MoonLeap", Fmt("I love Moonleap.", Opts(DictationStyle.Chill, words: [Word("moonleap", "MoonLeap")])));

    [Fact]
    public void DictionaryWordAtTheStartIsNotCapitalised() =>
        Assert.Equal("iPhone is great", Fmt("iphone is great", Opts(words: [Word("iphone", "iPhone")])));

    [Fact]
    public void RegexCharactersInUserTextAreLiteral() =>
        Assert.Equal("I write C# daily", Fmt("I write c sharp daily", Opts(words: [Word("c sharp", "C#"), Word("(.*)", "X")])));

    // d) Fillers

    [Theory]
    [InlineData("Um, I think so.", "I think so.")]
    [InlineData("I think, uh, we should go.", "I think, we should go.")]
    [InlineData("That's fine. Um, so what now?", "That's fine. So what now?")]
    [InlineData("I think so, um.", "I think so.")]
    [InlineData("Hmm. Okay, erm, fine.", "Okay, fine.")]
    [InlineData("So umm we go", "So we go")]
    public void FillersAreRemoved(string said, string expected) => Assert.Equal(expected, Fmt(said));

    [Fact]
    public void AFillerAloneIsEmpty() => Assert.True(DictationFormatter.Format("Hmm.", Opts()).IsEmpty);

    [Theory]
    [InlineData("Take him to the ER.")]
    [InlineData("It is 5 mm wide.")]
    [InlineData("Bring an umbrella.")]
    [InlineData("I like, you know, pizza.")]
    public void FillerLookalikesStay(string said) => Assert.Equal(said, Fmt(said));

    [Fact]
    public void FillersStayWhenTurnedOff() => Assert.Equal("Um, hi", Fmt("Um, hi", Opts(fillers: false)));

    [Fact]
    public void ChillDoesNotCapitaliseAfterARemovedFiller() =>
        Assert.Equal("fine. so what now?", Fmt("Fine. Um, so what now?", Opts(DictationStyle.Chill)));

    // e) Spoken punctuation

    [Theory]
    [InlineData("Hello comma how are you question mark", "Hello, how are you?")]
    [InlineData("Hello comma, how are you?", "Hello, how are you?")]
    [InlineData("Hello, comma how are you?", "Hello, how are you?")]
    [InlineData("I'll be there at five period", "I'll be there at five.")]
    [InlineData("See you full stop.", "See you.")]
    [InlineData("Wow exclamation point", "Wow!")]
    [InlineData("Wow exclamation mark", "Wow!")]
    [InlineData("Note colon buy milk", "Note: buy milk")]
    [InlineData("First semicolon second", "First; second")]
    [InlineData("First semi colon second", "First; second")]
    [InlineData("Is it done question mark see you", "Is it done? See you")]
    public void SpokenPunctuationBecomesMarks(string said, string expected) => Assert.Equal(expected, Fmt(said));

    [Theory]
    [InlineData("The trial period ended.")]
    [InlineData("During that period we grew.")]
    public void PeriodInsideASentenceIsAWord(string said) => Assert.Equal(said, Fmt(said));

    [Fact]
    public void SpokenPunctuationStaysWhenTurnedOff() =>
        Assert.Equal("Hello comma world new line", Fmt("Hello comma world new line", Opts(punctuation: false)));

    [Fact]
    public void NewLineSplitsAndCapitalisesTheNextWord()
    {
        var r = DictationFormatter.Format("Hi Sam new line thanks for the update", Opts());
        Assert.Equal(
            [new(DictationPieceKind.Text, "Hi Sam"), new(DictationPieceKind.NewLine), new(DictationPieceKind.Text, "Thanks for the update")],
            r.Pieces);
    }

    [Fact]
    public void NewParagraphSwallowsTheModelsPunctuation()
    {
        var r = DictationFormatter.Format("First point. New paragraph. Second point.", Opts());
        Assert.Equal(
            [new(DictationPieceKind.Text, "First point."), new(DictationPieceKind.NewParagraph), new(DictationPieceKind.Text, "Second point.")],
            r.Pieces);
        Assert.Equal("First point.\n\nSecond point.", r.PlainText);
    }

    [Fact]
    public void NextLineAndNewlineAreLineBreaks() =>
        Assert.Equal("One\nTwo\nThree", Fmt("one next line two newline three"));

    [Fact]
    public void LineBreakAtTheStart()
    {
        var r = DictationFormatter.Format("New line thanks", Opts(continues: true));
        Assert.Equal([new(DictationPieceKind.NewLine), new(DictationPieceKind.Text, "Thanks")], r.Pieces);
    }

    [Fact]
    public void PeriodBeforeASpokenLineBreakIsPunctuation() =>
        Assert.Equal("Done.\nNext", Fmt("done period new line next"));

    // f) Style

    [Fact]
    public void ChillLowercasesAndDropsTheLastFullStop() =>
        Assert.Equal("hey, are you coming tonight? i'll be there at 5", Fmt("Hey, are you coming tonight? I'll be there at 5.", Opts(DictationStyle.Chill)));

    [Fact]
    public void ChillKeepsAnEllipsisAndExclamation()
    {
        Assert.Equal("wait...", Fmt("Wait...", Opts(DictationStyle.Chill)));
        Assert.Equal("great!", Fmt("Great!", Opts(DictationStyle.Chill)));
    }

    [Fact]
    public void ChillDropsTheFullStopBeforeALineBreak() =>
        Assert.Equal("hi sam\nthanks", Fmt("Hi Sam. New line. Thanks.", Opts(DictationStyle.Chill)));

    // g) Continuing

    [Theory]
    [InlineData("and then we left.", " and then we left.")]
    [InlineData("And then we left.", " And then we left.")]
    [InlineData("comma and then", ", and then")]
    [InlineData("? Really", "? Really")]
    public void ContinuingAddsAJoiningSpaceAndKeepsTheFirstLetter(string said, string expected) =>
        Assert.Equal(expected, Fmt(said, Opts(continues: true)));

    [Fact]
    public void ContinuingSnippetGetsTheJoiningSpace() =>
        Assert.Equal(" Cheers", Fmt("sign off", Opts(snippets: [Snippet("sign off", "Cheers")], continues: true)));

    // h) Safety

    [Fact]
    public void ControlCharactersBecomeSpaces()
    {
        var r = DictationFormatter.Format("Hello\tworld\r\nagain\a now", Opts());
        Assert.Equal("Hello world again now", r.PlainText);
        Assert.All(r.Pieces, p => Assert.Equal(DictationPieceKind.Text, p.Kind));
    }

    [Fact]
    public void PrivateUseCharactersInTheTranscriptAreDropped()
    {
        var r = DictationFormatter.Format("Hi" + (char)0xE001 + " there" + (char)0xE100, Opts());
        Assert.Equal([new(DictationPieceKind.Text, "Hi there")], r.Pieces);
    }

    [Fact]
    public void TextIsCappedAt5000Characters()
    {
        var said = string.Concat(Enumerable.Repeat("word ", 3000));
        var r = DictationFormatter.Format(said, Opts());
        Assert.Equal(DictationFormatter.MaxLength, r.PlainText.Length);
        Assert.StartsWith("Word word", r.PlainText);
    }

    [Fact]
    public void LongSnippetIsCapped()
    {
        var r = DictationFormatter.Format("big one", Opts(snippets: [Snippet("big one", new string('x', 6000))]));
        Assert.Equal(5000, r.PlainText.Length);
    }

    // Options and per-app styles

    [Theory]
    [InlineData("whatsapp", DictationStyle.Chill)]
    [InlineData("WhatsApp.exe", DictationStyle.Chill)]
    [InlineData("  WHATSAPP.EXE ", DictationStyle.Chill)]
    [InlineData("slack", DictationStyle.Chill)]
    [InlineData("chrome", DictationStyle.Default)]
    [InlineData("", DictationStyle.Default)]
    [InlineData(null, DictationStyle.Default)]
    public void StyleForTheAppInFront(string? app, DictationStyle expected)
    {
        var settings = new DictationSettings
        {
            AppStyles = [new() { App = "WhatsApp.exe", Style = DictationStyle.Chill }, new() { App = " Slack ", Style = DictationStyle.Chill }],
        };
        Assert.Equal(expected, DictationStyles.For(settings, app));
    }

    [Fact]
    public void AppStyleCanOverrideAChillDefault()
    {
        var settings = new DictationSettings { Style = DictationStyle.Chill, AppStyles = [new() { App = "outlook", Style = DictationStyle.Default }] };
        Assert.Equal(DictationStyle.Default, DictationStyles.For(settings, "OUTLOOK.exe"));
        Assert.Equal(DictationStyle.Chill, DictationStyles.For(settings, "notepad.exe"));
    }

    [Fact]
    public void OptionsForCopiesTheSettings()
    {
        var settings = new DictationSettings
        {
            RemoveFillers = false, SpokenPunctuation = false,
            AppStyles = [new() { App = "whatsapp", Style = DictationStyle.Chill }],
            Snippets = [Snippet("my email", "a@b.com")],
            Words = [Word("moon leap", "MoonLeap")],
        };
        var o = DictationFormatter.OptionsFor(settings, "WhatsApp.exe", continuesPrevious: true);
        Assert.Equal(DictationStyle.Chill, o.Style);
        Assert.False(o.RemoveFillers);
        Assert.False(o.SpokenPunctuation);
        Assert.True(o.ContinuesPrevious);
        Assert.Single(o.Snippets);
        Assert.Single(o.Words);
        Assert.Equal(DictationStyle.Default, DictationFormatter.OptionsFor(settings, "notepad", false).Style);
    }

    [Fact]
    public void OptionsForToleratesNullLists()
    {
        var settings = new DictationSettings { Snippets = null!, Words = null!, AppStyles = null! };
        var o = DictationFormatter.OptionsFor(settings, "x", false);
        Assert.Empty(o.Snippets);
        Assert.Equal("Hi", DictationFormatter.Format("hi", o).PlainText);
    }
}
