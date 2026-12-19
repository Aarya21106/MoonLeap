using MoonLeap.Core.Models;
using MoonLeap.Core.Speech;
using MoonLeap.Speech;

namespace MoonLeap.Core.Tests;

public sealed class WordErrorRateTests
{
    [Fact]
    public void CapitalsAndPunctuationAreNotErrors() => Assert.Equal(0, WordErrorRate.Of("what's on my screen", "What's on my screen?"));

    [Theory]
    [InlineData("open notepad", "open no pad", 2, 2)]   // one substitution, one insertion
    [InlineData("open notepad", "notepad", 1, 2)]       // one deletion
    [InlineData("play believer on spotify", "play believer on spotify", 0, 4)]
    public void CountsWordEdits(string reference, string heard, int errors, int words) =>
        Assert.Equal((errors, words), WordErrorRate.Score(reference, heard));

    [Fact]
    public void AnyWordAgainstAnEmptyReferenceIsAFullError() => Assert.Equal(1, WordErrorRate.Of("", "hello"));
}

public sealed class TranscriptRepairTests
{
    private static readonly TranscriptVocabulary Vocab = new(
        ["Notepad", "Spotify", "Google Chrome", "Chrome", "WhatsApp", "Calculator", "Visual Studio Code", "File Explorer"],
        ["Amma", "Karthik", "Tarun"]);

    [Theory]
    [InlineData("open no pad", "open Notepad")]
    [InlineData("Open spot if eye", "Open Spotify")]
    [InlineData("open spotty fi", "open Spotify")]
    [InlineData("play believer on spot if eye", "play believer on Spotify")]
    [InlineData("close calcu later", "close Calculator")]
    public void SnapsMisheardAppNamesAfterTheVerb(string heard, string expected) => Assert.Equal(expected, TranscriptRepair.Repair(heard, Vocab).Text);

    [Theory]
    [InlineData("open notepad")]
    [InlineData("play believer on spotify")]
    [InlineData("what's on my screen")]
    [InlineData("scroll down")]
    [InlineData("I will be late")]
    [InlineData("open the documents folder")]
    [InlineData("search for weather in chennai")]
    public void LeavesGoodOrUnrelatedTranscriptsAlone(string heard)
    {
        var result = TranscriptRepair.Repair(heard, Vocab);
        Assert.False(result.Changed, result.Reason);
        Assert.Equal(heard, result.Text);
    }

    [Fact]
    public void SongNamesAreNeverSnappedToApps() =>
        Assert.Equal("play crow on spotify", TranscriptRepair.Repair("play crow on spotify", Vocab).Text);

    [Fact]
    public void TheGateRejectsASnapThatDoesNotMakeACommand() =>
        Assert.False(TranscriptRepair.Repair("open no pad", Vocab, understood: _ => false).Changed);

    [Fact]
    public void AVerbIsNotChangedInASentenceThatAlreadyParses() =>
        Assert.False(TranscriptRepair.Repair("lunch notepad", Vocab, understood: s => true).Changed);

    [Fact]
    public void AVerbIsFixedWhenThatMakesTheCommand()
    {
        var result = TranscriptRepair.Repair("lunch notepad", Vocab, understood: s => s.StartsWith("launch", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("launch notepad", result.Text);
        Assert.True(result.Changed);
    }

    [Fact]
    public void EmptyVocabularyChangesNoNames() => Assert.False(TranscriptRepair.Repair("open no pad", TranscriptVocabulary.Empty).Changed);

    [Fact]
    public void ReportsWhatChanged() => Assert.Contains("Notepad", TranscriptRepair.Repair("open no pad", Vocab).Reason);
}

public sealed class WhisperModelTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "moonleap-whisper-" + Guid.NewGuid().ToString("N"));

    public WhisperModelTests() => Directory.CreateDirectory(_temp);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public void AWhisperFolderIsACompleteModelOfKindWhisper()
    {
        foreach (var f in new[] { "turbo-encoder.int8.onnx", "turbo-decoder.int8.onnx", "turbo-tokens.txt" }) File.WriteAllText(Path.Combine(_temp, f), "x");
        Assert.True(ModelLocations.IsComplete(_temp));
        Assert.Equal(SpeechModelKind.Whisper, ModelLocations.KindOf(_temp));
        Assert.Equal("turbo", ModelLocations.WhisperPrefix(_temp));
    }

    [Fact]
    public void AWhisperFolderWithoutTokensIsNotComplete()
    {
        foreach (var f in new[] { "turbo-encoder.int8.onnx", "turbo-decoder.int8.onnx" }) File.WriteAllText(Path.Combine(_temp, f), "x");
        Assert.False(ModelLocations.IsComplete(_temp));
        Assert.Null(ModelLocations.KindOf(_temp));
    }

    [Fact]
    public void TheCatalogMarksWhisperModels()
    {
        var whisper = Assert.Single(ModelCatalog.All, m => m.Kind == SpeechModelKind.Whisper);
        Assert.StartsWith("whisper", whisper.Id);
        Assert.Equal(SpeechModelKind.Transducer, ModelCatalog.Find("parakeet-unified")!.Kind);
    }

    [Theory]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("en", "en")]
    [InlineData("auto", "")]
    [InlineData("AUTO", "")]
    [InlineData("ta", "ta")]
    public void LanguageSettingMapsToWhisperCodes(string? setting, string expected) => Assert.Equal(expected, WhisperRecognizer.ConfigLanguage(setting));

    [Theory]
    [InlineData(" Thanks for watching! ", "")]
    [InlineData("Thank you.", "Thank you.")]
    [InlineData("Open Notepad.", "Open Notepad.")]
    public void DropsOnlyStockSilencePhrases(string heard, string expected) => Assert.Equal(expected, WhisperRecognizer.Clean(heard));
}
