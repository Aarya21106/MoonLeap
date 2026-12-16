using MoonLeap.Core.Input;

namespace MoonLeap.Core.Tests;

public class HotkeyChordMachineTests
{
    private static ChordSignal Feed(HotkeyChordMachine m, ChordKey k, bool down) => m.Process(k, down).Signal;

    [Theory]
    [InlineData(ChordKey.Ctrl, ChordKey.Win)]
    [InlineData(ChordKey.Win, ChordKey.Ctrl)]
    public void BothModifiersStartThenReleaseEnds(ChordKey first, ChordKey second)
    {
        var m = new HotkeyChordMachine();
        Assert.Equal(ChordSignal.None, Feed(m, first, true));
        var r = m.Process(second, true);
        Assert.Equal(ChordSignal.Started, r.Signal);
        Assert.True(r.InjectMask);
        Assert.Equal(ChordSignal.Released, Feed(m, first, false));
        Assert.Equal(ChordSignal.None, Feed(m, second, false));
    }

    [Fact]
    public void ThirdKeyAbortsAndDoesNotRestartUntilFullRelease()
    {
        var m = new HotkeyChordMachine();
        Feed(m, ChordKey.Ctrl, true);
        Feed(m, ChordKey.Win, true);
        Assert.Equal(ChordSignal.Aborted, Feed(m, ChordKey.Other, true)); // Win+Ctrl+D
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, false));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, true));      // still tainted: Ctrl never released
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Ctrl, false));
        Feed(m, ChordKey.Win, false);
        Feed(m, ChordKey.Ctrl, true);
        Assert.Equal(ChordSignal.Started, Feed(m, ChordKey.Win, true));   // fresh press works
    }

    [Theory]
    [InlineData(ChordKey.Ctrl, ChordKey.Win)] // Ctrl stays down, Win is tapped again
    [InlineData(ChordKey.Win, ChordKey.Ctrl)]
    public void TappingOneModifierAgainStartsTheNextChord(ChordKey kept, ChordKey tapped)
    {
        var m = new HotkeyChordMachine();
        Feed(m, kept, true);
        Assert.Equal(ChordSignal.Started, Feed(m, tapped, true));
        Assert.Equal(ChordSignal.Released, Feed(m, tapped, false));
        Assert.Equal(ChordSignal.None, Feed(m, kept, true));           // key repeat of the one still held
        var again = m.Process(tapped, true);
        Assert.Equal(ChordSignal.Started, again.Signal);
        Assert.True(again.InjectMask);                                  // or releasing Win would open the Start menu
        Assert.Equal(ChordSignal.Released, Feed(m, kept, false));
    }

    [Fact]
    public void AShortcutWithTheModifierStillHeldAfterAChordDoesNotStartOne()
    {
        var m = new HotkeyChordMachine();
        Feed(m, ChordKey.Ctrl, true);
        Feed(m, ChordKey.Win, true);
        Assert.Equal(ChordSignal.Released, Feed(m, ChordKey.Win, false));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Other, true));  // Ctrl+C
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, true));    // tainted until both are up
    }

    [Fact]
    public void WinPlusOtherKeyThenCtrlDoesNotStart()
    {
        var m = new HotkeyChordMachine();
        Feed(m, ChordKey.Win, true);
        Feed(m, ChordKey.Other, true); // Win+E
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Ctrl, true));
        Assert.False(m.IsActive);
    }

    [Fact]
    public void LoneModifiersNeverSignal()
    {
        var m = new HotkeyChordMachine();
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, true));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, false));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Ctrl, true));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Ctrl, false));
    }

    [Fact]
    public void KeyRepeatWhileActiveDoesNotRestart()
    {
        var m = new HotkeyChordMachine();
        Feed(m, ChordKey.Ctrl, true);
        Feed(m, ChordKey.Win, true);
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Win, true));
        Assert.Equal(ChordSignal.None, Feed(m, ChordKey.Ctrl, true));
        Assert.True(m.IsActive);
    }
}
