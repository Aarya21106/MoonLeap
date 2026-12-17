using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void DefaultsRoundTripThroughJson()
    {
        var json = new MoonLeapSettings().ToJson();
        var back = MoonLeapSettings.Parse(json);
        Assert.Equal(json, back.ToJson());
        Assert.True(back.General.Enabled);
        Assert.Equal(150, back.General.ReleaseTailMs);
        Assert.Equal(IdleStyle.Pill, back.Notch.Idle);
    }

    [Fact]
    public void EnumsAreWrittenAsReadableNames()
    {
        var s = new MoonLeapSettings();
        s.Notch.Idle = IdleStyle.Hidden;
        s.Privacy.DebugAudio = DebugAudioMode.All;
        var json = s.ToJson();
        Assert.Contains("\"Hidden\"", json);
        Assert.Contains("\"All\"", json);
        Assert.Equal(DebugAudioMode.All, MoonLeapSettings.Parse(json).Privacy.DebugAudio);
    }

    [Fact]
    public void ASettingsFileFromBeforeTheCompanionGetsItsDefaults()
    {
        var s = MoonLeapSettings.Parse("""{ "Version": 1, "Notch": { "Enabled": true } }""");
        Assert.True(s.Companion.Enabled);
        Assert.Equal(CompanionSize.Medium, s.Companion.Size);
        Assert.Equal(CompanionPlacement.FollowCursor, s.Companion.Placement);
        Assert.True(s.Companion.Motion);
        var again = MoonLeapSettings.Parse(s.ToJson());
        Assert.Equal(s.ToJson(), again.ToJson());
    }

    [Fact]
    public void CompanionChoicesRoundTripAsNames()
    {
        var s = new MoonLeapSettings();
        s.Companion.Enabled = false; s.Companion.Size = CompanionSize.Large; s.Companion.Placement = CompanionPlacement.Corner; s.Companion.Motion = false;
        var json = s.ToJson();
        Assert.Contains("\"Corner\"", json);
        var back = MoonLeapSettings.Parse(json);
        Assert.False(back.Companion.Enabled);
        Assert.Equal(CompanionSize.Large, back.Companion.Size);
        Assert.Equal(CompanionPlacement.Corner, back.Companion.Placement);
        Assert.False(back.Companion.Motion);
        Assert.NotNull(MoonLeapSettings.Parse("""{ "Companion": null }""").Companion);
    }

    [Fact]
    public void ASettingsFileFromBeforeDictationGetsItsDefaults()
    {
        var s = MoonLeapSettings.Parse("""{ "Version": 1, "Companion": { "Enabled": true } }""");
        Assert.True(s.Dictation.Enabled);
        Assert.Equal(DictationHoldKey.RightAlt, s.Dictation.HoldKey);
        Assert.Equal(DictationStyle.Default, s.Dictation.Style);
        Assert.True(s.Dictation.RemoveFillers);
        Assert.True(s.Dictation.SpokenPunctuation);
        Assert.Empty(s.Dictation.AppStyles);
        Assert.Empty(s.Dictation.Snippets);
        Assert.Empty(s.Dictation.Words);
        Assert.NotNull(MoonLeapSettings.Parse("""{ "Dictation": null }""").Dictation);
    }

    [Fact]
    public void DictationChoicesRoundTripAsNames()
    {
        var s = new MoonLeapSettings();
        s.Dictation.Enabled = false; s.Dictation.HoldKey = DictationHoldKey.Off; s.Dictation.Style = DictationStyle.Chill;
        s.Dictation.RemoveFillers = false; s.Dictation.SpokenPunctuation = false;
        s.Dictation.AppStyles = [new() { App = "outlook", Style = DictationStyle.Default }];
        s.Dictation.Snippets = [new() { Trigger = "my address", Text = "221B Baker Street\nLondon" }];
        s.Dictation.Words = [new() { Heard = "moon leap", Write = "MoonLeap" }];
        var json = s.ToJson();
        Assert.Contains("\"Chill\"", json);
        Assert.Contains("\"Off\"", json);
        var back = MoonLeapSettings.Parse(json);
        Assert.False(back.Dictation.Enabled);
        Assert.Equal(DictationHoldKey.Off, back.Dictation.HoldKey);
        Assert.Equal(DictationStyle.Chill, back.Dictation.Style);
        Assert.False(back.Dictation.RemoveFillers);
        Assert.False(back.Dictation.SpokenPunctuation);
        Assert.Equal(("outlook", DictationStyle.Default), (back.Dictation.AppStyles.Single().App, back.Dictation.AppStyles.Single().Style));
        Assert.Equal(("my address", "221B Baker Street\nLondon"), (back.Dictation.Snippets.Single().Trigger, back.Dictation.Snippets.Single().Text));
        Assert.Equal(("moon leap", "MoonLeap"), (back.Dictation.Words.Single().Heard, back.Dictation.Words.Single().Write));
        Assert.Equal(json, back.ToJson());
    }

    [Fact]
    public void NormalizeDropsBlankDictationEntries()
    {
        var s = MoonLeapSettings.Parse("""
            { "Dictation": {
                "AppStyles": [ { "App": " " }, null, { "App": "slack", "Style": "Chill" } ],
                "Snippets": [ { "Trigger": "", "Text": "x" }, { "Trigger": "sig", "Text": "Best" }, null ],
                "Words": [ { "Heard": "  ", "Write": "y" }, { "Heard": "moon leap", "Write": "MoonLeap" } ] } }
            """);
        Assert.Equal("slack", s.Dictation.AppStyles.Single().App);
        Assert.Equal("sig", s.Dictation.Snippets.Single().Trigger);
        Assert.Equal("moon leap", s.Dictation.Words.Single().Heard);
        Assert.Empty(MoonLeapSettings.Parse("""{ "Dictation": { "Snippets": null, "Words": null, "AppStyles": null } }""").Dictation.Words);
    }

    [Fact]
    public void MissingSectionsAndUnknownFieldsFallBackToDefaults()
    {
        var s = MoonLeapSettings.Parse("""{ "Notch": { "Enabled": false }, "SomethingNew": 1 }""");
        Assert.False(s.Notch.Enabled);
        Assert.True(s.Commands.OpenApps);
        Assert.Equal(20, s.Commands.AnswerTimeoutSeconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{ \"General\": ")]
    public void DamagedFileGivesDefaultsInsteadOfCrashing(string text)
    {
        var s = MoonLeapSettings.Parse(text);
        Assert.True(s.General.Enabled);
    }

    [Fact]
    public void HandEditedValuesAreClamped()
    {
        var s = MoonLeapSettings.Parse("""
            { "General": { "ReleaseTailMs": 99999 },
              "Notch": { "ResultSeconds": 0 },
              "Speech": { "UnloadAfterMinutes": -3, "Model": "  " },
              "Commands": { "AnswerTimeoutSeconds": 1 } }
            """);
        Assert.Equal(600, s.General.ReleaseTailMs);
        Assert.Equal(1, s.Notch.ResultSeconds);
        Assert.Equal(1, s.Speech.UnloadAfterMinutes);
        Assert.Equal("auto", s.Speech.Model);
        Assert.Equal(5, s.Commands.AnswerTimeoutSeconds);
    }

    [Fact]
    public void CommentsAndTrailingCommasAreAllowed()
    {
        var s = MoonLeapSettings.Parse("""
            {
              // keep MoonLeap quiet for now
              "General": { "Enabled": false, },
            }
            """);
        Assert.False(s.General.Enabled);
    }
}
